using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task AuditMigrationPreservesLegacyRecordsWithoutInventingHistoricalFields()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var migrator = db.GetService<IMigrator>();
        var auditMigration = db.Database.GetMigrations()
            .Single(m => m.EndsWith("_StructuredAuditRecords", StringComparison.Ordinal));
        var previous = db.Database.GetMigrations()
            .TakeWhile(m => m != auditMigration).Last();
        await migrator.MigrateAsync(previous);
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.triggers WHERE [name] LIKE N'TR%[_]AuditCapture'").SingleAsync());
        var id = Guid.NewGuid();
        var resource = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [Audit] ([Id], [ActorId], [BuildingId], [ResourceId], [Action], [At], [CorrelationId])
            VALUES ({id}, NULL, NULL, {resource}, N'legacy.synthetic', {at}, N'legacy-correlation')
            """);
        await migrator.MigrateAsync(auditMigration);
        Assert.Equal(auditMigration, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.triggers WHERE [name] LIKE N'TR%[_]AuditCapture'").SingleAsync());
        var hybridMigration = db.Database.GetMigrations()
            .Single(m => m.EndsWith("_HybridAuditCapture", StringComparison.Ordinal));
        await migrator.MigrateAsync(hybridMigration);
        Assert.Equal(hybridMigration, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Equal(11, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.triggers WHERE [name] LIKE N'TR%[_]AuditCapture'").SingleAsync());
        var row = await db.Audit.AsNoTracking().SingleAsync(a => a.Id == id);
        Assert.Equal(resource, row.ResourceId);
        Assert.Equal(at, row.At);
        Assert.Equal("legacy.synthetic", row.Action);
        Assert.Equal("legacy-correlation", row.CorrelationId);
        Assert.Null(row.ActorId);
        Assert.Equal("Unknown", row.EntityType);
        Assert.Equal("Unknown", row.ActorType);
        Assert.Equal("Unknown", row.Outcome);
        Assert.Equal("{}", row.ChangesJson);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task ReapplyingUnchangedLeasePreservesSuccessfulNoOpAndUnchangedValues()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.AsNoTracking().SingleAsync(l => l.UnitId == factory.UnitId);
        var response = await manager.PutAsJsonAsync($"/api/v1/leases/{lease.Id}",
            new { lease.From, lease.Until, lease.MonthlyRent, lease.Cancelled, lease.Version });
        response.EnsureSuccessStatusCode();
        var audit = await db.Audit.SingleAsync(a => a.ResourceId == lease.Id && a.Action == "lease.updated");
        Assert.Equal("Success", audit.Outcome);
        using var changes = JsonDocument.Parse(audit.ChangesJson);
        var change = changes.RootElement.GetProperty("changes")[0];
        Assert.Equal("Modified", change.GetProperty("operation").GetString());
        Assert.Equal(change.GetProperty("before").GetRawText(), change.GetProperty("after").GetRawText());
    }

    [Fact]
    public async Task RequiredAuditFamiliesCaptureActorEntityChangesOutcomeAndCorrelation()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var from = until.AddMonths(-1);
        var responses = new List<HttpResponseMessage>();
        responses.Add(await admin.PostAsJsonAsync($"/api/v1/accounts/{factory.TechnicianId}/roles",
            new { role = "Resident", buildingId = factory.BuildingId }));
        responses.Add(await manager.PutAsJsonAsync($"/api/v1/leases/{lease.Id}",
            new { lease.From, lease.Until, monthlyRent = lease.MonthlyRent + 1, cancelled = false, lease.Version }));
        responses.Add(await manager.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions",
            new { status = "Triaged", work.Version }));
        responses.Add(await manager.PostAsJsonAsync("/api/v1/announcements", new
        {
            buildingId = factory.BuildingId,
            title = "PRIVATE TITLE",
            body = "PRIVATE ANNOUNCEMENT BODY",
            publishAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            expiresAt = DateTimeOffset.UtcNow.AddDays(1)
        }));
        foreach (var response in responses) response.EnsureSuccessStatusCode();

        var bill = new
        {
            buildingId = factory.BuildingId,
            from,
            until,
            sharedCost = 10m,
            allocation = "Equal",
            dueDate = until.AddDays(14)
        };
        var issued = await manager.PostAsJsonAsync("/api/v1/billing-runs", bill);
        issued.EnsureSuccessStatusCode();
        responses.Add(issued);
        (await manager.PostAsJsonAsync("/api/v1/billing-runs", bill)).EnsureSuccessStatusCode();
        var statement = await db.Statements.FirstAsync(s => s.UnitId == factory.UnitId);
        var payment = new { idempotencyKey = Guid.NewGuid(), amount = 1m };
        var paid = await resident.PostAsJsonAsync($"/api/v1/statements/{statement.Id}/simulated-payments", payment);
        paid.EnsureSuccessStatusCode();
        responses.Add(paid);
        (await resident.PostAsJsonAsync($"/api/v1/statements/{statement.Id}/simulated-payments", payment)).EnsureSuccessStatusCode();

        var audits = await db.Audit.AsNoTracking().Where(a => !a.Action.StartsWith("database.")).ToListAsync();
        foreach (var response in responses)
        {
            var correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
            var events = audits.Where(a => a.CorrelationId == correlation).ToArray();
            Assert.NotEmpty(events);
            Assert.All(events, a =>
            {
                Assert.NotNull(a.ActorId);
                Assert.Equal("Account", a.ActorType);
                Assert.Equal("Success", a.Outcome);
                Assert.NotEqual("Unknown", a.EntityType);
                Assert.NotEqual(Guid.Empty, a.ResourceId);
                Assert.Equal(TimeSpan.Zero, a.At.Offset);
                using var change = JsonDocument.Parse(a.ChangesJson);
                Assert.NotEmpty(change.RootElement.GetProperty("changes").EnumerateArray());
            });
        }
        Assert.Single(audits, a => a.Action == "billing_run.issued");
        Assert.Equal(await db.Statements.CountAsync(), audits.Count(a => a.Action == "statement.issued"));
        Assert.Single(audits, a => a.Action == "payment.simulated");
        var correlations = responses.Select(r => Assert.Single(r.Headers.GetValues("X-Correlation-ID"))).ToArray();
        var databaseEvents = await db.Audit.AsNoTracking().Where(a =>
            a.Action.StartsWith("database.") && correlations.Contains(a.CorrelationId)).ToListAsync();
        foreach (var type in new[] { "RoleAssignment", "Lease", "WorkOrder", "StatusHistory", "Announcement",
            "BillingRun", "Statement", "StatementLine", "SimulatedPayment" })
            Assert.Contains(databaseEvents, a => a.EntityType == type);
        Assert.All(databaseEvents, a =>
        {
            Assert.Equal("Account", a.ActorType);
            Assert.NotNull(a.ActorId);
            Assert.Equal("Success", a.Outcome);
            Assert.Equal(TimeSpan.Zero, a.At.Offset);
            Assert.DoesNotContain("PRIVATE", a.ChangesJson);
        });
        var transition = audits.Single(a => a.Action == "work_order.transitioned");
        using var delta = JsonDocument.Parse(transition.ChangesJson);
        var workChange = delta.RootElement.GetProperty("changes").EnumerateArray()
            .Single(c => c.GetProperty("entityType").GetString() == nameof(WorkOrder));
        Assert.Equal("Submitted", workChange.GetProperty("before").GetProperty("Status").GetString());
        Assert.Equal("Triaged", workChange.GetProperty("after").GetProperty("Status").GetString());
        Assert.DoesNotContain("PRIVATE", string.Join("", audits.Select(a => a.ChangesJson)));

        var viewer = await admin.GetFromJsonAsync<Page<AuditView>>("/api/v1/audit?pageSize=100", Json);
        Assert.Contains(viewer!.Items, a => a.EntityType == nameof(Statement) && a.Outcome == "Success");
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync($"/api/v1/audit?buildingId={factory.BuildingId}")).StatusCode);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"/api/v1/audit?buildingId={factory.BuildingId}")).StatusCode);
    }

    [Fact]
    public async Task FailedImportantOperationsSurviveRollbackWithoutClaimingCommittedChanges()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        var attempts = new[]
        {
            await resident.PostAsJsonAsync($"/api/v1/accounts/{factory.TechnicianId}/roles",
                new { role = "Administrator" }),
            await manager.PutAsJsonAsync($"/api/v1/leases/{lease.Id}",
                new { from = lease.From, until = lease.From, monthlyRent = 1, cancelled = false, lease.Version }),
            await manager.PostAsJsonAsync($"/api/v1/work-orders/{factory.WorkOrderId}/transitions",
                new { status = "Triaged", version = new byte[8] }),
            await manager.PostAsJsonAsync($"/api/v1/meters/{Guid.NewGuid()}/readings",
                ReadingInput(lease.From, 1)),
            await manager.PostAsJsonAsync("/api/v1/billing-runs",
                new { buildingId = factory.BuildingId, from = lease.From, until = lease.From, allocation = "Equal" }),
            await resident.PostAsJsonAsync($"/api/v1/statements/{Guid.NewGuid()}/simulated-payments",
                new { idempotencyKey = Guid.NewGuid(), amount = 1m }),
            await manager.PostAsJsonAsync("/api/v1/announcements",
                new { buildingId = factory.BuildingId, title = "", body = "DO NOT STORE THIS BODY" })
        };
        Assert.All(attempts, response => Assert.False(response.IsSuccessStatusCode));
        foreach (var response in attempts)
        {
            var correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
            var entry = await db.Audit.AsNoTracking().SingleAsync(a => a.CorrelationId == correlation);
            Assert.Equal("Failure", entry.Outcome);
            Assert.Equal("Account", entry.ActorType);
            Assert.Null(entry.BuildingId);
            Assert.NotEqual("Unknown", entry.EntityType);
            Assert.NotEqual(Guid.Empty, entry.ResourceId);
            Assert.Contains("\"committed\":false", entry.ChangesJson);
            Assert.DoesNotContain("DO NOT STORE", entry.ChangesJson);
        }
        Assert.Empty(await db.Audit.Where(a => a.Outcome == "Success" && !a.Action.StartsWith("database.")).ToListAsync());
        Assert.Empty(await db.History.ToListAsync());
        Assert.Empty(await db.Statements.ToListAsync());
        Assert.Equal(WorkStatus.Submitted, (await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId)).Status);
    }

    [Fact]
    public async Task FailureAfterCommitDoesNotMisrepresentPersistedChangesAsRolledBack()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        var originalRent = lease.MonthlyRent;
        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            TraceIdentifier = $"after-commit-{Guid.NewGuid():N}",
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", ApiFactory.ManagerOid.ToString())], "Test"))
        };
        context.Request.RouteValues["id"] = lease.Id.ToString();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
            new EndpointMetadataCollection(new AuditOperationAttribute("lease.updated", nameof(Lease))), "Synthetic commit failure"));
        var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var previousContext = http.HttpContext;
        http.HttpContext = context;
        try
        {
            var changes = scope.ServiceProvider.GetRequiredService<Changes>();
            var middleware = new AuditFailureMiddleware(async _ =>
            {
                lease.MonthlyRent++;
                await changes.RecordAsync("lease.updated", lease.Id, factory.BuildingId, default);
                await changes.SaveAsync(default);
                throw new DomainException(500, "synthetic_after_commit", "Synthetic failure after commit.");
            });
            await Assert.ThrowsAsync<DomainException>(() => middleware.InvokeAsync(context,
                scope.ServiceProvider.GetRequiredService<AuditFailureWriter>()));
        }
        finally { http.HttpContext = previousContext; }
        var rows = await db.Audit.AsNoTracking().Where(a => a.CorrelationId == context.TraceIdentifier).ToListAsync();
        Assert.Single(rows, a => a.Outcome == "Success" && a.Action == "lease.updated");
        Assert.Single(rows, a => a.Outcome == "Success" && a.Action == "database.Lease.updated");
        var failed = Assert.Single(rows, a => a.Outcome == "Failure");
        Assert.Contains("\"committed\":true", failed.ChangesJson);
        Assert.Equal(originalRent + 1, await db.Leases.AsNoTracking().Where(l => l.Id == lease.Id).Select(l => l.MonthlyRent).SingleAsync());
    }

    [Fact]
    public async Task ScheduledAuditUsesSystemAndPerRunCorrelationAndPreservesFailureAfterRollback()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        (await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId)).DueAt = now.AddHours(-1);
        var announcement = new Announcement
        {
            BuildingId = factory.BuildingId,
            Title = "Synthetic scheduler audit",
            Body = "Private body",
            PublishAt = now.AddMinutes(-2),
            ExpiresAt = now.AddHours(1)
        };
        db.Announcements.Add(announcement);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER [TR_Test_RejectNotifications] ON [Notifications] AFTER INSERT AS
            BEGIN
                THROW 51002, 'Synthetic notification write failure.', 1;
            END
            """);
        var jobs = scope.ServiceProvider.GetRequiredService<ScheduledOperations>();
        await Assert.ThrowsAsync<DbUpdateException>(() => jobs.RunAsync(default));
        Assert.False(await db.WorkOrders.AsNoTracking().Where(w => w.Id == factory.WorkOrderId).Select(w => w.SlaBreached).SingleAsync());
        Assert.False(await db.Announcements.AsNoTracking().Where(a => a.Id == announcement.Id).Select(a => a.Published).SingleAsync());
        var failed = Assert.Single(await db.Audit.AsNoTracking().Where(a => a.Outcome == "Failure").ToListAsync());
        Assert.Equal("Failure", failed.Outcome);
        Assert.Equal("System", failed.ActorType);
        Assert.Equal("ScheduledRun", failed.EntityType);
        Assert.Null(failed.ActorId);
        Assert.Equal(failed.ResourceId.ToString("N"), failed.CorrelationId);
        Assert.Contains("\"committed\":false", failed.ChangesJson);

        db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [TR_Test_RejectNotifications];");
        await jobs.RunAsync(default);
        var success = await db.Audit.AsNoTracking().Where(a => a.Outcome == "Success" && !a.Action.StartsWith("database.")).ToListAsync();
        Assert.Contains(success, a => a.Action == "announcement.published");
        Assert.Contains(success, a => a.Action == "work_order.sla_breached");
        var firstCorrelation = Assert.Single(success.Select(a => a.CorrelationId).Distinct());
        Assert.NotEqual(failed.CorrelationId, firstCorrelation);
        Assert.All(success, a =>
        {
            Assert.Equal("System", a.ActorType);
            Assert.Null(a.ActorId);
            Assert.NotEqual("Unknown", a.EntityType);
            Assert.Equal(TimeSpan.Zero, a.At.Offset);
            Assert.Contains("\"before\":", a.ChangesJson);
            Assert.Contains("\"after\":", a.ChangesJson);
            Assert.DoesNotContain("Private body", a.ChangesJson);
        });
        jobs = new ScheduledOperations(db, new WorkOrderClock(now.AddHours(2)),
            scope.ServiceProvider.GetRequiredService<ReadCache>(), scope.ServiceProvider.GetRequiredService<AuditFailureWriter>());
        await jobs.RunAsync(default);
        var expired = await db.Audit.AsNoTracking().SingleAsync(a => a.Action == "announcement.expired");
        Assert.NotEqual(firstCorrelation, expired.CorrelationId);
    }

    [Fact]
    public async Task ReadingCorrectionsAreAppendOnlyConcurrentSafeAndDriveBilling()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var from = until.AddMonths(-1);
        var created = await manager.PostAsJsonAsync("/api/v1/meters",
            new
            {
                buildingId = factory.BuildingId,
                unitId = factory.UnitId,
                serialNumber = "audit-meter",
                utility = "water",
                unitOfMeasure = "m3",
                installedOn = new DateOnly(2020, 1, 1)
            });
        created.EnsureSuccessStatusCode();
        var meter = (await created.Content.ReadFromJsonAsync<Meter>(Json))!;
        foreach (var (day, value) in new[] { (from, 10m), (until, 20m) })
            (await manager.PostAsJsonAsync($"/api/v1/meters/{meter.Id}/readings", ReadingInput(day, value))).EnsureSuccessStatusCode();
        (await manager.PostAsJsonAsync("/api/v1/tariffs",
            new { buildingId = factory.BuildingId, utility = "water", effectiveFrom = from, rate = 2m })).EnsureSuccessStatusCode();
        var bill = new
        {
            buildingId = factory.BuildingId,
            from,
            until,
            sharedCost = 0m,
            allocation = "Equal",
            dueDate = until.AddDays(14)
        };
        var preview = await manager.PostAsJsonAsync("/api/v1/billing-runs/preview", bill);
        preview.EnsureSuccessStatusCode();
        var old = (await preview.Content.ReadFromJsonAsync<List<JsonElement>>())!;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var reading = await db.Readings.SingleAsync(r => r.MeterId == meter.Id && r.Date == until);
        var path = $"/api/v1/readings/{reading.Id}/corrections";
        var correction = new { value = 25m, reason = "PRIVATE CORRECTION REASON", expectedSequence = 0 };
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PostAsJsonAsync(path, correction)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync(path,
            new { value = 25m, reason = " ", expectedSequence = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(path,
            new { value = 5m, reason = "Invalid decrease", expectedSequence = 0 })).StatusCode);
        var parallel = await Task.WhenAll(manager.PostAsJsonAsync(path, correction), manager.PostAsJsonAsync(path, correction));
        Assert.Single(parallel, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(parallel, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(20m, (await db.Readings.AsNoTracking().SingleAsync(r => r.Id == reading.Id)).Value);
        var saved = await db.ReadingCorrections.SingleAsync(c => c.ReadingId == reading.Id);
        Assert.Equal(20m, saved.PreviousValue);
        Assert.Equal(25m, saved.Value);
        Assert.Equal(1, saved.Sequence);
        Assert.Equal(correction.reason, saved.Reason);
        var audit = await db.Audit.SingleAsync(a => a.ResourceId == saved.Id && a.Action == "meter.reading_corrected");
        Assert.Equal(nameof(MeterReadingCorrection), audit.EntityType);
        Assert.DoesNotContain(correction.reason, audit.ChangesJson);
        var databaseCorrection = await db.Audit.SingleAsync(a =>
            a.ResourceId == saved.Id && a.Action == "database.MeterReadingCorrection.inserted");
        Assert.Equal(audit.CorrelationId, databaseCorrection.CorrelationId);
        Assert.Equal(audit.ActorId, databaseCorrection.ActorId);
        Assert.Equal(factory.BuildingId, databaseCorrection.BuildingId);
        Assert.DoesNotContain(correction.reason, databaseCorrection.ChangesJson);
        var readingIds = await db.Readings.Where(r => r.MeterId == meter.Id).Select(r => r.Id).ToArrayAsync();
        Assert.Equal(2, await db.Audit.CountAsync(a =>
            readingIds.Contains(a.ResourceId) && a.Action == "database.MeterReading.inserted"));
        var effective = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/meters/{meter.Id}/readings");
        Assert.Equal(25m, effective.GetProperty("items")[0].GetProperty("value").GetDecimal());
        Assert.Equal(20m, effective.GetProperty("items")[0].GetProperty("originalValue").GetDecimal());
        var history = await manager.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(1, history.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(path)).StatusCode);

        var stalePreview = await manager.PostAsJsonAsync("/api/v1/billing-runs", new
        {
            bill.buildingId,
            bill.from,
            bill.until,
            bill.sharedCost,
            bill.allocation,
            bill.dueDate,
            expectedFingerprints = old.Select(p => p.GetProperty("fingerprint").GetString()).ToArray()
        });
        Assert.Equal(HttpStatusCode.Conflict, stalePreview.StatusCode);
        var updated = await manager.PostAsJsonAsync("/api/v1/billing-runs/preview", bill);
        var fresh = (await updated.Content.ReadFromJsonAsync<List<JsonElement>>())!;
        var oldTotal = old.Single(s => s.GetProperty("unitId").GetGuid() == factory.UnitId).GetProperty("total").GetDecimal();
        var newTotal = fresh.Single(s => s.GetProperty("unitId").GetGuid() == factory.UnitId).GetProperty("total").GetDecimal();
        Assert.Equal(10m, newTotal - oldTotal);
        (await manager.PostAsJsonAsync("/api/v1/billing-runs", bill)).EnsureSuccessStatusCode();
        var blocked = await manager.PostAsJsonAsync(path, new { value = 26m, reason = "Too late", expectedSequence = 1 });
        Assert.Equal("issued_period", (await ReadProblemAsync(blocked, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [ReadingCorrections] SET [Value] = 30 WHERE [Id] = {saved.Id}"));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM [ReadingCorrections] WHERE [Id] = {saved.Id}"));
        saved.Reason = "tampered";
        await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync());
    }
}
