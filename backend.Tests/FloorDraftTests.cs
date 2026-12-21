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
    private static object FloorMove(JsonElement unit, decimal x, decimal y = 0) =>
        new { id = unit.GetProperty("id").GetGuid(), layout = new { x, y, width = 20, height = 20,
            version = unit.GetProperty("version").GetString() } };

    [Theory]
    [InlineData(Role.BuildingManager)]
    [InlineData(Role.Administrator)]
    public async Task FloorDraftSwapsObjectsAtomicallyAndRefreshesTheSharedMap(Role role)
    {
        using var writer = factory.Client(role == Role.Administrator ? ApiFactory.AdminOid : ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Whole floor draft" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var first = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "First", 0)));
        var second = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Second", 40)));
        var feature = await LifecycleBody(await writer.PostAsJsonAsync(path + "/layout-features", LayoutFeatureBody(floorId, "Wall", 80)));
        await writer.GetAsync(path + "/map");
        var response = await writer.PutAsJsonAsync($"{path}/floors/{floorId}/layout", new
        {
            units = new[] { FloorMove(first, 40), FloorMove(second, 80) },
            features = new[] { new { id = feature.GetProperty("id").GetGuid(),
                layout = LayoutFeatureBody(floorId, "Wall", 0, version: feature.GetProperty("version").GetString()) } }
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, saved.GetProperty("units").GetArrayLength());
        var current = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.Equal(40m, current.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetGuid() ==
            first.GetProperty("id").GetGuid()).GetProperty("x").GetDecimal());
        Assert.Equal(0m, current.GetProperty("features").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() ==
            feature.GetProperty("id").GetGuid()).GetProperty("x").GetDecimal());
    }

    [Fact]
    public async Task FloorDraftRollsBackEveryMoveAndAdditionWhenOneVersionIsStale()
    {
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Stale draft" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var first = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "First", 0)));
        var second = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Second", 40)));
        (await writer.PutAsJsonAsync($"{path}/units/{second.GetProperty("id").GetGuid()}/layout",
            new { x = 40, y = 0, width = 20, height = 20, version = second.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
        var before = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
        var response = await writer.PutAsJsonAsync($"{path}/floors/{floorId}/layout", new
        {
            units = new[] { FloorMove(first, 100), FloorMove(second, 140) },
            newFeatures = new[] { new { id = Guid.NewGuid(), feature = LayoutFeatureBody(floorId, "Elevator", 200) } }
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(response.Headers.GetValues("X-Correlation-ID").Single(), problem.GetProperty("traceId").GetString());
        var after = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.Equal(before.GetRawText(), after.GetRawText());
    }

    [Fact]
    public async Task FloorDraftValidatesFinalGeometryInsteadOfIntermediatePositions()
    {
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Final validation" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var first = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "First", 0)));
        var second = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Second", 40)));
        var before = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
        await AssertLayoutOverlap(await writer.PutAsJsonAsync($"{path}/floors/{floorId}/layout", new
        { units = new[] { FloorMove(first, 100), FloorMove(second, 110) } }));
        Assert.Equal(before.GetRawText(), (await writer.GetFromJsonAsync<JsonElement>(path + "/map")).GetRawText());
        Assert.Equal(HttpStatusCode.OK, (await writer.PutAsJsonAsync($"{path}/floors/{floorId}/layout", new
        { units = new[] { FloorMove(first, 100), FloorMove(second, 120) } })).StatusCode);
    }

    [Fact]
    public async Task FloorDraftCreatesMixedObjectsAndRemovesAFeatureInOneTransaction()
    {
        using var writer = factory.Client(ApiFactory.AdminOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Mixed draft" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var obstacle = await LifecycleBody(await writer.PostAsJsonAsync(path + "/layout-features", LayoutFeatureBody(floorId, "Wall", 0)));
        var unitId = Guid.NewGuid();
        var featureId = Guid.NewGuid();
        var body = new
        {
            newUnits = new[] { new { id = unitId, unit = LayoutUnit(floorId, "New unit", 0) } },
            newFeatures = new[] { new { id = featureId, feature = LayoutFeatureBody(floorId, "Stairwell", 20) } },
            removedFeatures = new[] { new { id = obstacle.GetProperty("id").GetGuid(), version = obstacle.GetProperty("version").GetString() } }
        };
        Assert.Equal(HttpStatusCode.OK, (await writer.PutAsJsonAsync($"{path}/floors/{floorId}/layout", body)).StatusCode);
        var map = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.Contains(map.GetProperty("units").EnumerateArray(), u => u.GetProperty("id").GetGuid() == unitId);
        Assert.Contains(map.GetProperty("features").EnumerateArray(), f => f.GetProperty("id").GetGuid() == featureId);
        Assert.DoesNotContain(map.GetProperty("features").EnumerateArray(), f => f.GetProperty("id").GetGuid() == obstacle.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await writer.PutAsJsonAsync($"{path}/floors/{floorId}/layout", body)).StatusCode);
    }

    [Fact]
    public async Task FloorDraftRejectsWrongFloorDuplicateIdsInvalidGeometryAndEmptyDrafts()
    {
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Scope checks" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var unit = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "First", 0)));
        var url = $"{path}/floors/{floorId}/layout";
        Assert.Equal(HttpStatusCode.BadRequest, (await writer.PutAsJsonAsync(url, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await writer.PutAsJsonAsync(url,
            new { units = new[] { FloorMove(unit, 100), FloorMove(unit, 140) } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await writer.PutAsJsonAsync(url,
            new { units = new[] { FloorMove(unit, -1) } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await writer.PutAsJsonAsync($"{path}/floors/{Guid.NewGuid()}/layout",
            new { units = new[] { FloorMove(unit, 100) } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await writer.PutAsJsonAsync(url,
            new { newUnits = new[] { new { id = Guid.NewGuid(), unit = LayoutUnit(Guid.NewGuid(), "Wrong floor", 100) } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await writer.PutAsJsonAsync(url,
            new { newUnits = new[] { new { id = unit.GetProperty("id").GetGuid(), unit = LayoutUnit(floorId, "Duplicate", 100) } } })).StatusCode);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(url,
            new { units = new[] { FloorMove(unit, 100) } })).StatusCode);
    }

    [Fact]
    public async Task FloorDraftSerializesConcurrentBatchesAndLegacyMoves()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Batch race" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var first = await LifecycleBody(await manager.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "First", 0)));
        var second = await LifecycleBody(await manager.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Second", 40)));
        var responses = await Task.WhenAll(
            manager.PutAsJsonAsync($"{path}/floors/{floorId}/layout", new { units = new[] { FloorMove(first, 100) } }),
            admin.PutAsJsonAsync($"{path}/units/{second.GetProperty("id").GetGuid()}/layout",
                new { x = 100, y = 0, width = 20, height = 20, version = second.GetProperty("version").GetString() }));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        await AssertLayoutOverlap(Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Theory]
    [InlineData("units")]
    [InlineData("features")]
    [InlineData("newUnits")]
    [InlineData("newFeatures")]
    [InlineData("removedFeatures")]
    public async Task FloorDraftRejectsNullCollectionsAndEntriesWithoutServerErrors(string collection)
    {
        using var writer = factory.Client(ApiFactory.ManagerOid);
        foreach (var value in new[] { "null", "[null]" })
        {
            using var content = new StringContent($"{{\"{collection}\":{value}}}", System.Text.Encoding.UTF8, "application/json");
            var response = await writer.PutAsync($"/api/v1/buildings/{factory.BuildingId}/floors/{factory.FloorId}/layout", content);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(response.Headers.GetValues("X-Correlation-ID").Single(), problem.GetProperty("traceId").GetString());
        }
    }

    [Fact]
    public async Task FloorDraftRejectedMixedSaveRollsBackDeletionCreationAndAuditAndAllowsLegacyRepair()
    {
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Repair draft" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var first = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "First", 0)));
        var second = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Second", 40)));
        var obstacle = await LifecycleBody(await writer.PostAsJsonAsync(path + "/layout-features", LayoutFeatureBody(floorId, "Wall", 80)));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var auditBefore = await db.Audit.CountAsync();
        await AssertLayoutOverlap(await writer.PutAsJsonAsync($"{path}/floors/{floorId}/layout", new
        {
            units = new[] { FloorMove(first, 40) },
            newFeatures = new[] { new { id = Guid.NewGuid(), feature = LayoutFeatureBody(floorId, "Elevator", 140) } },
            removedFeatures = new[] { new { id = obstacle.GetProperty("id").GetGuid(), version = obstacle.GetProperty("version").GetString() } }
        }));
        Assert.Equal(auditBefore, await db.Audit.CountAsync());
        Assert.Equal(1, await db.LayoutFeatures.CountAsync(f => f.FloorId == floorId));
        // Simulate an existing pre-enforcement overlap; unrelated pairs must not block a repair.
        await db.Units.Where(u => u.Id == second.GetProperty("id").GetGuid()).ExecuteUpdateAsync(setters => setters.SetProperty(u => u.X, 0));
        Assert.Equal(HttpStatusCode.OK, (await writer.PutAsJsonAsync($"{path}/floors/{floorId}/layout", new
        {
            features = new[] { new { id = obstacle.GetProperty("id").GetGuid(),
                layout = LayoutFeatureBody(floorId, "Wall", 120.1234m, version: obstacle.GetProperty("version").GetString()) } }
        })).StatusCode);
        Assert.Equal(120.1234m, await db.LayoutFeatures.Where(f => f.Id == obstacle.GetProperty("id").GetGuid()).Select(f => f.X).SingleAsync());
    }
}
