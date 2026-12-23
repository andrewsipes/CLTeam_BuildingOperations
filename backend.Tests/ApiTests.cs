using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };
    private ApiFactory factory = null!;
    private static object ReadingInput(DateOnly date, decimal value) =>
        new { date, value, periodFrom = date.AddDays(-1), periodUntil = date };
    public async Task InitializeAsync()
    {
        // Each test owns a unique database; no shared or pre-existing database is dropped.
        var baseConnection = Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION")
            ?? throw new InvalidOperationException("TEST_SQL_CONNECTION is required.");
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(baseConnection)
        { InitialCatalog = $"BuildingOpsTest_{Guid.NewGuid():N}" };
        Environment.SetEnvironmentVariable("TEST_SQL_CONNECTION", connection.ConnectionString);
        factory = new ApiFactory();
        await factory.InitializeAsync();
        Environment.SetEnvironmentVariable("TEST_SQL_CONNECTION", baseConnection);
    }

    public async Task DisposeAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        if (!db.Database.GetDbConnection().Database.StartsWith("BuildingOpsTest_", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to delete a non-test database.");
        await db.Database.EnsureDeletedAsync();
        await factory.DisposeAsync();
    }

    [Fact]
    public async Task AnonymousRequestsAreDeniedButHealthIsPublic()
    {
        using var client = factory.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/buildings")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }

    [Fact]
    public async Task HttpRequestsAreAcceptedBehindTlsOffload()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("http://localhost") });

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/buildings")).StatusCode);
    }

    [Fact]
    public async Task UnprovisionedAndDisabledIdentitiesHaveNoApplicationAccess()
    {
        using var unprovisioned = factory.Client(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await unprovisioned.GetAsync("/api/v1/buildings")).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var account = await db.Accounts.SingleAsync(a => a.Id == factory.ResidentId);
        account.Enabled = false;
        await db.SaveChangesAsync();
        using var disabled = factory.Client(ApiFactory.ResidentOid);
        Assert.Equal(HttpStatusCode.Forbidden, (await disabled.GetAsync("/api/v1/statements")).StatusCode);
    }

    [Fact]
    public async Task InvalidInputReturnsProblemDetailsAndTraceId()
    {
        using var client = factory.Client(ApiFactory.AdminOid);
        using var validation = await client.PostAsJsonAsync("/api/v1/buildings", new { name = "", address = "" });
        using var domainError = await client.GetAsync("/api/v1/buildings?page=0");
        foreach (var response in new[] { validation, domainError })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            var correlationId = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
            Assert.False(string.IsNullOrWhiteSpace(correlationId));
            Assert.Equal(correlationId, problem.GetProperty("traceId").GetString());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MalformedInputReturnsFieldErrorsWithoutInternalDetails(bool jsonBody)
    {
        const string rejectedValue = "synthetic-invalid-value";
        using var client = factory.Client(ApiFactory.AdminOid);
        using var body = new StringContent(
            $$"""{"name":{"value":"{{rejectedValue}}"},"address":"Example"}""", Encoding.UTF8, "application/json");
        using var response = jsonBody
            ? await client.PostAsync("/api/v1/buildings", body)
            : await client.GetAsync($"/api/v1/buildings?page={rejectedValue}");

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        var field = jsonBody ? "$.name" : "page";
        Assert.NotEmpty(problem.GetProperty("errors").GetProperty(field).EnumerateArray());
        var content = problem.GetRawText();
        Assert.DoesNotContain(rejectedValue, content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("System.String", content);
        Assert.DoesNotContain("BytePositionInLine", content);
    }

    [Fact]
    public async Task MeterReadingsDistinguishInvalidDatesFromStateConflicts()
    {
        using var client = factory.Client(ApiFactory.ManagerOid);
        using var created = await client.PostAsJsonAsync("/api/v1/meters",
            new
            {
                buildingId = factory.BuildingId,
                serialNumber = "synthetic-validation-meter",
                utility = "water",
                unitOfMeasure = "m3",
                installedOn = new DateOnly(2020, 1, 1)
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var meter = await created.Content.ReadFromJsonAsync<Meter>(Json);
        var path = $"/api/v1/meters/{meter!.Id}/readings";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        using var initial = await client.PostAsJsonAsync(path, ReadingInput(today.AddDays(-2), 10));
        await ReadCreatedAsync(initial, path);
        using var future = await client.PostAsJsonAsync(path, ReadingInput(today.AddDays(2), 12));
        Assert.Equal("future_reading", (await ReadProblemAsync(future, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());
        using var decreasing = await client.PostAsJsonAsync(path, ReadingInput(today.AddDays(-1), 8));
        Assert.Equal("non_monotonic_reading", (await ReadProblemAsync(decreasing, HttpStatusCode.Conflict)).GetProperty("title").GetString());

        client.DefaultRequestHeaders.Accept.ParseAdd("text/plain");
        using var plain = await client.PostAsJsonAsync(path, ReadingInput(today.AddDays(2), 12));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, plain.StatusCode);
        Assert.Empty(await plain.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DatabaseFailuresLogSafeDiagnosticsWithoutSubmittedValues(bool acceptsProblemDetails)
    {
        var logs = new FailureLogCapture();
        factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        using var client = factory.Client(ApiFactory.ManagerOid);
        if (!acceptsProblemDetails)
            client.DefaultRequestHeaders.Accept.ParseAdd("text/plain");
        var serial = $"synthetic-meter-{Guid.NewGuid():N}";
        var meter = new
        {
            buildingId = factory.BuildingId,
            serialNumber = serial,
            utility = "water",
            unitOfMeasure = "m3",
            installedOn = new DateOnly(2020, 1, 1)
        };
        using var created = await client.PostAsJsonAsync("/api/v1/meters", meter);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var rejected = await client.PostAsJsonAsync("/api/v1/meters", meter);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        var correlationId = Assert.Single(rejected.Headers.GetValues("X-Correlation-ID"));
        var entry = Assert.Single(logs.Entries, item => item.State.Any(field =>
            field.Key == "ErrorCode" && Equals(field.Value, "duplicate")));
        var state = entry.State.ToDictionary();
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(correlationId, state["CorrelationId"]);
        Assert.Equal("DbUpdateException", state["ExceptionType"]);
        Assert.Equal("SqlException", state["CauseType"]);
        Assert.Contains((int)state["SqlErrorNumber"]!, new[] { 2601, 2627 });
        Assert.Contains("AddMeter", Assert.IsType<string>(state["StackTrace"]));
        Assert.DoesNotContain(logs.Entries, item => item.HasException || item.Message.Contains(serial, StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnexpectedDatabaseReadFailureLogsSafeDiagnostics()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await db.Database.ExecuteSqlRawAsync("EXEC sp_rename N'dbo.Meters', N'MetersOfflineForTest';");
        var logs = new FailureLogCapture();
        factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        using var client = factory.Client(ApiFactory.AdminOid);
        using var response = await client.GetAsync($"/api/v1/meters?buildingId={factory.BuildingId}");

        var problem = await ReadProblemAsync(response, HttpStatusCode.InternalServerError);
        Assert.Equal("internal_error", problem.GetProperty("title").GetString());
        Assert.Equal("An unexpected error occurred. Use the trace ID when reporting it.", problem.GetProperty("detail").GetString());
        Assert.DoesNotContain("SqlException", problem.GetRawText());
        Assert.DoesNotContain("StackTrace", problem.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var correlationId = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        var entry = Assert.Single(logs.Entries, item => item.State.Any(field =>
            field.Key == "ErrorCode" && Equals(field.Value, "internal_error")));
        var state = entry.State.ToDictionary();
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal(correlationId, state["CorrelationId"]);
        Assert.Equal(208, state["SqlErrorNumber"]);
        Assert.Contains("Meters", Assert.IsType<string>(state["StackTrace"]));
        Assert.DoesNotContain(logs.Entries, item => item.HasException || item.Message.Contains("Invalid object name", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ManagerCannotReadOrChangeAnotherBuilding()
    {
        using var client = factory.Client(ApiFactory.ManagerOid);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/buildings/{factory.OtherBuildingId}")).StatusCode);
        var update = await client.PutAsJsonAsync($"/api/v1/buildings/{factory.OtherBuildingId}", new { name = "Changed", address = "Example" });
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync($"/api/v1/audit?buildingId={factory.BuildingId}")).StatusCode);
    }

    [Fact]
    public async Task AssignmentDirectoryAndRoleAdministrationEnforceBuildingAndAdminScopes()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var technicians = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/technicians");
        var technician = Assert.Single(technicians.GetProperty("items").EnumerateArray());
        Assert.Equal(factory.TechnicianId, technician.GetProperty("id").GetGuid());
        Assert.False(technician.TryGetProperty("objectId", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"/api/v1/buildings/{factory.OtherBuildingId}/technicians")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync($"/api/v1/buildings/{factory.BuildingId}/technicians")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"/api/v1/accounts/{factory.TechnicianId}/roles")).StatusCode);
        var roles = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/accounts/{factory.TechnicianId}/roles");
        var role = Assert.Single(roles.EnumerateArray());
        Assert.Equal("Technician", role.GetProperty("role").GetString());
        Assert.NotEqual(Guid.Empty, role.GetProperty("id").GetGuid());
        Assert.Equal(factory.BuildingId, role.GetProperty("buildingId").GetGuid());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        (await db.Accounts.SingleAsync(a => a.Id == factory.TechnicianId)).Enabled = false;
        await db.SaveChangesAsync();
        var after = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/technicians");
        Assert.Empty(after.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task MaintenanceLifecycleKeepsNotesPrivateAndRejectsStaleVersions()
    {
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        var created = await resident.PostAsJsonAsync("/api/v1/work-orders", new
        { unitId = factory.UnitId, title = "Synthetic dripping tap", description = "Synthetic water leak" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var work = await created.Content.ReadFromJsonAsync<WorkOrder>(Json) ?? throw new InvalidOperationException();
        var stale = work.Version;
        using var administrator = factory.Client(ApiFactory.AdminOid);
        var invalid = await administrator.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions", new { status = "Resolved", version = work.Version });
        Assert.Equal(HttpStatusCode.Forbidden, invalid.StatusCode);
        work = await Move(manager, work, "Triaged");
        Assert.Equal(HttpStatusCode.NotFound, (await technician.GetAsync($"/api/v1/work-orders/{work.Id}")).StatusCode);
        var assigned = await manager.PutAsJsonAsync($"/api/v1/work-orders/{work.Id}/assignment",
            new { technicianId = factory.TechnicianId, version = work.Version });
        assigned.EnsureSuccessStatusCode();
        work = (await assigned.Content.ReadFromJsonAsync<WorkOrder>(Json))!;
        Assert.Equal(WorkStatus.Assigned, work.Status);
        var note = await technician.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/internal-notes", new { text = "Private synthetic staff note" });
        note.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync($"/api/v1/work-orders/{work.Id}/internal-notes")).StatusCode);
        Assert.DoesNotContain("Private synthetic", await resident.GetStringAsync($"/api/v1/work-orders/{work.Id}"));
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions",
            new { status = "InProgress", version = stale })).StatusCode);
        work = await Move(technician, work, "InProgress");
        work = await Move(technician, work, "Resolved");
        work = await Move(resident, work, "Closed");
        Assert.Equal(WorkStatus.Closed, work.Status);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal(6, await db.History.CountAsync(h => h.WorkOrderId == work.Id));
        Assert.True(await db.Outbox.AnyAsync(o => o.ResourceId == work.Id));
        Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == work.Id));
    }

    [Fact]
    public async Task MembershipOwnershipAndLeaseDateRulesReturnUnprocessable()
    {
        using var client = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var personId = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        var from = DateOnly.FromDateTime(DateTime.UtcNow);
        var until = from.AddDays(-1);
        var period = new { personId, from, until };
        (string Path, object Body, string Code)[] cases =
        [
            ($"/api/v1/households/{factory.HouseholdId}/members", period, "invalid_dates"),
            ($"/api/v1/units/{factory.UnitId}/owners", period, "invalid_dates"),
            ($"/api/v1/units/{factory.UnitId}/leases", new { householdId = factory.HouseholdId, from, until, monthlyRent = 1000 }, "invalid_lease"),
            ($"/api/v1/buildings/{factory.BuildingId}/residents", new
            {
                unitId = factory.UnitId, displayName = "Synthetic resident", householdName = "Synthetic household",
                email = "resident@example.invalid", phone = SyntheticContacts.Phone,
                from, until, monthlyRent = 1000
            }, "invalid_lease")
        ];
        foreach (var (path, body, code) in cases)
        {
            using var response = await client.PostAsJsonAsync(path, body);
            var problem = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity);
            Assert.Equal(code, problem.GetProperty("title").GetString());
        }
    }

    [Fact]
    public async Task OccupancyDistinguishesInvalidDatesFromLeaseStateConflicts()
    {
        using var client = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        var path = $"/api/v1/leases/{lease.Id}/occupancy";
        var originalCount = await db.Occupancies.CountAsync(o => o.LeaseId == lease.Id);

        using var invalidDates = await client.PostAsJsonAsync(path, new { from = lease.From, until = lease.From });
        Assert.Equal("invalid_occupancy",
            (await ReadProblemAsync(invalidDates, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());
        using var outsideLease = await client.PostAsJsonAsync(path, new { from = lease.From, until = lease.Until.AddDays(1) });
        Assert.Equal("invalid_occupancy",
            (await ReadProblemAsync(outsideLease, HttpStatusCode.Conflict)).GetProperty("title").GetString());

        lease.Cancelled = true;
        await db.SaveChangesAsync();
        using var cancelled = await client.PostAsJsonAsync(path, new { from = lease.From, until = lease.Until });
        Assert.Equal("invalid_occupancy",
            (await ReadProblemAsync(cancelled, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        Assert.Equal(originalCount, await db.Occupancies.CountAsync(o => o.LeaseId == lease.Id));
    }

    [Fact]
    public async Task LeaseAndMoveInConflictWithCommonSpaceUnits()
    {
        using var client = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var unit = await db.Units.SingleAsync(u => u.Id == factory.UnitId);
        unit.IsCommonSpace = true;
        await db.SaveChangesAsync();
        var from = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(2);
        var until = from.AddMonths(1);

        using var lease = await client.PostAsJsonAsync($"/api/v1/units/{unit.Id}/leases",
            new { householdId = factory.HouseholdId, from, until, monthlyRent = 1000 });
        using var moveIn = await client.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/residents",
            new
            {
                unitId = unit.Id,
                displayName = "Synthetic resident",
                householdName = "Synthetic household",
                email = "resident@example.invalid",
                phone = SyntheticContacts.Phone,
                from,
                until,
                monthlyRent = 1000
            });
        foreach (var response in new[] { lease, moveIn })
        {
            var problem = await ReadProblemAsync(response, HttpStatusCode.Conflict);
            Assert.Equal("invalid_lease", problem.GetProperty("title").GetString());
        }
    }

    [Fact]
    public async Task ConcurrentLeasesAllowExactlyOneWinner()
    {
        using var client = factory.Client(ApiFactory.ManagerOid);
        var from = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(2);
        var body = new { householdId = factory.HouseholdId, from, until = from.AddMonths(6), monthlyRent = 1000 };
        var results = await Task.WhenAll(client.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/leases", body),
            client.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/leases", body));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        using var conflict = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var problem = await ReadProblemAsync(conflict, HttpStatusCode.Conflict);
        Assert.Equal("lease_overlap", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task BillingIssueRejectsAChangedPreviewWithoutSavingStatements()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var from = until.AddMonths(-1);
        var dueDate = until.AddDays(14);
        var response = await manager.PostAsJsonAsync("/api/v1/billing-runs/preview",
            new { buildingId = factory.BuildingId, from, until, sharedCost = 10m, allocation = "Equal", dueDate });
        response.EnsureSuccessStatusCode();
        var preview = (await response.Content.ReadFromJsonAsync<List<JsonElement>>())!;
        var expectedFingerprints = preview.Select(p => p.GetProperty("fingerprint").GetString()).ToArray();
        Assert.All(expectedFingerprints, fingerprint => Assert.False(string.IsNullOrEmpty(fingerprint)));
        var changed = await manager.PostAsJsonAsync("/api/v1/billing-runs", new
        { buildingId = factory.BuildingId, from, until, sharedCost = 11m, allocation = "Equal", dueDate, expectedFingerprints });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Contains("billing_preview_changed", await changed.Content.ReadAsStringAsync());
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<OperationsDbContext>().Statements.ToListAsync());
        var unchanged = await manager.PostAsJsonAsync("/api/v1/billing-runs", new
        { buildingId = factory.BuildingId, from, until, sharedCost = 10m, allocation = "Equal", dueDate, expectedFingerprints });
        Assert.Equal(HttpStatusCode.Created, unchanged.StatusCode);
    }

    [Fact]
    public async Task BillingPreviewIssueAndConcurrentPaymentAreRetrySafe()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var body = new { buildingId = factory.BuildingId, from = until.AddMonths(-1), until, sharedCost = 10m, allocation = "Equal", dueDate = until.AddDays(14) };
        var preview = await manager.PostAsJsonAsync("/api/v1/billing-runs/preview", body);
        preview.EnsureSuccessStatusCode();
        await using (var scope = factory.Services.CreateAsyncScope())
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<OperationsDbContext>().Statements.ToListAsync());
        var issued = await manager.PostAsJsonAsync("/api/v1/billing-runs", body);
        var issuedRun = (await ReadCreatedAsync(issued, "/api/v1/billing-runs")).GetProperty("id").GetGuid();
        using var issueReplay = await manager.PostAsJsonAsync("/api/v1/billing-runs", body);
        Assert.Equal(HttpStatusCode.OK, issueReplay.StatusCode);
        Assert.Null(issueReplay.Headers.Location);
        Assert.Equal(issuedRun, (await issueReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        var statements = await resident.GetFromJsonAsync<JsonElement>("/api/v1/statements");
        var statement = statements.GetProperty("items")[0];
        var id = statement.GetProperty("id").GetGuid();
        var total = statement.GetProperty("total").GetDecimal();
        var payment = new { idempotencyKey = Guid.NewGuid(), amount = total };
        var results = await Task.WhenAll(resident.PostAsJsonAsync($"/api/v1/statements/{id}/simulated-payments", payment),
            resident.PostAsJsonAsync($"/api/v1/statements/{id}/simulated-payments", payment));
        using var created = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        using var replayed = Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        var paymentId = (await ReadCreatedAsync(created, $"/api/v1/statements/{id}/simulated-payments")).GetProperty("id").GetGuid();
        Assert.Null(replayed.Headers.Location);
        var replay = await replayed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(replay.GetProperty("replayed").GetBoolean());
        Assert.Equal(paymentId, replay.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await resident.PostAsJsonAsync($"/api/v1/statements/{id}/simulated-payments",
            new { idempotencyKey = Guid.NewGuid(), amount = 0.01m })).StatusCode);
        await using var checkScope = factory.Services.CreateAsyncScope();
        var db = checkScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal(1, await db.Payments.CountAsync(p => p.StatementId == id));
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/v1/statements/{id}")).StatusCode);
    }

    [Fact]
    public async Task AuditAndIssuedRecordsCannotBeModifiedEvenWithRawSql()
    {
        using var client = factory.Client(ApiFactory.AdminOid);
        (await client.PostAsJsonAsync("/api/v1/buildings", new { name = "Synthetic third building", address = "Example" })).EnsureSuccessStatusCode();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var entry = await db.Audit.FirstAsync();
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Audit] SET [Action] = 'tampered' WHERE [Id] = {entry.Id}"));
        entry.Action = "tampered";
        await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task ScheduledJobsAreIdempotentAndRespectAnnouncementAudience()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var announcement = await manager.PostAsJsonAsync("/api/v1/announcements", new
        {
            buildingId = factory.BuildingId,
            floorId = factory.FloorId,
            targetRole = "Resident",
            title = "Synthetic inspection",
            body = "Synthetic notice",
            publishAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            expiresAt = DateTimeOffset.UtcNow.AddDays(1)
        });
        announcement.EnsureSuccessStatusCode();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.DueAt = DateTimeOffset.UtcNow.AddDays(-1);
        await db.SaveChangesAsync();
        var jobs = scope.ServiceProvider.GetRequiredService<ScheduledOperations>();
        await jobs.RunAsync(default);
        var firstCount = await db.Notifications.CountAsync();
        await jobs.RunAsync(default);
        Assert.Equal(firstCount, await db.Notifications.CountAsync());
        Assert.True(await db.Notifications.AnyAsync(n => n.UserAccountId == factory.ResidentId && n.Kind == "announcement.published"));
        Assert.False(await db.Notifications.AnyAsync(n => n.UserAccountId == factory.TechnicianId && n.Kind == "announcement.published"));
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var response = await resident.GetFromJsonAsync<JsonElement>("/api/v1/announcements");
        Assert.Equal(1, response.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task NotificationCenterIsPaginatedAndReadActionsAreScopedToTheCaller()
    {
        var now = DateTimeOffset.UtcNow;
        var first = new Notification
        {
            UserAccountId = factory.ResidentId,
            Kind = "work_order.updated",
            ResourceId = Guid.NewGuid(),
            At = now,
            Read = false
        };
        var second = new Notification
        {
            UserAccountId = factory.ResidentId,
            Kind = "statement.issued",
            ResourceId = Guid.NewGuid(),
            At = now.AddMinutes(1),
            Read = true
        };
        var third = new Notification
        {
            UserAccountId = factory.ResidentId,
            Kind = "announcement.published",
            ResourceId = Guid.NewGuid(),
            At = now.AddMinutes(2),
            Read = false
        };
        var otherUser = new Notification
        {
            UserAccountId = factory.TechnicianId,
            Kind = "work_order.assigned",
            ResourceId = Guid.NewGuid(),
            At = now,
            Read = false
        };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            db.Notifications.AddRange(first, second, third, otherUser);
            await db.SaveChangesAsync();
        }

        using var resident = factory.Client(ApiFactory.ResidentOid);
        var page = await resident.GetFromJsonAsync<JsonElement>("/api/v1/notifications?page=1&pageSize=2");
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        var items = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.Equal(third.Id, items[0].GetProperty("id").GetGuid());
        Assert.Equal(second.Id, items[1].GetProperty("id").GetGuid());
        Assert.Equal(2, (await resident.GetFromJsonAsync<JsonElement>("/api/v1/notifications/unread-count"))
            .GetProperty("count").GetInt32());

        (await resident.PostAsync($"/api/v1/notifications/{first.Id}/read", null)).EnsureSuccessStatusCode();
        Assert.Equal(1, (await resident.GetFromJsonAsync<JsonElement>("/api/v1/notifications/unread-count"))
            .GetProperty("count").GetInt32());
        (await resident.PostAsync($"/api/v1/notifications/{second.Id}/unread", null)).EnsureSuccessStatusCode();
        Assert.Equal(2, (await resident.GetFromJsonAsync<JsonElement>("/api/v1/notifications/unread-count"))
            .GetProperty("count").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound,
            (await resident.PostAsync($"/api/v1/notifications/{otherUser.Id}/read", null)).StatusCode);

        (await resident.PostAsync("/api/v1/notifications/read-all", null)).EnsureSuccessStatusCode();
        Assert.Equal(0, (await resident.GetFromJsonAsync<JsonElement>("/api/v1/notifications/unread-count"))
            .GetProperty("count").GetInt32());
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        Assert.Equal(1, (await technician.GetFromJsonAsync<JsonElement>("/api/v1/notifications/unread-count"))
            .GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task MeterReadingNotifiesOtherBuildingManagersAndAdministrators()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var meterResponse = await manager.PostAsJsonAsync("/api/v1/meters", new
        {
            buildingId = factory.BuildingId,
            serialNumber = "synthetic-notification-meter",
            unitOfMeasure = "m3",
            installedOn = new DateOnly(2020, 1, 1),
            utility = "water"
        });
        Assert.Equal(HttpStatusCode.Created, meterResponse.StatusCode);
        var meter = await meterResponse.Content.ReadFromJsonAsync<Meter>(Json);

        using var readingResponse = await manager.PostAsJsonAsync($"/api/v1/meters/{meter!.Id}/readings",
            ReadingInput(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1), 10));
        var reading = await ReadCreatedAsync(readingResponse, $"/api/v1/meters/{meter.Id}/readings");
        var readingId = reading.GetProperty("id").GetGuid();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var recipients = await db.Accounts.Where(a => a.ObjectId == ApiFactory.AdminOid ||
                a.ObjectId == ApiFactory.ManagerOid || a.ObjectId == ApiFactory.OutsiderOid)
            .ToDictionaryAsync(a => a.ObjectId, a => a.Id);
        var notifications = await db.Outbox.Where(o => o.Kind == "meter.reading_recorded" &&
            o.ResourceId == readingId).ToListAsync();
        Assert.Collection(notifications, notification =>
        {
            Assert.Equal(recipients[ApiFactory.AdminOid], notification.RecipientId);
            Assert.Equal(readingId, notification.ResourceId);
        });
        Assert.DoesNotContain(notifications, n => n.RecipientId == recipients[ApiFactory.ManagerOid]);
        Assert.DoesNotContain(notifications, n => n.RecipientId == recipients[ApiFactory.OutsiderOid]);
    }

    [Fact]
    public async Task MapCacheIsInvalidatedAfterUnitCreation()
    {
        var logs = CaptureCacheLogs();
        using var client = factory.Client(ApiFactory.ManagerOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}/map";
        var first = await ReadCacheAsync(client, path, logs, "MapGeometry", "miss");
        await ReadCacheAsync(client, path, logs, "MapGeometry", "hit");
        using var denied = await outsider.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        var deniedId = Assert.Single(denied.Headers.GetValues("X-Correlation-ID"));
        Assert.DoesNotContain(logs.Entries, entry => entry.State.Contains(new("CorrelationId", deniedId))
            && entry.State.Contains(new("CacheTarget", "MapGeometry")));
        var added = await client.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/units",
            new { floorId = factory.FloorId, number = "199", area = 70, x = 1000, y = 10, width = 90, height = 80 });
        added.EnsureSuccessStatusCode();
        var second = await ReadCacheAsync(client, path, logs, "MapGeometry", "miss");
        Assert.Equal(first.GetProperty("units").GetArrayLength() + 1, second.GetProperty("units").GetArrayLength());
    }

    [Fact]
    public async Task DashboardCacheInvalidatesAndStaysScopedToTheCaller()
    {
        var logs = CaptureCacheLogs();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        const string path = "/api/v1/dashboard";
        var before = await ReadCacheAsync(manager, path, logs, "LegacyDashboard", "miss");
        await ReadCacheAsync(manager, path, logs, "LegacyDashboard", "hit");
        var other = await ReadCacheAsync(outsider, path, logs, "LegacyDashboard", "miss");
        Assert.Equal(0, other.GetProperty("openWorkOrders").GetInt32());
        (await resident.PostAsJsonAsync("/api/v1/work-orders", new
        { unitId = factory.UnitId, title = "Synthetic second issue", description = "Synthetic report" })).EnsureSuccessStatusCode();
        var after = await ReadCacheAsync(manager, path, logs, "LegacyDashboard", "miss");
        Assert.Equal(before.GetProperty("openWorkOrders").GetInt32() + 1, after.GetProperty("openWorkOrders").GetInt32());
        Assert.All(logs.Entries.Where(entry => entry.Level == LogLevel.Debug), entry =>
        {
            Assert.DoesNotContain(factory.BuildingId.ToString(), entry.Message);
            Assert.DoesNotContain("Synthetic report", entry.Message);
        });
    }

    [Fact]
    public async Task CacheInvalidatesAfterCommitButNotOnSaveOrRollback()
    {
        var cache = factory.Services.GetRequiredService<ReadCache>();
        Task<string> ReadGeometry(Func<Task<string>> load) => cache.GetAsync(ReadCacheTarget.MapGeometry, "transaction-test", load);
        Task<string> UnneededLoad() => throw new InvalidOperationException("The warm entry should still be available.");
        Assert.Equal("original", await ReadGeometry(() => Task.FromResult("original")));

        foreach (var commit in new[] { false, true })
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            var changes = scope.ServiceProvider.GetRequiredService<Changes>();
            var floor = await db.Floors.SingleAsync(f => f.Id == factory.FloorId);
            await using var transaction = await db.Database.BeginTransactionAsync();
            floor.Name = "Synthetic renamed floor";
            await changes.SaveAsync(default);
            Assert.Equal("original", await ReadGeometry(UnneededLoad));

            if (commit)
            {
                await changes.CommitAsync(transaction, default);
                using var readScope = factory.Services.CreateScope();
                var readDb = readScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
                Assert.Equal(floor.Name, await ReadGeometry(() => readDb.Floors.Where(f => f.Id == floor.Id).Select(f => f.Name).SingleAsync()));
            }
            else
            {
                await transaction.RollbackAsync();
                Assert.Equal("original", await ReadGeometry(UnneededLoad));
            }
        }
    }

    [Fact]
    public async Task ManagerMoveInCreatesCompleteOccupancyAndScopedDirectoryEntry()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var unitResponse = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/units",
            new { floorId = factory.FloorId, number = "198", area = 70, x = 1000, y = 10, width = 90, height = 80 });
        unitResponse.EnsureSuccessStatusCode();
        var unit = await unitResponse.Content.ReadFromJsonAsync<JsonElement>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var response = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/residents", new
        {
            unitId = unit.GetProperty("id").GetGuid(),
            displayName = "Synthetic moved-in resident",
            email = "moved-in@example.invalid",
            phone = SyntheticContacts.Phone,
            householdName = "Synthetic moved-in household",
            from = today,
            until = today.AddMonths(3),
            monthlyRent = 1200,
            terms = new { currency = "usd", deposit = 500m, notes = "Synthetic move-in instructions" }
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        var personId = result.GetProperty("personId").GetGuid();
        var leaseId = result.GetProperty("leaseId").GetGuid();
        var directory = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/residents");
        Assert.Contains(directory.GetProperty("items").EnumerateArray(), p => p.GetProperty("id").GetGuid() == personId);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.True(await db.Members.AnyAsync(m => m.PersonId == personId));
        Assert.True(await db.Occupancies.AnyAsync(o => o.LeaseId == leaseId && o.From == today));
        var lease = await db.Leases.SingleAsync(l => l.Id == leaseId);
        Assert.Equal(("USD", 500m, "Synthetic move-in instructions"),
            (lease.Currency!, lease.Deposit!.Value, lease.Notes!));
    }

    [Fact]
    public async Task ManagerMoveInIsAtomicWhenLeaseOverlaps()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var people = await db.People.CountAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var response = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/residents", new
        {
            unitId = factory.UnitId,
            displayName = "Synthetic new resident",
            email = "new-resident@example.invalid",
            phone = SyntheticContacts.Phone,
            householdName = "Synthetic new household",
            from = today,
            until = today.AddMonths(3),
            monthlyRent = 1200
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(people, await db.People.CountAsync());
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var ownDirectory = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/residents");
        var ownPerson = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        Assert.Equal(ownPerson, Assert.Single(ownDirectory.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task AutoCloseExpiryLeaseReminderAndOverdueJobsAreRepeatable()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.Resolved;
        work.ResolvedAt = now.AddDays(-8);
        work.AutoCloseAt = now.AddDays(-2);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        lease.Until = today.AddDays(10);
        var run = new BillingRun { BuildingId = factory.BuildingId, From = today.AddDays(-60), Until = today.AddDays(-30), DueDate = today.AddDays(-10), IssuedAt = now.AddDays(-30) };
        var statement = new Statement { BillingRunId = run.Id, UnitId = factory.UnitId, HouseholdId = factory.HouseholdId, Total = 100 };
        db.BillingRuns.Add(run);
        db.Statements.Add(statement);
        var announcement = new Announcement
        {
            BuildingId = factory.BuildingId,
            Title = "Expired synthetic notice",
            Body = "Example",
            PublishAt = now.AddDays(-5),
            ExpiresAt = now.AddDays(-1),
            Published = true
        };
        db.Announcements.Add(announcement);
        await db.SaveChangesAsync();
        var jobs = scope.ServiceProvider.GetRequiredService<ScheduledOperations>();
        await jobs.RunAsync(default);
        var count = await db.Outbox.CountAsync();
        await jobs.RunAsync(default);
        Assert.Equal(count, await db.Outbox.CountAsync());
        Assert.Equal(WorkStatus.Closed, work.Status);
        Assert.True(statement.Overdue);
        Assert.True(announcement.Expired);
        Assert.True(await db.Outbox.AnyAsync(o => o.Kind == "lease.expiring" && o.ResourceId == lease.Id));
    }

    [Fact]
    public async Task LeaseExpiryRemindersReachOnlyCurrentAndUpcomingScopedTenants()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = new DateTimeOffset(2035, 2, 1, 18, 0, 0, TimeSpan.FromHours(-7)).ToUniversalTime();
        var today = new DateOnly(2035, 2, 2);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        lease.From = today.AddDays(10);
        lease.Until = today.AddDays(30);
        var companion = Tenant("Companion", today);
        var upcoming = Tenant("Upcoming", today.AddDays(29), lease.Until);
        Tenant("Former", today.AddDays(-20), today);
        Tenant("Before lease", today.AddDays(-20), lease.From);
        Tenant("After lease", lease.Until);
        var disabled = Tenant("Disabled", today);
        disabled.Enabled = false;
        var deleted = Tenant("Deleted", today);
        db.People.Local.Single(p => p.Id == deleted.PersonId).DeletedAt = now;
        var technician = Tenant("Technician only", today);
        db.Roles.Local.Single(r => r.UserAccountId == technician.Id).Role = Role.Technician;
        var wrongBuilding = Tenant("Other building", today);
        db.Roles.Local.Single(r => r.UserAccountId == wrongBuilding.Id).BuildingId = factory.OtherBuildingId;
        var owner = Tenant("Owner without membership", today);
        db.Members.Remove(db.Members.Local.Single(m => m.PersonId == owner.PersonId));
        db.Ownerships.Add(new UnitOwnership { PersonId = owner.PersonId, UnitId = lease.UnitId, From = today });
        var unprovisioned = Tenant("No login", today);
        db.Roles.Remove(db.Roles.Local.Single(r => r.UserAccountId == unprovisioned.Id));
        db.Accounts.Remove(unprovisioned);
        db.Members.Add(new HouseholdMember
        {
            PersonId = companion.PersonId,
            HouseholdId = lease.HouseholdId,
            From = today.AddDays(1)
        });
        db.Roles.Add(new RoleAssignment
        {
            UserAccountId = factory.ResidentId,
            Role = Role.BuildingManager,
            BuildingId = factory.BuildingId
        });
        await db.SaveChangesAsync();

        await RunLeaseJobsAtAsync(now);
        var manager = await db.Accounts.Where(a => a.ObjectId == ApiFactory.ManagerOid).Select(a => a.Id).SingleAsync();
        var admin = await db.Accounts.Where(a => a.ObjectId == ApiFactory.AdminOid).Select(a => a.Id).SingleAsync();
        var expected = new[] { manager, admin, factory.ResidentId, companion.Id, upcoming.Id }.Order().ToArray();
        var outbox = await db.Outbox.AsNoTracking().Where(o => o.Kind == "lease.expiring" && o.ResourceId == lease.Id).ToListAsync();
        Assert.Equal(expected, outbox.Select(o => o.RecipientId).Order());
        Assert.All(outbox, o =>
        {
            Assert.Equal($"lease-expiry:{lease.Id}:{o.RecipientId}", o.Key);
            Assert.NotNull(o.DeliveredAt);
        });
        var notifications = await db.Notifications.AsNoTracking().Where(n => n.Kind == "lease.expiring" &&
            n.ResourceId == lease.Id).ToListAsync();
        Assert.Equal(expected, notifications.Select(n => n.UserAccountId).Order());
        Assert.Equal(outbox.Select(o => o.Id).Order(), notifications.Select(n => n.Id).Order());

        using var tenant = factory.Client(upcoming.ObjectId);
        var inbox = await tenant.GetFromJsonAsync<Page<Notification>>("/api/v1/notifications");
        var notice = Assert.Single(inbox!.Items, n => n.ResourceId == lease.Id);
        Assert.False(notice.Read);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        var outsideInbox = await outsider.GetFromJsonAsync<Page<Notification>>("/api/v1/notifications");
        Assert.DoesNotContain(outsideInbox!.Items, n => n.ResourceId == lease.Id);
        var target = await tenant.GetFromJsonAsync<LeaseReminderTarget>($"/api/v1/leases/{notice.ResourceId}");
        var unit = await db.Units.SingleAsync(u => u.Id == lease.UnitId);
        Assert.Equal(new LeaseReminderTarget(lease.Id, factory.BuildingId, unit.Number, lease.From, lease.Until), target);
        using var technicianReader = factory.Client(ApiFactory.TechnicianOid);
        foreach (var reader in new[] { outsider, technicianReader })
        {
            using var denied = await reader.GetAsync($"/api/v1/leases/{lease.Id}");
            var problem = await ReadProblemAsync(denied, HttpStatusCode.NotFound);
            Assert.Equal("not_found", problem.GetProperty("title").GetString());
        }
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.PostAsync($"/api/v1/notifications/{notice.Id}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await tenant.PostAsync($"/api/v1/notifications/{notice.Id}/read", null)).StatusCode);

        disabled.Enabled = true;
        await db.SaveChangesAsync();
        await RunLeaseJobsAtAsync(now.AddMinutes(1));
        await RunLeaseJobsAtAsync(now.AddMinutes(2));
        Assert.Equal(expected.Append(disabled.Id).Order(),
            (await db.Notifications.Where(n => n.Kind == "lease.expiring" && n.ResourceId == lease.Id)
                .Select(n => n.UserAccountId).ToListAsync()).Order());
        Assert.True(await db.Notifications.Where(n => n.Id == notice.Id).Select(n => n.Read).SingleAsync());

        UserAccount Tenant(string name, DateOnly from, DateOnly? until = null)
        {
            var person = new Person
            {
                DisplayName = $"Synthetic {name}",
                Email = "lease-tenant@example.invalid",
                Phone = SyntheticContacts.Phone
            };
            var account = new UserAccount { PersonId = person.Id, ObjectId = Guid.NewGuid() };
            db.AddRange(person, account,
                new RoleAssignment { UserAccountId = account.Id, Role = Role.Resident, BuildingId = factory.BuildingId },
                new HouseholdMember { PersonId = person.Id, HouseholdId = lease.HouseholdId, From = from, Until = until });
            return account;
        }
    }

    [Fact]
    public async Task LeaseExpiryRemindersUseExclusiveUtcWindowAndDoNotRepeatAfterAmendment()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = new DateTimeOffset(2035, 2, 1, 18, 0, 0, TimeSpan.FromHours(-7)).ToUniversalTime();
        var today = new DateOnly(2035, 2, 2);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        lease.From = today.AddDays(-10);
        lease.Until = today.AddDays(30);
        var former = new Person { DisplayName = "Synthetic former tenant", Email = "former@example.invalid", Phone = SyntheticContacts.Phone };
        var formerAccount = new UserAccount { ObjectId = Guid.NewGuid(), PersonId = former.Id };
        db.AddRange(former, formerAccount,
            new RoleAssignment { UserAccountId = formerAccount.Id, Role = Role.Resident, BuildingId = factory.BuildingId },
            new HouseholdMember { PersonId = former.Id, HouseholdId = lease.HouseholdId, From = lease.From, Until = today });
        var eligible = new List<Guid> { lease.Id };
        var excluded = new List<Guid>();
        foreach (var days in new[] { 1, 31, 0, -1 })
        {
            var other = new Lease
            {
                UnitId = (await IntegrityUnitAsync()).Id,
                HouseholdId = lease.HouseholdId,
                From = today.AddDays(-10),
                Until = today.AddDays(days)
            };
            db.Leases.Add(other);
            (days == 1 ? eligible : excluded).Add(other.Id);
        }
        var cancelled = new Lease
        {
            UnitId = (await IntegrityUnitAsync()).Id,
            HouseholdId = lease.HouseholdId,
            From = today.AddDays(-10),
            Until = today.AddDays(10),
            Cancelled = true
        };
        db.Leases.Add(cancelled);
        excluded.Add(cancelled.Id);
        var draft = new LeaseDraft
        {
            UnitId = lease.UnitId,
            HouseholdId = lease.HouseholdId,
            From = today,
            Until = today.AddDays(10)
        };
        db.LeaseDrafts.Add(draft);
        excluded.Add(draft.Id);
        await db.SaveChangesAsync();
        var manager = await db.Accounts.Where(a => a.ObjectId == ApiFactory.ManagerOid).Select(a => a.Id).SingleAsync();
        var admin = await db.Accounts.Where(a => a.ObjectId == ApiFactory.AdminOid).Select(a => a.Id).SingleAsync();
        var existing = new OutboxMessage
        {
            Key = $"lease-expiry:{lease.Id}:{manager}",
            Kind = "lease.expiring",
            ResourceId = lease.Id,
            RecipientId = manager,
            CreatedAt = now.AddDays(-1),
            DeliveredAt = now.AddDays(-1)
        };
        db.Outbox.Add(existing);
        db.Notifications.Add(new Notification
        {
            Id = existing.Id,
            UserAccountId = manager,
            Kind = existing.Kind,
            ResourceId = lease.Id,
            At = now.AddDays(-1)
        });
        await db.SaveChangesAsync();

        await Task.WhenAll(RunLeaseJobsAtAsync(now), RunLeaseJobsAtAsync(now));
        lease.Until = today.AddDays(29);
        await db.SaveChangesAsync();
        await RunLeaseJobsAtAsync(now.AddHours(1));
        var notices = await db.Notifications.AsNoTracking().Where(n => n.Kind == "lease.expiring").ToListAsync();
        Assert.Equal(eligible.Order(), notices.Select(n => n.ResourceId).Distinct().Order());
        foreach (var id in eligible)
            Assert.Equal(new[] { manager, admin, factory.ResidentId }.Order(),
                notices.Where(n => n.ResourceId == id).Select(n => n.UserAccountId).Order());
        Assert.DoesNotContain(notices, n => excluded.Contains(n.ResourceId));
        Assert.Contains(notices, n => n.Id == existing.Id && n.At == now.AddDays(-1));
        Assert.Equal(notices.Count, await db.Outbox.CountAsync(o => o.Kind == "lease.expiring"));
    }

    [Fact]
    public async Task LeaseExpiryRemindersSkipTheBuildingLockWhenEveryRecipientHasBeenNotified()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = new DateTimeOffset(2035, 2, 2, 1, 0, 0, TimeSpan.Zero);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        lease.From = today.AddDays(-10);
        lease.Until = today.AddDays(7);
        await db.SaveChangesAsync();
        await RunLeaseJobsAtAsync(now);
        Assert.Equal(3, await db.Notifications.CountAsync(n => n.ResourceId == lease.Id && n.Kind == "lease.expiring"));

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Buildings] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {factory.BuildingId}");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await RunLeaseJobsAtAsync(now.AddMinutes(1), timeout.Token);

        Assert.Equal(3, await db.Outbox.CountAsync(o => o.ResourceId == lease.Id && o.Kind == "lease.expiring"));
    }

    [Fact]
    public async Task SettledLeaseReminderScanUsesAConstantNumberOfSqlReads()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OperationsDbContext>();
        var now = new DateTimeOffset(2035, 2, 2, 1, 0, 0, TimeSpan.Zero);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        lease.From = today.AddDays(-10);
        lease.Until = today.AddDays(7);
        await db.SaveChangesAsync();
        await RunLeaseJobsAtAsync(now);
        var oneLease = await CountWorkerReads();

        for (var i = 0; i < 4; i++)
            db.Leases.Add(new Lease
            {
                UnitId = (await IntegrityUnitAsync()).Id,
                HouseholdId = lease.HouseholdId,
                From = lease.From,
                Until = lease.Until
            });
        await db.SaveChangesAsync();
        await RunLeaseJobsAtAsync(now);
        Assert.Equal(15, await db.Notifications.CountAsync(n => n.Kind == "lease.expiring"));
        Assert.Equal(oneLease, await CountWorkerReads());

        async Task<int> CountWorkerReads()
        {
            var counter = new WorkerReadCounter();
            var options = new DbContextOptionsBuilder<OperationsDbContext>()
                .UseSqlServer(db.Database.GetConnectionString()).AddInterceptors(counter).Options;
            await using var workerDb = new OperationsDbContext(options);
            await new ScheduledOperations(workerDb, new WorkOrderClock(now), services.GetRequiredService<ReadCache>(),
                services.GetRequiredService<AuditFailureWriter>()).RunAsync(default);
            return counter.Reads;
        }
    }

    private sealed class WorkerReadCounter : DbCommandInterceptor
    {
        public int Reads { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Reads++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task LeaseExpiryReminderRechecksWindowAfterAWaitingAmendment()
    {
        await using var writerScope = factory.Services.CreateAsyncScope();
        await using var observerScope = factory.Services.CreateAsyncScope();
        var writer = writerScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var observer = observerScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        var now = new DateTimeOffset(2035, 2, 2, 1, 0, 0, TimeSpan.Zero);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var lease = await writer.Leases.SingleAsync(l => l.UnitId == factory.UnitId, ct);
        lease.From = today.AddDays(-10);
        lease.Until = today.AddDays(7);
        var person = new Person { DisplayName = "Synthetic new tenant", Email = "new-tenant@example.invalid", Phone = SyntheticContacts.Phone };
        var account = new UserAccount { ObjectId = Guid.NewGuid(), PersonId = person.Id };
        writer.AddRange(person, account,
            new RoleAssignment { UserAccountId = account.Id, Role = Role.Resident, BuildingId = factory.BuildingId });
        await writer.SaveChangesAsync(ct);

        await using var tx = await writer.Database.BeginTransactionAsync(ct);
        await writer.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Buildings] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {factory.BuildingId}", ct);
        await LeaseRules.LockUnitAsync(writer, lease.UnitId, ct);
        var session = await writer.Database.SqlQuery<short>($"SELECT @@SPID AS [Value]").SingleAsync(ct);
        var worker = RunLeaseJobsAtAsync(now, ct);
        try
        {
            var blocked = false;
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!worker.IsCompleted && DateTime.UtcNow < deadline)
            {
                blocked = await observer.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests AS r
                    CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) AS s
                    WHERE r.blocking_session_id = {session}
                      AND CHARINDEX(N'FROM [Buildings] WITH (UPDLOCK, HOLDLOCK)', s.text) > 0
                    """).SingleAsync(ct) == 1;
                if (blocked) break;
                await Task.Delay(25, ct);
            }
            Assert.True(blocked, "The worker must reach the building guard after its candidate scan.");
            lease.Until = today.AddDays(60);
            writer.Members.Add(new HouseholdMember { PersonId = person.Id, HouseholdId = lease.HouseholdId, From = today });
            await writer.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally
        {
            await tx.DisposeAsync();
            await worker;
        }

        Assert.False(await observer.Outbox.AnyAsync(o => o.ResourceId == lease.Id && o.Kind == "lease.expiring", ct));
        await RunLeaseJobsAtAsync(now.AddDays(30), ct);
        Assert.Single(await observer.Notifications.Where(n => n.ResourceId == lease.Id && n.Kind == "lease.expiring" &&
            n.UserAccountId == account.Id).ToListAsync(ct));
    }

    [Fact]
    public async Task LeaseExpiryReminderFailureRollsBackEndingAndRetriesWithoutDuplicates()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        lease.Until = today.AddDays(10);
        var expired = new Lease
        {
            UnitId = (await IntegrityUnitAsync()).Id,
            HouseholdId = lease.HouseholdId,
            From = today.AddDays(-10),
            Until = today
        };
        db.Leases.Add(expired);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER [TR_Test_RejectLeaseNotifications] ON [Notifications] AFTER INSERT AS
            BEGIN
                THROW 51002, 'Synthetic lease notification write failure.', 1;
            END
            """);
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => RunLeaseJobsAtAsync(now));
            Assert.False(await db.Outbox.AnyAsync(o => o.Kind == "lease.expiring"));
            Assert.False(await db.Notifications.AnyAsync(n => n.Kind == "lease.expiring"));
            Assert.Null(await db.Leases.Where(l => l.Id == expired.Id).Select(l => l.EndedAt).SingleAsync());
            Assert.False(await db.Audit.AnyAsync(a => a.ResourceId == expired.Id && a.Action == "lease.ended"));
            Assert.True(await db.Audit.AnyAsync(a => a.Action == "scheduled.run" && a.Outcome == "Failure"));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [TR_Test_RejectLeaseNotifications];");
        }

        await Task.WhenAll(RunLeaseJobsAtAsync(now), RunLeaseJobsAtAsync(now));
        await RunLeaseJobsAtAsync(now.AddMinutes(1));
        var recipients = await db.Outbox.AsNoTracking().Where(o => o.Kind == "lease.expiring" &&
            o.ResourceId == lease.Id).ToListAsync();
        Assert.Equal(3, recipients.Count);
        Assert.Contains(recipients, o => o.RecipientId == factory.ResidentId);
        Assert.All(recipients, o => Assert.NotNull(o.DeliveredAt));
        Assert.Equal(recipients.Select(o => o.Id).Order(),
            (await db.Notifications.Where(n => n.ResourceId == lease.Id && n.Kind == "lease.expiring")
                .Select(n => n.Id).ToListAsync()).Order());
        Assert.Equal(now, await db.Leases.Where(l => l.Id == expired.Id).Select(l => l.EndedAt).SingleAsync());
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == expired.Id && a.Action == "lease.ended"));
    }

    private async Task RunLeaseJobsAtAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await new ScheduledOperations(services.GetRequiredService<OperationsDbContext>(), new WorkOrderClock(now),
            services.GetRequiredService<ReadCache>(), services.GetRequiredService<AuditFailureWriter>()).RunAsync(ct);
    }

    [Fact]
    public async Task DatabaseBackupRestoresOperationalDataAndAuditProtections()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var source = db.Database.GetDbConnection().Database;
        var restored = $"BuildingOpsRestore_{Guid.NewGuid():N}";
        var path = $"/var/opt/mssql/data/{source}.bak";
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(db.Database.GetConnectionString())
        { InitialCatalog = "master" };
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        async Task Execute(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 120;
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
        try
        {
            await Execute($"BACKUP DATABASE [{source}] TO DISK = N'{path}' WITH INIT, CHECKSUM");
            await Execute($"RESTORE VERIFYONLY FROM DISK = N'{path}' WITH CHECKSUM");
            await Execute($"""
                RESTORE DATABASE [{restored}] FROM DISK = N'{path}' WITH
                MOVE N'{source}' TO N'/var/opt/mssql/data/{restored}.mdf',
                MOVE N'{source}_log' TO N'/var/opt/mssql/data/{restored}_log.ldf', CHECKSUM
                """);
            await using var check = connection.CreateCommand();
            check.CommandText = $"SELECT COUNT(*) FROM [{restored}].[dbo].[Buildings]";
            Assert.Equal(2, (int)(await check.ExecuteScalarAsync())!);
            check.CommandText = $"SELECT COUNT(*) FROM [{restored}].sys.triggers WHERE [name] = 'TR_Audit_Immutable'";
            Assert.Equal(1, (int)(await check.ExecuteScalarAsync())!);
        }
        finally
        {
            await Execute($"IF DB_ID(N'{restored}') IS NOT NULL BEGIN ALTER DATABASE [{restored}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{restored}]; END");
        }
    }

    [Fact]
    public async Task WorkOrderListFiltersBeforePagingAndUsesStableDateSort()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var existing = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        const string search = "O'Brien's 25% estimate";
        existing.Title = search;
        var matching = new WorkOrder
        {
            BuildingId = existing.BuildingId,
            UnitId = existing.UnitId,
            ReportedBy = existing.ReportedBy,
            Title = search,
            Status = existing.Status,
            CreatedAt = existing.CreatedAt.AddDays(1),
            DueAt = existing.DueAt
        };
        var nonMatching = new WorkOrder
        {
            BuildingId = existing.BuildingId,
            UnitId = existing.UnitId,
            ReportedBy = existing.ReportedBy,
            Title = "O'Brien's 25X estimate",
            Status = existing.Status,
            CreatedAt = existing.CreatedAt.AddDays(-1),
            DueAt = existing.DueAt
        };
        db.WorkOrders.AddRange(matching, nonMatching);
        await db.SaveChangesAsync();

        using var manager = factory.Client(ApiFactory.ManagerOid);
        var url = $"/api/v1/work-orders?buildingId={factory.BuildingId}&search={Uri.EscapeDataString(search)}&pageSize=1";
        var oldest = await manager.GetFromJsonAsync<Page<WorkOrder>>($"{url}&sort=oldest", Json);
        Assert.NotNull(oldest);
        Assert.Equal(2, oldest.Total);
        Assert.Equal(1, oldest.PageSize);
        Assert.Equal(existing.Id, Assert.Single(oldest.Items).Id);
        var next = await manager.GetFromJsonAsync<Page<WorkOrder>>($"{url}&sort=oldest&page=2", Json);
        Assert.NotNull(next);
        Assert.Equal(2, next.PageNumber);
        Assert.Equal(matching.Id, Assert.Single(next.Items).Id);
        var newest = await manager.GetFromJsonAsync<Page<WorkOrder>>(url, Json);
        Assert.NotNull(newest);
        Assert.Equal(matching.Id, Assert.Single(newest.Items).Id);

        using var badPage = await manager.GetAsync($"{url}&page=0");
        var problem = await ReadProblemAsync(badPage, HttpStatusCode.BadRequest);
        Assert.Equal("urn:building-operations:problem:invalid_pagination", problem.GetProperty("type").GetString());
        using var badSort = await manager.GetAsync($"{url}&sort=unknown");
        problem = await ReadProblemAsync(badSort, HttpStatusCode.BadRequest);
        Assert.Equal("urn:building-operations:problem:invalid_sort", problem.GetProperty("type").GetString());
    }

    [Fact]
    public async Task RepairTextIsValidatedAndCsvQuotesSpreadsheetSensitiveTitles()
    {
        using var client = factory.Client(ApiFactory.ManagerOid);
        const string title = "+ O'Brien's \"quoted\", estimate";
        const string description = "Literal <strong>repair details</strong> & estimate.";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var unitId = await db.WorkOrders.Where(w => w.Id == factory.WorkOrderId)
            .Select(w => w.UnitId).SingleAsync();
        const string path = "/api/v1/work-orders";

        using var invalid = await client.PostAsJsonAsync(path, new { unitId, title, description = new string('x', 4001) });
        var problem = await ReadProblemAsync(invalid, HttpStatusCode.BadRequest);
        Assert.NotEmpty(problem.GetProperty("errors").GetProperty("Description").EnumerateArray());
        Assert.False(await db.WorkOrders.AnyAsync(w => w.Title == title));

        using var valid = await client.PostAsJsonAsync(path, new { unitId, title, description });
        var repair = await ReadCreatedAsync(valid, path);
        var id = repair.GetProperty("id").GetGuid();
        using var detail = await client.GetAsync($"{path}/{id}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Equal("application/json", detail.Content.Headers.ContentType?.MediaType);
        var stored = (await detail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("workOrder");
        Assert.Equal(title, stored.GetProperty("title").GetString());
        Assert.Equal(description, stored.GetProperty("description").GetString());

        using var csv = await client.GetAsync($"/api/v1/buildings/{factory.BuildingId}/work-orders.csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", csv.Content.Headers.ContentDisposition?.DispositionType);
        var record = Assert.Single((await csv.Content.ReadAsStringAsync()).Split("\r\n"), row => row.StartsWith($"{id},"));
        Assert.StartsWith($"{id},\"'+ O'Brien's \"\"quoted\"\", estimate\",", record);
    }

    [Fact]
    public async Task BuildingCreateLocationIdentifiesTheReadableBuilding()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var response = await admin.PostAsJsonAsync("/api/v1/buildings",
            new { name = "Synthetic contract building", address = "Example" });
        var id = (await ReadCreatedAsync(response, "/api/v1/buildings")).GetProperty("id").GetGuid();
        var building = await admin.GetFromJsonAsync<Building>(response.Headers.Location, Json);
        Assert.NotNull(building);
        Assert.Equal(id, building.Id);
    }

    private static async Task<JsonElement> ReadCreatedAsync(HttpResponseMessage response, string collection)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = result.GetProperty("id").GetGuid();
        Assert.Equal($"{collection}/{id}", response.Headers.Location?.OriginalString);
        return result;
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        Assert.Equal(Assert.Single(response.Headers.GetValues("X-Correlation-ID")), problem.GetProperty("traceId").GetString());
        return problem;
    }

    private FailureLogCapture CaptureCacheLogs()
    {
        var logs = new FailureLogCapture(LogLevel.Debug);
        factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        return logs;
    }

    private static async Task<JsonElement> ReadCacheAsync(HttpClient client, string path, FailureLogCapture logs,
        string target, string outcome)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var id = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        var entry = Assert.Single(logs.Entries, entry => entry.State.Contains(new("CorrelationId", id))
            && entry.State.Contains(new("CacheTarget", target)));
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Contains(new KeyValuePair<string, object?>("CacheOutcome", outcome), entry.State);
        Assert.Equal(new[] { "CacheTarget", "CacheOutcome", "CorrelationId", "{OriginalFormat}" },
            entry.State.Select(field => field.Key));
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    internal sealed class FailureLogCapture(LogLevel minimum = LogLevel.Warning) : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Message, bool HasException, KeyValuePair<string, object?>[] State)> Entries { get; } = new();
        public string Serialized => JsonSerializer.Serialize(Entries.Select(entry =>
            new { entry.Level, entry.Message, entry.HasException, entry.State }));
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel level) => level >= minimum;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Dispose() { }

        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level))
                Entries.Enqueue((level, formatter(state, exception), exception is not null,
                    state is IEnumerable<KeyValuePair<string, object?>> fields ? fields.ToArray() : []));
        }
    }

    private static async Task<WorkOrder> Move(HttpClient client, WorkOrder work, string status)
    {
        var response = await client.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions", new { status, version = work.Version });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<WorkOrder>(Json))!;
    }
}
