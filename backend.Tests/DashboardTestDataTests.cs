using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Modules.Dashboards;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class LocalAuthTests
{
    private async Task<bool> SeedDashboardTestsAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Auth:Mode"] = "Local" }).Build();
        var environment = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development" }).Environment;
        return await DashboardTestData.SeedAsync(scope.ServiceProvider.GetRequiredService<OperationsDbContext>(),
            configuration, environment, TimeProvider.System);
    }

    [Fact]
    public async Task DashboardDemoExercisesAllRoleMetricsThroughAuthenticatedApis()
    {
        await SeedRoleTestsAsync();
        Assert.True(await SeedDashboardTestsAsync());
        var building = DashboardTestData.BuildingId;
        using var manager = Client();
        await LoginForProvisioning(manager, "testbuildingmanager", password);
        var overview = await manager.GetFromJsonAsync<ManagerDashboard>($"/api/v1/dashboard/manager?buildingId={building}");
        Assert.NotNull(overview);
        Assert.Equal(4, overview.Property.ResidentialUnits);
        Assert.Equal(3, overview.Property.LeasedUnits);
        Assert.Equal(6, overview.Workload.Open);
        Assert.Equal(6, overview.Workload.ByStatus.Count);
        Assert.Equal(4, overview.Workload.ByPriority.Count);
        Assert.Equal(2, overview.Workload.SlaBreaches);
        Assert.Equal(3, overview.Workload.UpToSevenDays);
        Assert.Equal(2, overview.Workload.EightToThirtyDays);
        Assert.Equal(1, overview.Workload.OverThirtyDays);
        Assert.Equal(2200, overview.Finance.OutstandingBalance);
        Assert.Equal(3, overview.Finance.Statements);
        Assert.Equal(1, overview.Leases.Within30Days);
        Assert.Equal(2, overview.Leases.Within60Days);
        Assert.Equal(3, overview.Leases.Within90Days);
        Assert.Equal(3, overview.Metering.ActiveMeters);
        Assert.Equal(2, overview.Metering.MissingReadings);
        var comparison = await manager.GetFromJsonAsync<ManagerDashboard>(
            $"/api/v1/dashboard/manager?buildingId={DashboardTestData.ComparisonBuildingId}");
        Assert.NotNull(comparison);
        Assert.Equal(2, comparison.Property.ResidentialUnits);
        Assert.Equal(1, comparison.Property.LeasedUnits);
        Assert.Equal(1, comparison.Workload.Open);
        Assert.Equal(0, comparison.Finance.OutstandingBalance);

        using var technician = Client();
        await LoginForProvisioning(technician, "testtechnician", password);
        var queue = await technician.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders?buildingId={building}");
        var actionable = queue.GetProperty("items").EnumerateArray().Where(w =>
            w.GetProperty("status").GetString() is "Assigned" or "InProgress" or "OnHold").ToArray();
        Assert.Equal(3, actionable.Length);
        Assert.All(actionable, w => Assert.Equal(RoleTestData.AccountId(Role.Technician), w.GetProperty("technicianId").GetGuid()));
        Assert.Contains(actionable, w => w.GetProperty("dueAt").GetDateTimeOffset().UtcDateTime.Date == DateTime.UtcNow.Date);
        Assert.Equal(2, actionable.Count(w => w.GetProperty("dueAt").GetDateTimeOffset() < DateTimeOffset.UtcNow));

        using var resident = Client();
        await LoginForProvisioning(resident, "testresident", password);
        var home = await resident.GetFromJsonAsync<ResidentDashboard>($"/api/v1/dashboard/resident?buildingId={building}");
        Assert.NotNull(home);
        Assert.Equal("101", Assert.Single(home.Units).Number);
        Assert.NotNull(home.LatestStatement);
        Assert.Equal(1250, home.LatestStatement.Total);
        Assert.Equal(300, home.LatestStatement.Paid);
        Assert.Equal(950, home.LatestStatement.Balance);
        Assert.Equal(950, home.OutstandingBalance);
        var requests = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders?buildingId={building}");
        Assert.All(requests.GetProperty("items").EnumerateArray(), w =>
            Assert.Equal(RoleTestData.AccountId(Role.Resident), w.GetProperty("reportedBy").GetGuid()));
        Assert.Equal(5, requests.GetProperty("items").EnumerateArray().Count(w =>
            w.GetProperty("status").GetString() is not ("Closed" or "Cancelled")));
        var notices = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/announcements?buildingId={building}");
        Assert.Equal(2, notices.GetProperty("items").GetArrayLength());
        Assert.DoesNotContain(notices.GetProperty("items").EnumerateArray(),
            a => a.GetProperty("title").GetString()!.Contains("Technician"));
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(
            $"/api/v1/dashboard/resident?buildingId={DashboardTestData.ComparisonBuildingId}")).StatusCode);

        using var administrator = Client();
        await LoginForProvisioning(administrator, "testadministrator", password);
        var platform = await administrator.GetFromJsonAsync<PlatformDashboard>("/api/v1/dashboard/administrator");
        Assert.NotNull(platform);
        Assert.Contains(platform.Buildings, b => b.Id == building);
        Assert.Contains(platform.Buildings, b => b.Id == DashboardTestData.ComparisonBuildingId);
        Assert.All(platform.UsersByRole, r => Assert.True(r.Count > 0));
        Assert.Equal("Disabled", platform.Jobs.Status);
        var audit = await administrator.GetFromJsonAsync<JsonElement>($"/api/v1/audit?buildingId={building}&pageSize=100");
        Assert.Contains(audit.GetProperty("items").EnumerateArray(), a => a.GetProperty("action").GetString() == "dashboard_demo.seeded");
    }

    [Fact]
    public async Task DashboardDemoIsAdditiveAndRepeatDoesNotResetWorkflowOrPasswords()
    {
        await SeedRoleTestsAsync();
        Assert.True(await SeedDashboardTestsAsync());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var credentials = await db.LocalCredentials.OrderBy(c => c.Id).Select(c => c.PasswordHash).ToArrayAsync();
        var originalWork = await db.WorkOrders.CountAsync(w => w.BuildingId == RoleTestData.BuildingId);
        var work = await db.WorkOrders.FirstAsync(w => w.BuildingId == DashboardTestData.BuildingId && w.Status == WorkStatus.Assigned);
        work.Status = WorkStatus.OnHold;
        var person = await db.People.FirstAsync(p => p.BuildingId == DashboardTestData.BuildingId);
        person.Email = "edited-dashboard@example.invalid";
        person.Phone = "+1 202-555-0199";
        await db.SaveChangesAsync();
        Assert.False(await SeedDashboardTestsAsync());
        await db.Entry(work).ReloadAsync();
        Assert.Equal(WorkStatus.OnHold, work.Status);
        await db.Entry(person).ReloadAsync();
        Assert.Equal("edited-dashboard@example.invalid", person.Email);
        Assert.Equal("+1 202-555-0199", person.Phone);
        Assert.Equal(originalWork, await db.WorkOrders.CountAsync(w => w.BuildingId == RoleTestData.BuildingId));
        Assert.Equal(9, await db.WorkOrders.CountAsync(w =>
            w.BuildingId == DashboardTestData.BuildingId || w.BuildingId == DashboardTestData.ComparisonBuildingId));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "dashboard_demo.seeded"));
        Assert.Equal(credentials, await db.LocalCredentials.OrderBy(c => c.Id).Select(c => c.PasswordHash).ToArrayAsync());
    }

    [Fact]
    public async Task DashboardDemoFailsBeforeWritingWhenRequiredLoginIsMissingOrAuthenticationModeIsWrong()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(SeedDashboardTestsAsync);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.False(await db.Buildings.AnyAsync(b => b.Id == DashboardTestData.BuildingId));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Auth:Mode"] = "Entra" }).Build();
        var environment = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development" }).Environment;
        await Assert.ThrowsAsync<InvalidOperationException>(() => DashboardTestData.SeedAsync(db, configuration, environment, TimeProvider.System));
        environment.EnvironmentName = "Production";
        configuration["Auth:Mode"] = "Local";
        await Assert.ThrowsAsync<InvalidOperationException>(() => DashboardTestData.SeedAsync(db, configuration, environment, TimeProvider.System));
        Assert.False(await db.Buildings.AnyAsync(b => b.Id == DashboardTestData.ComparisonBuildingId));
    }
}
