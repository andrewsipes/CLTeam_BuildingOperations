using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    private async Task<(Guid Actor, Guid Entity, Guid[] Ids)> SeedAuditViewerAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var actor = await db.Accounts.Where(a => a.ObjectId == ApiFactory.ManagerOid).Select(a => a.Id).SingleAsync();
        var entity = Guid.NewGuid();
        var start = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var ids = Enumerable.Range(1, 8).Select(i => Guid.Parse($"30000000-0000-0000-0000-{i:D12}")).ToArray();
        for (var i = 0; i < ids.Length; i++)
        {
            db.Audit.Add(new AuditEntry
            {
                Id = ids[i], ActorId = i == 3 ? factory.ResidentId : i is 4 or 6 ? null : actor,
                ActorType = i == 4 ? "System" : i == 6 ? "Anonymous" : "Account",
                BuildingId = i == 4 ? null : i == 5 ? factory.OtherBuildingId : factory.BuildingId,
                EntityType = i == 3 ? "Lease" : i == 4 ? "ScheduledRun" : i == 6 ? "OperationAttempt" : "WorkOrder",
                ResourceId = i is 0 or 1 or 5 or 7 ? entity : Guid.NewGuid(),
                Action = i == 3 ? "viewer.lease" : i == 4 ? "viewer.tick" : i == 6 ? "viewer.rejected" : "viewer.work_order",
                At = i switch
                {
                    0 => start, 1 or 7 => start.AddDays(1).AddTicks(-1), 2 => start.AddDays(1),
                    5 => start.AddHours(10), 6 => start.AddHours(11), _ => start.AddHours(12)
                },
                Outcome = i == 6 ? "Failure" : "Success",
                CorrelationId = $"viewer-correlation-{i}",
                ChangesJson = "{\"note\":\"not-searchable-private-text\"}"
            });
        }
        await db.SaveChangesAsync();
        return (actor, entity, ids);
    }

    [Fact]
    public async Task AuditViewerFiltersCombineBeforeStableSqlPaginationAndTotals()
    {
        var (actor, entity, ids) = await SeedAuditViewerAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var query = $"/api/v1/audit?buildingId={factory.BuildingId}&entityType=WorkOrder&entityId={entity}" +
            $"&actor={actor}&action=viewer.work_order&from=2030-01-01T00:00:00Z&until=2030-01-02T00:00:00Z";
        var first = await manager.GetFromJsonAsync<Page<AuditView>>(query + "&sort=oldest&pageSize=2", Json);
        var second = await manager.GetFromJsonAsync<Page<AuditView>>(query + "&sort=oldest&pageSize=2&page=2", Json);
        Assert.Equal(3, first!.Total);
        Assert.Equal(2, first.PageSize);
        Assert.Equal(new[] { ids[0], ids[1] }, first.Items.Select(a => a.Id));
        Assert.Equal(3, second!.Total);
        Assert.Equal(2, second.PageNumber);
        Assert.Equal(new[] { ids[7] }, second.Items.Select(a => a.Id));
        var newest = await manager.GetFromJsonAsync<Page<AuditView>>(query + "&pageSize=2", Json);
        Assert.Equal(new[] { ids[1], ids[7] }, newest!.Items.Select(a => a.Id));
        var repeated = await manager.GetFromJsonAsync<Page<AuditView>>(query + "&pageSize=2", Json);
        Assert.Equal(newest.Items.Select(a => a.Id), repeated!.Items.Select(a => a.Id));
        var empty = await manager.GetFromJsonAsync<Page<AuditView>>(query + "&pageSize=2&page=3", Json);
        Assert.Equal(3, empty!.Total);
        Assert.Empty(empty.Items);
    }

    [Fact]
    public async Task AuditViewerFiltersActorNamesKindsSearchAndUtcBoundaries()
    {
        var (actor, entity, ids) = await SeedAuditViewerAsync();
        using var admin = factory.Client(ApiFactory.AdminOid);
        var scoped = $"/api/v1/audit?buildingId={factory.BuildingId}&action=viewer.";
        foreach (var filter in new[] { $"actor={actor}", "actor=BuildingManager", "entityType=WorkOrder" })
        {
            var result = await admin.GetFromJsonAsync<Page<AuditView>>($"{scoped}&{filter}", Json);
            Assert.Equal(4, result!.Total);
        }
        var entityRows = await admin.GetFromJsonAsync<Page<AuditView>>($"{scoped}&entityId={entity}", Json);
        Assert.Equal(3, entityRows!.Total);
        var lease = await admin.GetFromJsonAsync<Page<AuditView>>($"{scoped}&search=viewer.lease", Json);
        Assert.Equal(ids[3], Assert.Single(lease!.Items).Id);
        var kind = await admin.GetFromJsonAsync<Page<AuditView>>("/api/v1/audit?action=viewer.&actor=System", Json);
        Assert.Equal(ids[4], Assert.Single(kind!.Items).Id);
        var anonymous = await admin.GetFromJsonAsync<Page<AuditView>>($"{scoped}&actor=Anonymous", Json);
        Assert.Equal(ids[6], Assert.Single(anonymous!.Items).Id);
        var offset = await admin.GetFromJsonAsync<Page<AuditView>>(
            $"{scoped}&from=2030-01-02T00:00:00%2B02:00&until=2030-01-02T00:00:00Z", Json);
        Assert.Equal(new[] { ids[1], ids[7] }, offset!.Items.Select(a => a.Id));
        var midnight = await admin.GetFromJsonAsync<Page<AuditView>>($"{scoped}&from=2030-01-02T00:00:00Z", Json);
        Assert.Equal(ids[2], Assert.Single(midnight!.Items).Id);
        foreach (var term in new[] { "viewer-correlation-3", factory.ResidentId.ToString(), "Synthetic Resident" })
        {
            var result = await admin.GetFromJsonAsync<Page<AuditView>>($"{scoped}&search={Uri.EscapeDataString(term)}", Json);
            Assert.Equal(ids[3], Assert.Single(result!.Items).Id);
        }
        foreach (var term in new[] { "%", "not-searchable-private-text", "absent-record" })
        {
            var result = await admin.GetFromJsonAsync<Page<AuditView>>($"{scoped}&search={Uri.EscapeDataString(term)}", Json);
            Assert.Equal(0, result!.Total);
            Assert.Empty(result.Items);
        }
    }

    [Fact]
    public async Task AuditViewerNeverBroadensBuildingAuthorizationOrFilteredCounts()
    {
        await SeedAuditViewerAsync();
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var anonymous = factory.Client();
        var global = "/api/v1/audit?action=viewer.";
        Assert.Equal(8, (await admin.GetFromJsonAsync<Page<AuditView>>(global, Json))!.Total);
        var scoped = $"{global}&buildingId={factory.BuildingId}";
        Assert.Equal(6, (await manager.GetFromJsonAsync<Page<AuditView>>(scoped, Json))!.Total);
        Assert.Equal(0, (await manager.GetFromJsonAsync<Page<AuditView>>(
            $"{scoped}&search=viewer-correlation-5", Json))!.Total);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(global)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(
            $"{global}&buildingId={factory.OtherBuildingId}&search=absent")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(scoped)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(scoped)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(scoped)).StatusCode);
    }

    [Fact]
    public async Task AuditFilterOptionsCoverAllAuthorizedPagesAndDeduplicateActors()
    {
        var (actor, _, _) = await SeedAuditViewerAsync();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            for (var index = 0; index < 30; index++)
                db.Audit.Add(new AuditEntry
                {
                    ActorId = actor, ActorType = "Account", BuildingId = factory.BuildingId,
                    EntityType = $"DropdownEntity{index:D2}", Action = $"dropdown.action.{index:D2}",
                    ResourceId = Guid.NewGuid(), At = DateTimeOffset.Parse("2040-01-01T00:00:00Z"),
                    Outcome = "Success", CorrelationId = $"dropdown-{index}", ChangesJson = "{\"private\":\"excluded\"}"
                });
            await db.SaveChangesAsync();
        }
        using var admin = factory.Client(ApiFactory.AdminOid);
        var firstPage = await admin.GetFromJsonAsync<Page<AuditView>>("/api/v1/audit", Json);
        Assert.DoesNotContain(firstPage!.Items, a => a.EntityType == "WorkOrder");
        var options = await admin.GetFromJsonAsync<AuditFilterOptions>("/api/v1/audit/filter-options", Json);
        Assert.Contains("WorkOrder", options!.EntityTypes);
        Assert.Contains("DropdownEntity29", options.EntityTypes);
        Assert.Contains("viewer.work_order", options.Actions);
        Assert.Contains("dropdown.action.29", options.Actions);
        Assert.Equal(options.EntityTypes.Length, options.EntityTypes.Distinct().Count());
        Assert.Equal(options.Actions.Length, options.Actions.Distinct().Count());
        Assert.Equal("Synthetic BuildingManager", Assert.Single(options.Actors, a => a.ActorId == actor).ActorName);
        Assert.Contains(options.Actors, a => a.ActorId == null && a.ActorType == "System");
        Assert.Contains(options.Actors, a => a.ActorId == null && a.ActorType == "Anonymous");
        var payload = await admin.GetStringAsync("/api/v1/audit/filter-options");
        Assert.DoesNotContain("changesJson", payload);
        Assert.DoesNotContain("correlationId", payload);
    }

    [Fact]
    public async Task AuditFilterOptionsEnforceTheSameScopeAsAuditRecords()
    {
        await SeedAuditViewerAsync();
        Guid otherActor;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            otherActor = await db.Accounts.Where(a => a.ObjectId == ApiFactory.OutsiderOid).Select(a => a.Id).SingleAsync();
            db.Audit.Add(new AuditEntry
            {
                ActorId = otherActor, ActorType = "Account", BuildingId = factory.OtherBuildingId,
                EntityType = "OtherBuildingOnly", Action = "other_building.only", ResourceId = Guid.NewGuid(),
                At = DateTimeOffset.UtcNow, Outcome = "Success", CorrelationId = "other-only", ChangesJson = "{\"note\":\"private\"}"
            });
            await db.SaveChangesAsync();
        }
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var scoped = $"/api/v1/audit/filter-options?buildingId={factory.BuildingId}";
        var options = await manager.GetFromJsonAsync<AuditFilterOptions>(scoped, Json);
        Assert.Contains("WorkOrder", options!.EntityTypes);
        Assert.DoesNotContain("OtherBuildingOnly", options.EntityTypes);
        Assert.DoesNotContain("other_building.only", options.Actions);
        Assert.DoesNotContain("viewer.tick", options.Actions);
        Assert.DoesNotContain(options.Actors, a => a.ActorId == otherActor);
        Assert.DoesNotContain(options.Actors, a => a.ActorType == "System");
        using var admin = factory.Client(ApiFactory.AdminOid);
        var global = await admin.GetFromJsonAsync<AuditFilterOptions>("/api/v1/audit/filter-options", Json);
        Assert.Contains("OtherBuildingOnly", global!.EntityTypes);
        Assert.Contains(global.Actors, a => a.ActorId == otherActor);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/v1/audit/filter-options")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(
            $"/api/v1/audit/filter-options?buildingId={factory.OtherBuildingId}")).StatusCode);
        foreach (var identity in new[] { ApiFactory.ResidentOid, ApiFactory.TechnicianOid })
        {
            using var denied = factory.Client(identity);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(scoped)).StatusCode);
        }
        using var anonymous = factory.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(scoped)).StatusCode);
    }

    [Theory]
    [InlineData("from=2030-01-02T00:00:00Z&until=2030-01-01T00:00:00Z", 422)]
    [InlineData("from=2030-01-01T00:00:00Z&until=2030-01-01T00:00:00Z", 422)]
    [InlineData("from=not-a-date", 400)]
    [InlineData("entityId=not-a-guid", 400)]
    [InlineData("sort=not-supported", 400)]
    [InlineData("page=0", 400)]
    [InlineData("pageSize=101", 400)]
    [InlineData("page=2147483647&pageSize=100", 400)]
    public async Task AuditViewerRejectsInvalidQueriesWithCorrelatedProblems(string query, int status)
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        var response = await admin.GetAsync($"/api/v1/audit?{query}");
        Assert.Equal(status, (int)response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(status, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(Assert.Single(response.Headers.GetValues("X-Correlation-ID")),
            problem.RootElement.GetProperty("traceId").GetString());
        if (status == 422) Assert.Equal("invalid_date_range", problem.RootElement.GetProperty("title").GetString());
    }
}
