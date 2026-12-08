using System.Net;
using System.Net.Http.Json;
using BuildingOperations.Modules.Identity;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class LocalAuthTests
{
    [Fact]
    public async Task DashboardLayoutFollowsTheSignedInAccountAcrossSessionsAndRejectsStaleSaves()
    {
        await SeedRoleTestsAsync();
        using var first = Client();
        using var second = Client();
        using var resident = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/v1/me/dashboard-layout")).StatusCode);
        await LoginForProvisioning(first, "testtechnician", password);
        await LoginForProvisioning(second, "testtechnician", password);
        await LoginForProvisioning(resident, "testresident", password);
        var initial = await first.GetFromJsonAsync<DashboardLayoutResponse>("/api/v1/me/dashboard-layout");
        Assert.NotNull(initial);
        Assert.Null(initial.Version);
        var layout = new DashboardLayout(["My notifications", "Assigned work"],
            new() { ["My notifications"] = new("full", "tall") }, ["My profile & access"]);
        var created = await first.PutAsJsonAsync("/api/v1/me/dashboard-layout", new DashboardLayoutRequest(layout, null));
        created.EnsureSuccessStatusCode();
        var saved = await created.Content.ReadFromJsonAsync<DashboardLayoutResponse>();
        Assert.NotNull(saved);
        Assert.NotNull(saved.Version);
        var otherSession = await second.GetFromJsonAsync<DashboardLayoutResponse>("/api/v1/me/dashboard-layout");
        Assert.NotNull(otherSession);
        Assert.Equal(layout.Order, otherSession.Layout.Order);
        Assert.Equal(layout.Hidden, otherSession.Layout.Hidden);
        Assert.Equal(new DashboardModuleSize("full", "tall"), otherSession.Layout.Sizes["My notifications"]);
        var otherAccount = await resident.GetFromJsonAsync<DashboardLayoutResponse>("/api/v1/me/dashboard-layout");
        Assert.NotNull(otherAccount);
        Assert.Empty(otherAccount.Layout.Order);
        Assert.Empty(otherAccount.Layout.Hidden);
        Assert.Null(otherAccount.Version);
        var reset = await second.PutAsJsonAsync("/api/v1/me/dashboard-layout",
            new DashboardLayoutRequest(new([], new(), []), otherSession.Version));
        reset.EnsureSuccessStatusCode();
        var stale = await first.PutAsJsonAsync("/api/v1/me/dashboard-layout",
            new DashboardLayoutRequest(layout, saved.Version));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var conflict = await stale.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("concurrent_change", conflict.GetProperty("title").GetString());
        Assert.False(string.IsNullOrWhiteSpace(conflict.GetProperty("traceId").GetString()));
        var after = await first.GetFromJsonAsync<DashboardLayoutResponse>("/api/v1/me/dashboard-layout");
        Assert.NotNull(after);
        Assert.Empty(after.Layout.Order);
        Assert.Empty(after.Layout.Sizes);
        Assert.Empty(after.Layout.Hidden);
        Assert.Equal(HttpStatusCode.Conflict, (await first.PutAsJsonAsync("/api/v1/me/dashboard-layout",
            new DashboardLayoutRequest(layout, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync("/api/v1/dashboard/administrator")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync(
            $"/api/v1/dashboard/manager?buildingId={RoleTestData.BuildingId}")).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<OperationsDbContext>().DashboardPreferences.CountAsync());
    }

    [Fact]
    public async Task DashboardLayoutValidatesSizeAndNamesAndRequiresCsrf()
    {
        await SeedRoleTestsAsync();
        using var client = Client();
        await LoginForProvisioning(client, "testtechnician", password);
        const string endpoint = "/api/v1/me/dashboard-layout";
        var valid = new DashboardLayoutRequest(new(["Assigned work"], new(), []), null);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(endpoint, valid)).StatusCode);
        await CsrfAsync(client);
        object[] invalid =
        [
            new { layout = (object?)null, version = (string?)null },
            new DashboardLayoutRequest(new(["Assigned work", "Assigned work"], new(), []), null),
            new DashboardLayoutRequest(new([""], new(), []), null),
            new DashboardLayoutRequest(new([], new() { ["Assigned work"] = new("wide", "auto") }, []), null),
            new DashboardLayoutRequest(new([], new() { ["Assigned work"] = null! }, []), null),
            new DashboardLayoutRequest(new([], new(), [new string('x', 121)]), null),
            new DashboardLayoutRequest(new(Enumerable.Range(0, 101).Select(i => $"Module {i}").ToArray(), new(), []), null),
            new DashboardLayoutRequest(new([], new(), []), [1])
        ];
        foreach (var request in invalid)
        {
            var response = await client.PutAsJsonAsync(endpoint, request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
            Assert.True(problem.TryGetProperty("traceId", out _));
        }
        var stored = await client.GetFromJsonAsync<DashboardLayoutResponse>(endpoint);
        Assert.NotNull(stored);
        Assert.Null(stored.Version);
    }

    [Fact]
    public async Task DisabledAccountsCannotReadOrChangeTheirSavedLayout()
    {
        await SeedRoleTestsAsync();
        using var client = Client();
        await LoginForProvisioning(client, "testtechnician", password);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var account = await db.Accounts.SingleAsync(a => a.Id == RoleTestData.AccountId(Role.Technician));
        account.Enabled = false;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me/dashboard-layout")).StatusCode);
        await CsrfAsync(client);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync("/api/v1/me/dashboard-layout",
            new DashboardLayoutRequest(new([], new(), []), null))).StatusCode);
        Assert.Empty(await db.DashboardPreferences.ToListAsync());
    }
}
