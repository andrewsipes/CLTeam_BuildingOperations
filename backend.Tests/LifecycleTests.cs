using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task ExistingResidentCanJoinANewBuildingWithoutCreatingADuplicateIdentity()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.OutsiderOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var personId = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        (await admin.PostAsJsonAsync($"/api/v1/accounts/{factory.ResidentId}/roles",
            new { role = "Resident", buildingId = factory.OtherBuildingId })).EnsureSuccessStatusCode();
        var people = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.OtherBuildingId}/people");
        Assert.Contains(people.GetProperty("items").EnumerateArray(), p => p.GetProperty("id").GetGuid() == personId);
        var household = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/households",
            new { buildingId = factory.OtherBuildingId, name = "Returning resident household" }));
        var householdId = household.GetProperty("id").GetGuid();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        (await manager.PostAsJsonAsync($"/api/v1/households/{householdId}/members",
            new { personId, from = today })).EnsureSuccessStatusCode();
        var floorId = await db.Floors.Where(f => f.BuildingId == factory.OtherBuildingId).Select(f => f.Id).FirstAsync();
        var unit = await LifecycleBody(await admin.PostAsJsonAsync($"/api/v1/buildings/{factory.OtherBuildingId}/units",
            new { floorId, number = "Returning", area = 70, x = 1000, y = 0, width = 90, height = 80, isCommonSpace = false }));
        var unitId = unit.GetProperty("id").GetGuid();
        (await manager.PostAsJsonAsync($"/api/v1/units/{unitId}/leases",
            new { householdId, from = today, until = today.AddMonths(1), monthlyRent = 900 })).EnsureSuccessStatusCode();
        var choices = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.OtherBuildingId}/maintenance-units");
        Assert.Equal(unitId, Assert.Single(choices.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(1, await db.Accounts.CountAsync(a => a.PersonId == personId));
        using var tech = factory.Client(ApiFactory.TechnicianOid);
        Assert.Empty((await tech.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/maintenance-units"))
            .GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task OnlyUnusedPropertyRecordsCanBeRemovedAndDeletesCheckVersions()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var building = await LifecycleBody(await admin.PostAsJsonAsync("/api/v1/buildings", new { name = "Temporary property", address = "Synthetic" }));
        var buildingId = building.GetProperty("id").GetGuid();
        var floor = await LifecycleBody(await admin.PostAsJsonAsync($"/api/v1/buildings/{buildingId}/floors", new { number = 1, name = "Empty floor" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var path = $"/api/v1/buildings/{buildingId}";
        Assert.Equal(HttpStatusCode.Forbidden, (await LifecycleDelete(manager, path, building)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(admin, path, building)).StatusCode);
        var unit = await LifecycleBody(await admin.PostAsJsonAsync(path + "/units",
            new { floorId, number = "Unused", area = 70, x = 0, y = 0, width = 90, height = 80 }));
        var unitPath = $"{path}/units/{unit.GetProperty("id").GetGuid()}";
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(admin, $"{path}/floors/{floorId}", floor)).StatusCode);
        var saved = await LifecycleBody(await admin.PutAsJsonAsync(unitPath,
            new { floorId, number = "Renamed", area = 70, x = 0, y = 0, width = 90, height = 80 }));
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(admin, unitPath, unit)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(admin, unitPath, saved)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(admin, $"{path}/floors/{floorId}", floor)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(admin, path, building)).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var removedUnitId = unit.GetProperty("id").GetGuid();
        Assert.NotNull((await db.Units.SingleAsync(u => u.Id == removedUnitId)).DeletedAt);
        var inUse = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/map");
        var occupiedUnit = inUse.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetGuid() == factory.UnitId);
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(manager,
            $"/api/v1/buildings/{factory.BuildingId}/units/{factory.UnitId}", occupiedUnit)).StatusCode);
    }

    [Fact]
    public async Task ManagerCanAmendEndAndCancelLeasesButOtherRolesAndStaleWritesAreRejected()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var lease = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/units/{factory.UnitId}/leases"))
            .GetProperty("items").EnumerateArray());
        var path = $"/api/v1/leases/{lease.GetProperty("id").GetGuid()}";
        var from = DateOnly.Parse(lease.GetProperty("from").GetString()!);
        var until = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(1);
        var body = new { from, until, monthlyRent = 1200, cancelled = false, version = lease.GetProperty("version").GetString() };
        foreach (var oid in new[] { ApiFactory.AdminOid, ApiFactory.ResidentOid, ApiFactory.TechnicianOid, ApiFactory.OutsiderOid })
        {
            using var denied = factory.Client(oid);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PutAsJsonAsync(path, body)).StatusCode);
        }
        var saved = await LifecycleBody(await manager.PutAsJsonAsync(path, body));
        Assert.Equal(until.ToString("yyyy-MM-dd"), saved.GetProperty("until").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, body)).StatusCode);
        var cancelled = await LifecycleBody(await manager.PutAsJsonAsync(path,
            new { from, until, monthlyRent = 1200, cancelled = true, version = saved.GetProperty("version").GetString() }));
        Assert.True(cancelled.GetProperty("cancelled").GetBoolean());
        using var resident = factory.Client(ApiFactory.ResidentOid);
        Assert.Empty((await resident.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/maintenance-units"))
            .GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/leases",
            new { householdId = factory.HouseholdId, from, until, monthlyRent = 1300 })).StatusCode);
    }

    [Fact]
    public async Task OwnershipHouseholdMembershipAndOccupancyDatesHaveScopedVersionedEditors()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var owner = await LifecycleBody(await manager.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/owners", new { personId = person, from = today.AddMonths(-1) }));
        var ownerPath = $"/api/v1/units/{factory.UnitId}/owners/{owner.GetProperty("id").GetGuid()}";
        var dates = new { from = today.AddMonths(-1), until = today, version = owner.GetProperty("version").GetString() };
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(ownerPath, dates)).StatusCode);
        (await manager.PutAsJsonAsync(ownerPath, dates)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(ownerPath, dates)).StatusCode);
        var membersPath = $"/api/v1/households/{factory.HouseholdId}/members";
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(membersPath)).StatusCode);
        var member = Assert.Single((await manager.GetFromJsonAsync<JsonElement>(membersPath)).GetProperty("items").EnumerateArray());
        (await manager.PutAsJsonAsync($"{membersPath}/{member.GetProperty("id").GetGuid()}",
            new { from = member.GetProperty("from").GetString(), until = today.AddMonths(1), version = member.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
        var household = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/households"))
            .GetProperty("items").EnumerateArray(), h => h.GetProperty("id").GetGuid() == factory.HouseholdId);
        (await manager.PutAsJsonAsync($"/api/v1/households/{factory.HouseholdId}",
            new { name = "Updated household", version = household.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
        var leaseId = await db.Leases.Where(l => l.UnitId == factory.UnitId).Select(l => l.Id).SingleAsync();
        var occupancy = await LifecycleBody(await manager.PostAsJsonAsync($"/api/v1/leases/{leaseId}/occupancy", new { from = today.AddDays(-10) }));
        (await manager.PutAsJsonAsync($"/api/v1/leases/{leaseId}/occupancy/{occupancy.GetProperty("id").GetGuid()}",
            new { from = today.AddDays(-10), until = today, version = occupancy.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task IssuedFinancialPeriodsPreventLeaseAndMembershipHistoryRewrites()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var from = today.AddMonths(-1);
        (await manager.PostAsJsonAsync("/api/v1/billing-runs", new
        {
            buildingId = factory.BuildingId,
            from,
            until = today,
            dueDate = today,
            sharedCost = 0,
            allocation = "Equal"
        })).EnsureSuccessStatusCode();
        var lease = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/units/{factory.UnitId}/leases")).GetProperty("items").EnumerateArray());
        var leasePath = $"/api/v1/leases/{lease.GetProperty("id").GetGuid()}";
        var version = lease.GetProperty("version").GetString();
        foreach (var body in new object[] {
            new { from = lease.GetProperty("from").GetString(), until = today.AddDays(-1), monthlyRent = 1100, cancelled = false, version },
            new { from = lease.GetProperty("from").GetString(), until = today, monthlyRent = 1100, cancelled = true, version },
            new { from = lease.GetProperty("from").GetString(), until = today, monthlyRent = 9999, cancelled = false, version }
        })
            Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(leasePath, body)).StatusCode);
        (await manager.PutAsJsonAsync(leasePath, new
        {
            from = lease.GetProperty("from").GetString(),
            until = today,
            monthlyRent = lease.GetProperty("monthlyRent").GetDecimal(),
            cancelled = false,
            version
        })).EnsureSuccessStatusCode();
        var membersPath = $"/api/v1/households/{factory.HouseholdId}/members";
        var member = Assert.Single((await manager.GetFromJsonAsync<JsonElement>(membersPath)).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync($"{membersPath}/{member.GetProperty("id").GetGuid()}",
            new { from = today, until = (string?)null, version = member.GetProperty("version").GetString() })).StatusCode);
    }

    [Fact]
    public async Task ScheduledLeaseEndingUsesExclusiveUtcBoundaryAndIsFinal()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var date = DateOnly.FromDateTime(DateTime.UtcNow);
        var boundary = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        lease.Until = date;
        var cancelled = new Lease
        {
            UnitId = (await IntegrityUnitAsync()).Id,
            HouseholdId = lease.HouseholdId,
            From = date.AddDays(-10),
            Until = date,
            Cancelled = true
        };
        var terminated = new Lease
        {
            UnitId = (await IntegrityUnitAsync()).Id,
            HouseholdId = lease.HouseholdId,
            From = date.AddDays(-10),
            Until = date,
            OriginalUntil = date.AddDays(10),
            TerminationReason = "Synthetic early move-out"
        };
        var future = new Lease
        {
            UnitId = (await IntegrityUnitAsync()).Id,
            HouseholdId = lease.HouseholdId,
            From = date.AddDays(-10),
            Until = date.AddDays(1)
        };
        var occupancy = new Shared.Occupancy { LeaseId = lease.Id, From = lease.From };
        var draft = new LeaseDraft { UnitId = lease.UnitId, HouseholdId = lease.HouseholdId, From = lease.From, Until = date };
        db.AddRange(cancelled, terminated, future, occupancy, draft);
        await db.SaveChangesAsync();

        async Task RunAt(DateTimeOffset now)
        {
            await using var workerScope = factory.Services.CreateAsyncScope();
            var services = workerScope.ServiceProvider;
            await new ScheduledOperations(services.GetRequiredService<OperationsDbContext>(), new WorkOrderClock(now),
                services.GetRequiredService<ReadCache>(), services.GetRequiredService<AuditFailureWriter>()).RunAsync(default);
        }

        await RunAt(boundary.AddTicks(-1));
        Assert.False(await db.Leases.AnyAsync(l => l.Id == lease.Id && l.EndedAt != null));
        await Task.WhenAll(RunAt(boundary), RunAt(boundary));
        await RunAt(boundary.AddMinutes(1));
        var ended = await db.Leases.AsNoTracking().SingleAsync(l => l.Id == lease.Id);
        Assert.Equal(boundary, ended.EndedAt);
        Assert.Equal((lease.From, date, lease.MonthlyRent, false), (ended.From, ended.Until, ended.MonthlyRent, ended.Cancelled));
        var excluded = new[] { cancelled.Id, terminated.Id, future.Id };
        Assert.False(await db.Leases.AnyAsync(l => excluded.Contains(l.Id) && l.EndedAt != null));
        Assert.True(await db.LeaseDrafts.AnyAsync(d => d.Id == draft.Id && d.CancelledAt == null));
        Assert.Null(await db.Occupancies.Where(o => o.Id == occupancy.Id).Select(o => o.Until).SingleAsync());

        var audit = await db.Audit.SingleAsync(a => a.ResourceId == lease.Id && a.Action == "lease.ended");
        Assert.Equal(("System", "Lease", "Success", factory.BuildingId), (audit.ActorType, audit.EntityType, audit.Outcome, audit.BuildingId!.Value));
        Assert.False(string.IsNullOrEmpty(audit.CorrelationId));
        using var snapshot = JsonDocument.Parse(audit.ChangesJson);
        var change = Assert.Single(snapshot.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, change.GetProperty("before").GetProperty("EndedAt").ValueKind);
        Assert.Equal(boundary, change.GetProperty("after").GetProperty("EndedAt").GetDateTimeOffset());

        using var manager = factory.Client(ApiFactory.ManagerOid);
        var buildingPath = $"/api/v1/buildings/{factory.BuildingId}/leases";
        var history = await manager.GetFromJsonAsync<Page<BuildingLeaseTermsResponse>>(buildingPath);
        Assert.Equal(boundary, Assert.Single(history!.Items, l => l.Id == lease.Id).EndedAt);
        using var amendment = await manager.PutAsJsonAsync($"/api/v1/leases/{lease.Id}",
            new { ended.From, until = date.AddDays(3), ended.MonthlyRent, ended.Cancelled, ended.Version });
        Assert.Equal("lease_ended", (await ReadProblemAsync(amendment, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        using var renewal = await manager.PostAsJsonAsync(
            $"/api/v1/buildings/{factory.BuildingId}/leases/{lease.Id}/renewal-drafts", new LeaseRenewalRequest(date, date.AddMonths(1), 825));
        Assert.Equal(HttpStatusCode.Created, renewal.StatusCode);
    }

    [Fact]
    public async Task EarlyTerminationPreservesLeaseHistoryAndReleasesOnlyDatesOnOrAfterTheBoundary()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.AsNoTracking().SingleAsync(l => l.UnitId == factory.UnitId);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var effectiveOn = today.AddDays(5);
        const string reason = "Synthetic agreement";
        var route = $"/api/v1/leases/{lease.Id}";
        var unitHistory = $"/api/v1/units/{factory.UnitId}/leases";
        var request = new { effectiveOn, reason = $" {reason} ", lease.Version };
        using var denied = await outsider.PostAsJsonAsync($"{route}/terminate", request);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var residentDenied = await resident.PostAsJsonAsync($"{route}/terminate", request);
        Assert.Equal(HttpStatusCode.Forbidden, residentDenied.StatusCode);
        using var blank = await manager.PostAsJsonAsync($"{route}/terminate", new { effectiveOn, reason = " ", lease.Version });
        await ReadProblemAsync(blank, HttpStatusCode.BadRequest);
        using var tooLong = await manager.PostAsJsonAsync($"{route}/terminate",
            new { effectiveOn, reason = new string('x', 401), lease.Version });
        await ReadProblemAsync(tooLong, HttpStatusCode.BadRequest);
        foreach (var invalidDate in new[] { today.AddDays(-1), lease.Until })
        {
            using var invalid = await manager.PostAsJsonAsync($"{route}/terminate", new { effectiveOn = invalidDate, reason, lease.Version });
            Assert.Equal("invalid_termination_date",
                (await ReadProblemAsync(invalid, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());
        }
        using var stale = await manager.PostAsJsonAsync($"{route}/terminate", new { effectiveOn, reason, version = new byte[8] });
        Assert.Equal("concurrent_change", (await ReadProblemAsync(stale, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        var occupancyFrom = today.AddDays(-5);
        using var occupancy = await manager.PostAsJsonAsync($"{route}/occupancy", new { from = occupancyFrom });
        Assert.Equal(HttpStatusCode.Created, occupancy.StatusCode);
        var initial = await db.Occupancies.AsNoTracking().SingleAsync(o => o.LeaseId == lease.Id);
        Assert.Null(initial.Until);
        var periodPath = $"{route}/occupancy/{initial.Id}";
        using var openEdit = await manager.PutAsJsonAsync(periodPath,
            new { from = occupancyFrom.AddDays(1), until = (DateOnly?)null, initial.Version });
        Assert.Equal(HttpStatusCode.OK, openEdit.StatusCode);
        Assert.Null(await db.Occupancies.Where(o => o.Id == initial.Id).Select(o => o.Until).SingleAsync());

        using var terminated = await manager.PostAsJsonAsync($"{route}/terminate", request);
        Assert.Equal(HttpStatusCode.OK, terminated.StatusCode);
        var saved = await terminated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(effectiveOn.ToString("yyyy-MM-dd"), saved.GetProperty("effectiveOn").GetString());
        Assert.Equal(lease.Until.ToString("yyyy-MM-dd"), saved.GetProperty("originalUntil").GetString());
        Assert.Equal(reason, saved.GetProperty("reason").GetString());
        var stored = await db.Leases.AsNoTracking().SingleAsync(l => l.Id == lease.Id);
        Assert.False(stored.Cancelled);
        Assert.Equal((lease.From, effectiveOn, lease.Until, lease.MonthlyRent),
            (stored.From, stored.Until, stored.OriginalUntil!.Value, stored.MonthlyRent));
        var shortened = await db.Occupancies.AsNoTracking().SingleAsync(o => o.LeaseId == lease.Id);
        Assert.Equal(effectiveOn, shortened.Until);
        using var openCreate = await manager.PostAsJsonAsync($"{route}/occupancy", new { from = occupancyFrom });
        using var openUpdate = await manager.PutAsJsonAsync(periodPath,
            new { shortened.From, until = (DateOnly?)null, shortened.Version });
        foreach (var rejected in new[] { openCreate, openUpdate })
            Assert.Equal("invalid_occupancy", (await ReadProblemAsync(rejected, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        var unchanged = await db.Occupancies.AsNoTracking().SingleAsync(o => o.LeaseId == lease.Id);
        Assert.Equal(effectiveOn, unchanged.Until);
        Assert.Equal(shortened.Version, unchanged.Version);

        foreach (var reader in new[] { manager, admin, resident })
        {
            var history = await reader.GetFromJsonAsync<JsonElement>(unitHistory);
            var item = Assert.Single(history.GetProperty("items").EnumerateArray());
            Assert.Equal(lease.Until.ToString("yyyy-MM-dd"), item.GetProperty("originalUntil").GetString());
            Assert.Equal(reader == manager ? reason : null, item.GetProperty("terminationReason").GetString());
        }
        using var repeat = await manager.PostAsJsonAsync($"{route}/terminate", new { effectiveOn, reason, stored.Version });
        Assert.Equal("lease_not_active", (await ReadProblemAsync(repeat, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        using var legacyAmendment = await manager.PutAsJsonAsync(route, new { lease.From, lease.Until, lease.MonthlyRent, lease.Cancelled, stored.Version });
        Assert.Equal("lease_terminated", (await ReadProblemAsync(legacyAmendment, HttpStatusCode.Conflict)).GetProperty("title").GetString());

        using var overlap = await manager.PostAsJsonAsync(unitHistory,
            new { lease.HouseholdId, from = effectiveOn.AddDays(-1), until = effectiveOn.AddMonths(1), lease.MonthlyRent });
        Assert.Equal("lease_overlap", (await ReadProblemAsync(overlap, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        using var adjacent = await manager.PostAsJsonAsync(unitHistory,
            new { lease.HouseholdId, from = effectiveOn, until = effectiveOn.AddMonths(1), lease.MonthlyRent });
        Assert.Equal(HttpStatusCode.Created, adjacent.StatusCode);
        var audit = await db.Audit.SingleAsync(a => a.ResourceId == lease.Id && a.Action == "lease.terminated" && a.Outcome == "Success");
        Assert.Contains("[redacted]", audit.ChangesJson);
        Assert.DoesNotContain(reason, audit.ChangesJson);
    }

    [Fact]
    public async Task EarlyTerminationAtIssuedBoundaryPreservesStatementsAndRejectsInvalidOccupancy()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.AsNoTracking().SingleAsync(l => l.UnitId == factory.UnitId);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using var billing = await manager.PostAsJsonAsync("/api/v1/billing-runs", new
        {
            buildingId = factory.BuildingId,
            from = today.AddMonths(-1),
            until = today,
            dueDate = today,
            sharedCost = 0,
            allocation = "Equal"
        });
        billing.EnsureSuccessStatusCode();
        var statement = await db.Statements.AsNoTracking().SingleAsync(s => s.UnitId == lease.UnitId);
        var route = $"/api/v1/leases/{lease.Id}";
        using var occupancy = await manager.PostAsJsonAsync($"{route}/occupancy", new { from = today });
        Assert.Equal(HttpStatusCode.Created, occupancy.StatusCode);
        var occupancyId = (await occupancy.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var request = new { effectiveOn = today, reason = "Synthetic move-out", lease.Version };
        using var denied = await manager.PostAsJsonAsync($"{route}/terminate", request);
        Assert.Equal("occupancy_outside_lease",
            (await ReadProblemAsync(denied, HttpStatusCode.Conflict)).GetProperty("title").GetString());

        var occupancyVersion = await db.Occupancies.Where(o => o.Id == occupancyId).Select(o => o.Version).SingleAsync();
        using var correction = await manager.PutAsJsonAsync($"{route}/occupancy/{occupancyId}",
            new { from = today.AddDays(-5), until = today, version = occupancyVersion });
        correction.EnsureSuccessStatusCode();
        using var terminated = await manager.PostAsJsonAsync($"{route}/terminate", request);
        Assert.Equal(HttpStatusCode.OK, terminated.StatusCode);
        var preserved = await db.Statements.AsNoTracking().SingleAsync(s => s.Id == statement.Id);
        Assert.Equal(statement.Total, preserved.Total);
        Assert.Equal(statement.Version, preserved.Version);
    }

    [Fact]
    public async Task MeterDetailsValidateInstallationAndPreserveReadingHistoryAndConcurrency()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var installed = today.AddDays(-10);
        var input = new
        {
            buildingId = factory.BuildingId,
            unitId = factory.UnitId,
            serialNumber = "Meter details",
            utility = "cold-water",
            unitOfMeasure = "m3",
            installedOn = installed
        };
        using var future = await manager.PostAsJsonAsync("/api/v1/meters", input with { installedOn = today.AddDays(1) });
        Assert.Equal("future_installation", (await ReadProblemAsync(future, HttpStatusCode.UnprocessableEntity))
            .GetProperty("title").GetString());
        var meter = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/meters", input));
        var id = meter.GetProperty("id").GetGuid();
        var path = $"/api/v1/meters/{id}";
        Assert.Equal("m3", meter.GetProperty("unitOfMeasure").GetString());
        Assert.Equal(installed.ToString("yyyy-MM-dd"), meter.GetProperty("installedOn").GetString());
        using var tooEarly = await manager.PostAsJsonAsync(path + "/readings", ReadingInput(installed.AddDays(-1), 0));
        Assert.Equal("reading_before_installation", (await ReadProblemAsync(tooEarly, HttpStatusCode.UnprocessableEntity))
            .GetProperty("title").GetString());
        (await manager.PostAsJsonAsync(path + "/readings", ReadingInput(installed, 0))).EnsureSuccessStatusCode();
        var update = new
        {
            unitId = factory.UnitId,
            serialNumber = "Details retained",
            utility = "cold-water",
            unitOfMeasure = "m3",
            installedOn = installed,
            retiredOn = (DateOnly?)null,
            version = meter.GetProperty("version").GetString()
        };
        foreach (var rejected in new[]
        {
            update with { unitOfMeasure = "kWh" },
            update with { installedOn = installed.AddDays(1) }
        })
        {
            using var response = await manager.PutAsJsonAsync(path, rejected);
            Assert.Equal("meter_history", (await ReadProblemAsync(response, HttpStatusCode.Conflict))
                .GetProperty("title").GetString());
        }
        using var reversed = await manager.PutAsJsonAsync(path, update with { retiredOn = installed.AddDays(-1) });
        Assert.Equal("invalid_meter_dates", (await ReadProblemAsync(reversed, HttpStatusCode.UnprocessableEntity))
            .GetProperty("title").GetString());
        (await manager.PutAsJsonAsync(path, update)).EnsureSuccessStatusCode();
        using var stale = await manager.PutAsJsonAsync(path, update);
        Assert.Equal("concurrent_change", (await ReadProblemAsync(stale, HttpStatusCode.Conflict))
            .GetProperty("title").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var stored = await db.Meters.SingleAsync(m => m.Id == id);
        Assert.Equal("Details retained", stored.SerialNumber);
        Assert.Equal("m3", stored.UnitOfMeasure);
        Assert.Equal(installed, stored.InstalledOn);
        Assert.Null(stored.RetiredOn);
        Assert.Single(await db.Readings.Where(r => r.MeterId == id).ToListAsync());
    }

    [Theory]
    [InlineData("cold-water")]
    [InlineData("hot-water")]
    [InlineData("electricity")]
    [InlineData("gas")]
    [InlineData("heating")]
    public async Task MeterDetailsRequireExplicitValuesAndSupportConfiguredUtilities(string utility)
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using var missing = await manager.PostAsJsonAsync("/api/v1/meters",
            new { buildingId = factory.BuildingId, serialNumber = "Missing details", utility });
        var validation = await ReadProblemAsync(missing, HttpStatusCode.BadRequest);
        Assert.True(validation.TryGetProperty("errors", out _));
        var input = new
        {
            buildingId = factory.BuildingId,
            serialNumber = utility,
            utility,
            unitOfMeasure = "kWh",
            installedOn = today
        };
        using var blank = await manager.PostAsJsonAsync("/api/v1/meters", input with { unitOfMeasure = " " });
        await ReadProblemAsync(blank, HttpStatusCode.BadRequest);
        using var longMeasure = await manager.PostAsJsonAsync("/api/v1/meters", input with { unitOfMeasure = new string('x', 21) });
        await ReadProblemAsync(longMeasure, HttpStatusCode.BadRequest);
        var saved = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/meters", input));
        Assert.Equal(utility, saved.GetProperty("utility").GetString());
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("unitId").ValueKind);
    }

    [Fact]
    public async Task MeterDetailsCanCompleteLegacyHistoryWithoutInventingDatesOrReactivatingArchivedUnits()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var legacy = new Meter
        {
            BuildingId = factory.BuildingId,
            UnitId = factory.UnitId,
            SerialNumber = "Legacy meter",
            Utility = "water"
        };
        db.Meters.Add(legacy);
        await db.SaveChangesAsync();
        db.Readings.Add(new MeterReading { MeterId = legacy.Id, Date = today.AddDays(-2), Value = 0 });
        await db.SaveChangesAsync();
        var update = new
        {
            unitId = factory.UnitId,
            serialNumber = legacy.SerialNumber,
            utility = legacy.Utility,
            version = legacy.Version,
            unitOfMeasure = "m3",
            installedOn = today.AddDays(-3)
        };
        var saved = await LifecycleBody(await manager.PutAsJsonAsync($"/api/v1/meters/{legacy.Id}", update));
        Assert.Equal("m3", saved.GetProperty("unitOfMeasure").GetString());
        var unit = await db.Units.SingleAsync(u => u.Id == factory.UnitId);
        unit.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        using var archived = await manager.PostAsJsonAsync("/api/v1/meters", new
        {
            buildingId = factory.BuildingId,
            unitId = factory.UnitId,
            serialNumber = "Archived unit",
            utility = "water",
            unitOfMeasure = "m3",
            installedOn = today
        });
        Assert.Equal("unit_archived", (await ReadProblemAsync(archived, HttpStatusCode.Conflict))
            .GetProperty("title").GetString());
        Assert.False(await db.Meters.AnyAsync(m => m.SerialNumber == "Archived unit"));
    }

    [Fact]
    public async Task MeterRetirementRequiresFinalReadingPreservesHistoryAndStopsFutureBillingRequirements()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var retired = today.AddDays(-5);
        var start = retired.AddDays(-10);
        var meter = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/meters",
            new
            {
                buildingId = factory.BuildingId,
                unitId = factory.UnitId,
                serialNumber = "Retirement meter",
                utility = "water",
                unitOfMeasure = "m3",
                installedOn = new DateOnly(2020, 1, 1)
            }));
        var path = $"/api/v1/meters/{meter.GetProperty("id").GetGuid()}";
        var body = new { unitId = factory.UnitId, serialNumber = "Updated serial", utility = "water", retiredOn = retired, version = meter.GetProperty("version").GetString() };
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(path, body)).StatusCode);
        using var future = await manager.PutAsJsonAsync(path, body with { retiredOn = today.AddDays(1) });
        var problem = await ReadProblemAsync(future, HttpStatusCode.UnprocessableEntity);
        Assert.Equal("future_retirement", problem.GetProperty("title").GetString());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            var id = meter.GetProperty("id").GetGuid();
            var stored = await db.Meters.SingleAsync(m => m.Id == id);
            Assert.Null(stored.RetiredOn);
            Assert.Equal("Retirement meter", stored.SerialNumber);
            Assert.False(await db.Audit.AnyAsync(a => a.ResourceId == id && a.Action == "meter.updated"));
        }
        (await resident.PostAsJsonAsync(path + "/readings", ReadingInput(start, 10))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, body)).StatusCode);
        (await resident.PostAsJsonAsync(path + "/readings", ReadingInput(retired, 20))).EnsureSuccessStatusCode();
        (await manager.PutAsJsonAsync(path, body)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await resident.PostAsJsonAsync(path + "/readings", ReadingInput(retired.AddDays(1), 21))).StatusCode);
        (await manager.PostAsJsonAsync("/api/v1/tariffs", new { buildingId = factory.BuildingId, utility = "water", effectiveFrom = start, rate = 2 })).EnsureSuccessStatusCode();
        var previewPath = "/api/v1/billing-runs/preview";
        var historical = await LifecycleBody(await manager.PostAsJsonAsync(previewPath, new
        {
            buildingId = factory.BuildingId,
            from = start,
            until = retired,
            dueDate = today,
            sharedCost = 0,
            allocation = "Equal"
        }));
        var historicalUnit = Assert.Single(historical.EnumerateArray(), u => u.GetProperty("unitId").GetGuid() == factory.UnitId);
        Assert.Equal(20, Assert.Single(historicalUnit.GetProperty("lines").EnumerateArray(),
            l => l.GetProperty("description").GetString() == "water").GetProperty("amount").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(previewPath, new
        {
            buildingId = factory.BuildingId,
            from = start,
            until = today,
            dueDate = today,
            sharedCost = 0,
            allocation = "Equal"
        })).StatusCode);
        (await manager.PostAsJsonAsync(previewPath, new
        {
            buildingId = factory.BuildingId,
            from = retired,
            until = today,
            dueDate = today,
            sharedCost = 0,
            allocation = "Equal"
        })).EnsureSuccessStatusCode();
        var readings = await resident.GetFromJsonAsync<JsonElement>(path + "/readings");
        Assert.Equal(2, readings.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task AnnouncementsCanBeEditedAndWithdrawnWithoutRepublishingOrCrossBuildingWrites()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var now = DateTimeOffset.UtcNow;
        var notice = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/announcements", new
        {
            buildingId = factory.BuildingId,
            title = "Before editing",
            body = "Original body",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Resident"
        }));
        var id = notice.GetProperty("id").GetGuid();
        var path = $"/api/v1/announcements/{id}";
        var body = new
        {
            floorId = (Guid?)null,
            title = "After editing",
            body = "Updated body",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Resident",
            version = notice.GetProperty("version").GetString()
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PutAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(path, body)).StatusCode);
        var saved = await LifecycleBody(await admin.PutAsJsonAsync(path, body));
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await LifecycleDelete(outsider, path, saved)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(manager, path, saved)).StatusCode);
        var withdrawn = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/announcements?buildingId={factory.BuildingId}"))
            .GetProperty("items").EnumerateArray(), a => a.GetProperty("id").GetGuid() == id);
        using var rejectedEdit = await manager.PutAsJsonAsync(path, body with
        {
            title = "Do not save",
            version = withdrawn.GetProperty("version").GetString()
        });
        var problem = await ReadProblemAsync(rejectedEdit, HttpStatusCode.Conflict);
        Assert.Equal("invalid_announcement", problem.GetProperty("title").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ScheduledOperations>().RunAsync(default);
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var stored = await db.Announcements.SingleAsync(a => a.Id == id);
        Assert.True(stored.Expired);
        Assert.False(stored.Published);
        Assert.Equal("After editing", stored.Title);
        var correlationId = Assert.Single(rejectedEdit.Headers.GetValues("X-Correlation-ID"));
        var rejection = await db.Audit.SingleAsync(a => a.CorrelationId == correlationId);
        Assert.Equal("announcement.updated", rejection.Action);
        Assert.Equal("Failure", rejection.Outcome);
        using var auditChanges = JsonDocument.Parse(rejection.ChangesJson!);
        Assert.Equal((int)HttpStatusCode.Conflict, auditChanges.RootElement.GetProperty("status").GetInt32());
        Assert.False(auditChanges.RootElement.GetProperty("committed").GetBoolean());
        Assert.Empty((await resident.GetFromJsonAsync<JsonElement>($"/api/v1/announcements?buildingId={factory.BuildingId}")).GetProperty("items").EnumerateArray());
        Assert.False(await db.Notifications.AnyAsync(n => n.ResourceId == id));
    }

    [Fact]
    public async Task InvalidAnnouncementDatesReturnUnprocessableWithoutWriting()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var publishAt = DateTimeOffset.UtcNow.AddHours(1);
        var body = new { buildingId = factory.BuildingId, title = "Synthetic notice", body = "Synthetic content", publishAt, expiresAt = publishAt.AddHours(1) };
        using var rejectedCreate = await manager.PostAsJsonAsync("/api/v1/announcements", body with { expiresAt = publishAt });
        Assert.Equal("invalid_announcement",
            (await ReadProblemAsync(rejectedCreate, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());

        var notice = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/announcements", body));
        var id = notice.GetProperty("id").GetGuid();
        using var rejectedUpdate = await manager.PutAsJsonAsync($"/api/v1/announcements/{id}", new
        {
            title = "Do not save",
            body = body.body,
            publishAt,
            expiresAt = publishAt.AddMinutes(-1),
            version = notice.GetProperty("version").GetString()
        });
        Assert.Equal("invalid_announcement",
            (await ReadProblemAsync(rejectedUpdate, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var stored = Assert.Single(await db.Announcements.Where(a => a.BuildingId == factory.BuildingId).ToListAsync());
        Assert.Equal(id, stored.Id);
        Assert.Equal(body.title, stored.Title);
        Assert.Equal(body.expiresAt, stored.ExpiresAt);
    }

    [Fact]
    public async Task PublishedAnnouncementEditsKeepAudienceAndDoNotSendDuplicateNotifications()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var now = DateTimeOffset.UtcNow;
        var created = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/announcements", new
        {
            buildingId = factory.BuildingId,
            title = "Published notice",
            body = "Original",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Resident"
        }));
        var id = created.GetProperty("id").GetGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var jobs = scope.ServiceProvider.GetRequiredService<ScheduledOperations>();
        await jobs.RunAsync(default);
        var current = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/announcements?buildingId={factory.BuildingId}"))
            .GetProperty("items").EnumerateArray(), a => a.GetProperty("id").GetGuid() == id);
        var path = $"/api/v1/announcements/{id}";
        var version = current.GetProperty("version").GetString();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, new
        {
            title = "Wrong audience",
            body = "Body",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Technician",
            version
        })).StatusCode);
        var edited = await LifecycleBody(await manager.PutAsJsonAsync(path, new
        {
            title = "Corrected notice",
            body = "Corrected",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Resident",
            version
        }));
        await jobs.RunAsync(default);
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.ResourceId == id));
        Assert.Equal("Corrected notice", Assert.Single((await resident.GetFromJsonAsync<JsonElement>(
            $"/api/v1/announcements?buildingId={factory.BuildingId}")).GetProperty("items").EnumerateArray()).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(manager, path, edited)).StatusCode);
        Assert.Empty((await resident.GetFromJsonAsync<JsonElement>($"/api/v1/announcements?buildingId={factory.BuildingId}")).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task OnBehalfChoicesContainOnlyCurrentResidentsEligibleForTheSelectedUnit()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var path = $"/api/v1/buildings/{factory.BuildingId}/residents?current=true";
        var own = await manager.GetFromJsonAsync<JsonElement>($"{path}&unitId={factory.UnitId}");
        Assert.Equal(factory.ResidentId, Assert.Single(own.GetProperty("items").EnumerateArray()).GetProperty("accountId").GetGuid());
        var otherUnit = await db.Units.Where(u => u.BuildingId == factory.BuildingId && u.Id != factory.UnitId).Select(u => u.Id).FirstAsync();
        var other = await manager.GetFromJsonAsync<JsonElement>($"{path}&unitId={otherUnit}");
        Assert.DoesNotContain(other.GetProperty("items").EnumerateArray(),
            p => p.GetProperty("accountId").ValueKind != JsonValueKind.Null && p.GetProperty("accountId").GetGuid() == factory.ResidentId);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"{path}&unitId={Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task LocalProvisioningIsUnavailableInMicrosoftSignInMode()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.False(me.GetProperty("localAccountsEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/v1/accounts/local",
            new { personId = Guid.NewGuid(), userName = "notcreated", password = "password" })).StatusCode);
    }

    private static async Task<JsonElement> LifecycleBody(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> LifecycleDelete(HttpClient client, string path, JsonElement entity) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, path)
        { Content = JsonContent.Create(new { version = entity.GetProperty("version").GetString() }) });
}
