using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Modules.Dashboards;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task DashboardModulesRequireTheirExactRoleAndBuildingAndRecheckRevocation()
    {
        var residentPath = $"/api/v1/dashboard/resident?buildingId={factory.BuildingId}";
        var managerPath = $"/api/v1/dashboard/manager?buildingId={factory.BuildingId}";
        using var anonymous = factory.Client();
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(residentPath)).StatusCode);
        foreach (var (client, path) in new[]
        {
            (admin, residentPath), (admin, managerPath), (technician, residentPath), (technician, managerPath),
            (resident, managerPath), (manager, residentPath), (outsider, managerPath),
            (resident, "/api/v1/dashboard/administrator"), (manager, "/api/v1/dashboard/administrator"),
            (technician, "/api/v1/dashboard/administrator"),
            (resident, $"/api/v1/dashboard/resident?buildingId={factory.OtherBuildingId}")
        })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("forbidden", problem.GetProperty("title").GetString());
            Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        }
        foreach (var path in new[] { "/api/v1/dashboard/resident", "/api/v1/dashboard/manager?buildingId=bad" })
        {
            var response = await manager.GetAsync(path);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
            Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        }
        Assert.Equal(HttpStatusCode.OK, (await resident.GetAsync(residentPath)).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        db.Roles.Remove(await db.Roles.SingleAsync(r => r.UserAccountId == factory.ResidentId && r.Role == Role.Resident));
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(residentPath)).StatusCode);
    }

    [Fact]
    public async Task MixedRoleResidentSummaryStaysPersonalAndUsesLatestIssuedStatementAndActualPayments()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        db.Roles.Add(new RoleAssignment { UserAccountId = factory.ResidentId, Role = Role.BuildingManager, BuildingId = factory.BuildingId });
        db.Roles.Add(new RoleAssignment { UserAccountId = factory.ResidentId, Role = Role.Administrator });
        var otherLease = await db.Leases.FirstAsync(l => l.UnitId != factory.UnitId &&
            db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == factory.BuildingId));
        var oldRun = new BillingRun { BuildingId = factory.BuildingId, From = today.AddMonths(-2),
            Until = today.AddMonths(-1), DueDate = today, IssuedAt = DateTimeOffset.UtcNow.AddDays(-20) };
        var latestRun = new BillingRun { BuildingId = factory.BuildingId, From = today.AddMonths(-1),
            Until = today, DueDate = today.AddDays(10), IssuedAt = DateTimeOffset.UtcNow };
        var oldStatement = new Statement { BillingRunId = oldRun.Id, UnitId = factory.UnitId,
            HouseholdId = factory.HouseholdId, Total = 100 };
        var latestStatement = new Statement { BillingRunId = latestRun.Id, UnitId = factory.UnitId,
            HouseholdId = factory.HouseholdId, Total = 200 };
        var ownMeter = new Meter { BuildingId = factory.BuildingId, UnitId = factory.UnitId, SerialNumber = "OWN", Utility = "water" };
        db.BillingRuns.AddRange(oldRun, latestRun);
        db.Statements.AddRange(oldStatement, latestStatement, new Statement { BillingRunId = latestRun.Id,
            UnitId = otherLease.UnitId, HouseholdId = otherLease.HouseholdId, Total = 9999 });
        db.Meters.AddRange(ownMeter, new Meter { BuildingId = factory.BuildingId,
            UnitId = otherLease.UnitId, SerialNumber = "OTHER", Utility = "water" });
        db.Readings.Add(new MeterReading { MeterId = ownMeter.Id, Date = today, Value = 125 });
        db.Payments.Add(new SimulatedPayment { StatementId = latestStatement.Id, ActorId = factory.ResidentId,
            IdempotencyKey = Guid.NewGuid(), Amount = 50, At = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        using var client = factory.Client(ApiFactory.ResidentOid);
        var data = await client.GetFromJsonAsync<ResidentDashboard>($"/api/v1/dashboard/resident?buildingId={factory.BuildingId}");
        Assert.NotNull(data);
        Assert.Equal(factory.UnitId, Assert.Single(data.Units).Id);
        Assert.NotNull(data.LatestStatement);
        Assert.Equal(latestStatement.Id, data.LatestStatement.Id);
        Assert.Equal(200, data.LatestStatement.Total);
        Assert.Equal(50, data.LatestStatement.Paid);
        Assert.Equal(150, data.LatestStatement.Balance);
        Assert.Equal(250, data.OutstandingBalance);
        Assert.Equal(ownMeter.Id, Assert.Single(data.Metering.Meters).Id);
        Assert.Equal(125, data.Metering.Meters[0].Value);
        Assert.Equal(0, data.Metering.MissingReadings);
    }

    [Fact]
    public async Task ManagerSummaryUsesCurrentLeaseWindowsMeterBoundariesAndScopedWorkload()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var leases = await db.Leases.Where(l => db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == factory.BuildingId))
            .OrderBy(l => l.Id).ToListAsync();
        for (var i = 0; i < leases.Count; i++) leases[i].Until = today.AddDays((i + 1) * 30);
        var retired = new Meter { BuildingId = factory.BuildingId, SerialNumber = "RETIRED", Utility = "water", RetiredOn = today };
        var missing = new Meter { BuildingId = factory.BuildingId, SerialNumber = "MISSING", Utility = "water" };
        var read = new Meter { BuildingId = factory.BuildingId, SerialNumber = "READ", Utility = "water" };
        db.Meters.AddRange(retired, missing, read, new Meter { BuildingId = factory.OtherBuildingId, SerialNumber = "OUTSIDE", Utility = "water" });
        db.Readings.AddRange(new MeterReading { MeterId = read.Id, Date = today, Value = 20 },
            new MeterReading { MeterId = missing.Id, Date = new DateOnly(today.Year, today.Month, 1).AddDays(-1), Value = 10 });
        db.WorkOrders.AddRange(
            new WorkOrder { BuildingId = factory.BuildingId, UnitId = factory.UnitId, ReportedBy = factory.ResidentId,
                Status = WorkStatus.OnHold, Priority = Priority.Urgent, CreatedAt = DateTimeOffset.UtcNow.AddDays(-40),
                DueAt = DateTimeOffset.UtcNow.AddDays(-30) },
            new WorkOrder { BuildingId = factory.OtherBuildingId,
                UnitId = await db.Units.Where(u => u.BuildingId == factory.OtherBuildingId).Select(u => u.Id).FirstAsync(),
                ReportedBy = factory.ResidentId, CreatedAt = DateTimeOffset.UtcNow.AddDays(-40), DueAt = DateTimeOffset.UtcNow.AddDays(-30) },
            new WorkOrder { BuildingId = factory.BuildingId, UnitId = factory.UnitId, ReportedBy = factory.ResidentId,
                Status = WorkStatus.Resolved, CreatedAt = DateTimeOffset.UtcNow.AddDays(-15), DueAt = DateTimeOffset.UtcNow.AddDays(-14) });
        db.Tariffs.AddRange(new Tariff { BuildingId = factory.BuildingId, Utility = "water", EffectiveFrom = today.AddDays(-10), Rate = 1 },
            new Tariff { BuildingId = factory.BuildingId, Utility = "water", EffectiveFrom = today, Rate = 2 },
            new Tariff { BuildingId = factory.BuildingId, Utility = "water", EffectiveFrom = today.AddDays(1), Rate = 3 });
        await db.SaveChangesAsync();
        using var client = factory.Client(ApiFactory.ManagerOid);
        var data = await client.GetFromJsonAsync<ManagerDashboard>($"/api/v1/dashboard/manager?buildingId={factory.BuildingId}");
        Assert.NotNull(data);
        Assert.Equal(3, data.Property.LeasedUnits);
        Assert.Equal(1, data.Leases.Within30Days);
        Assert.Equal(2, data.Leases.Within60Days);
        Assert.Equal(3, data.Leases.Within90Days);
        Assert.Equal(3, data.Workload.Open);
        Assert.Equal(2, data.Workload.Unassigned);
        Assert.Equal(1, data.Workload.SlaBreaches);
        Assert.Equal(1, data.Workload.UpToSevenDays);
        Assert.Equal(1, data.Workload.EightToThirtyDays);
        Assert.Equal(1, data.Workload.OverThirtyDays);
        Assert.Equal(2, data.Metering.ActiveMeters);
        Assert.Equal(1, data.Metering.MissingReadings);
        Assert.DoesNotContain(data.Metering.Meters, m => m.Id == retired.Id);
        Assert.Equal(2, Assert.Single(data.Tariffs).Rate);
    }

    [Fact]
    public async Task PlatformSummaryCountsDistinctEnabledUsersAndSeparatesGlobalAndBuildingScope()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        db.Roles.Add(new RoleAssignment { UserAccountId = factory.TechnicianId, Role = Role.Technician, BuildingId = factory.OtherBuildingId });
        var disabled = await db.Accounts.SingleAsync(a => a.Id == factory.ResidentId);
        disabled.Enabled = false;
        await db.SaveChangesAsync();
        using var client = factory.Client(ApiFactory.AdminOid);
        var data = await client.GetFromJsonAsync<PlatformDashboard>($"/api/v1/dashboard/administrator?buildingId={factory.BuildingId}");
        Assert.NotNull(data);
        Assert.Equal(5, data.Accounts);
        Assert.Equal(4, data.EnabledAccounts);
        Assert.Equal(1, data.DisabledAccounts);
        Assert.Equal(1, data.UsersByRole.Single(r => r.Label == "Technician").Count);
        Assert.Equal(0, data.UsersByRole.Single(r => r.Label == "Resident").Count);
        Assert.Equal(2, data.UsersByRole.Single(r => r.Label == "BuildingManager").Count);
        Assert.Equal(factory.BuildingId, Assert.Single(data.Buildings).Id);
        Assert.Equal(1, data.BuildingCount);
        Assert.Equal("Disabled", data.Jobs.Status);
        Assert.Equal(4, data.Configuration.Sla.Count);
        var all = await client.GetFromJsonAsync<PlatformDashboard>("/api/v1/dashboard/administrator");
        Assert.NotNull(all);
        Assert.Equal(2, all.BuildingCount);
    }
}

public sealed class JobHealthTests
{
    [Fact]
    public void WorkerHealthTracksRealSuccessFailureStalenessAndDisabledConfiguration()
    {
        var clock = new DashboardClock();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var health = new JobHealth(clock, configuration);
        Assert.Equal("Starting", health.Snapshot().Status);
        health.Start();
        Assert.Equal("Running", health.Snapshot().Status);
        health.Fail();
        Assert.Equal("Failed", health.Snapshot().Status);
        Assert.Equal(1, health.Snapshot().ConsecutiveFailures);
        Assert.Equal(clock.Now, health.Snapshot().LastFailedAt);
        health.Start();
        health.Complete();
        Assert.Equal("Healthy", health.Snapshot().Status);
        Assert.Equal(0, health.Snapshot().ConsecutiveFailures);
        Assert.Equal(clock.Now, health.Snapshot().LastCompletedAt);
        clock.Now = clock.Now.AddSeconds(91);
        Assert.Equal("Stale", health.Snapshot().Status);
        configuration["Jobs:Enabled"] = "false";
        Assert.Equal("Disabled", health.Snapshot().Status);
    }

    private sealed class DashboardClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
