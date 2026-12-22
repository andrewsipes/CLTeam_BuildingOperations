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
    private static object LayoutUnit(Guid floorId, string number, decimal x, decimal y = 0,
        decimal width = 20, decimal height = 20, bool common = false) =>
        new { floorId, number, x, y, width, height, area = 20, type = "Storage", rooms = 0, isCommonSpace = common };

    private static object LayoutFeatureBody(Guid floorId, string kind, decimal x, decimal y = 0,
        decimal? width = null, decimal? height = null, string? version = null) =>
        new
        {
            floorId,
            kind,
            label = "Synthetic obstacle",
            x,
            y,
            width = width ?? (kind is "Stairwell" or "Elevator" ? 90 : 20),
            height = height ?? (kind is "Stairwell" or "Elevator" ? 80 : 20),
            quarterTurns = 0,
            version
        };

    private static async Task AssertLayoutOverlap(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("layout_overlap", problem.GetProperty("title").GetString());
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
        Assert.Equal(response.Headers.GetValues("X-Correlation-ID").Single(), problem.GetProperty("traceId").GetString());
        Assert.DoesNotContain("Synthetic obstacle", problem.GetRawText());
    }

    [Theory]
    [InlineData(Role.BuildingManager)]
    [InlineData(Role.Administrator)]
    public async Task LayoutOverlapRejectsEveryObjectKindForBothWritersWithoutChangingSavedGeometry(Role role)
    {
        using var writer = factory.Client(role == Role.Administrator ? ApiFactory.AdminOid : ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Overlap checks" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var index = 0;
        foreach (var kind in new[] { "Unit", "Common", "Stairwell", "Elevator", "Corridor", "Wall" })
        {
            var x = 100 + index++ * 100;
            var obstacle = kind is "Unit" or "Common"
                ? await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, $"Obstacle {kind}", x, common: kind == "Common"))
                : await writer.PostAsJsonAsync(path + "/layout-features", LayoutFeatureBody(floorId, kind, x));
            Assert.Equal(HttpStatusCode.Created, obstacle.StatusCode);
            var before = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
            await AssertLayoutOverlap(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Rejected", x + 1)));
            await AssertLayoutOverlap(await writer.PostAsJsonAsync(path + "/layout-features", LayoutFeatureBody(floorId, "Wall", x + 1)));
            var after = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
            Assert.Equal(before.GetProperty("units").GetRawText(), after.GetProperty("units").GetRawText());
            Assert.Equal(before.GetProperty("features").GetRawText(), after.GetProperty("features").GetRawText());
        }
    }

    [Fact]
    public async Task LayoutOverlapGuardsNewAndLegacyMovesAndResizesButExcludesSelfAndAllowsOtherFloors()
    {
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Placement" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var unit = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Unit", 0)));
        var id = unit.GetProperty("id").GetGuid();
        var feature = await LifecycleBody(await writer.PostAsJsonAsync(path + "/layout-features", LayoutFeatureBody(floorId, "Corridor", 20)));
        var featureId = feature.GetProperty("id").GetGuid();
        var version = unit.GetProperty("version").GetString();
        await AssertLayoutOverlap(await writer.PutAsJsonAsync($"{path}/units/{id}/layout",
            new { x = 1, y = 0, width = 20, height = 20, version }));
        await AssertLayoutOverlap(await writer.PutAsJsonAsync($"{path}/units/{id}/layout",
            new { x = 0, y = 0, width = 20.0001m, height = 20, version }));
        await AssertLayoutOverlap(await writer.PutAsJsonAsync($"{path}/units/{id}", LayoutUnit(floorId, "Unit", 1)));
        await AssertLayoutOverlap(await writer.PutAsJsonAsync($"{path}/layout-features/{featureId}",
            LayoutFeatureBody(floorId, "Corridor", 19, version: feature.GetProperty("version").GetString())));
        var saved = await LifecycleBody(await writer.PutAsJsonAsync($"{path}/units/{id}/layout",
            new { x = 0, y = 0, width = 20, height = 20, version }));
        Assert.NotEqual(version, saved.GetProperty("version").GetString());
        var unchangedFeature = await LifecycleBody(await writer.PutAsJsonAsync($"{path}/layout-features/{featureId}",
            LayoutFeatureBody(floorId, "Corridor", 20, version: feature.GetProperty("version").GetString())));
        Assert.Equal(20, unchangedFeature.GetProperty("x").GetDecimal());
        var otherFloor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 83, name = "Independent" }));
        Assert.Equal(HttpStatusCode.Created, (await writer.PostAsJsonAsync(path + "/units",
            LayoutUnit(otherFloor.GetProperty("id").GetGuid(), "Other floor", 0))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Corner", 40, 20))).StatusCode);
    }

    [Fact]
    public async Task LayoutOverlapUsesStoredDecimalPrecisionAndKeepsSameIdObjectsOfDifferentKindsDistinct()
    {
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Decimal edges" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var unit = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Unit", 0, width: 10)));
        var edge = await LifecycleBody(await writer.PostAsJsonAsync(path + "/layout-features",
            LayoutFeatureBody(floorId, "Wall", 9.99996m)));
        Assert.Equal(10m, edge.GetProperty("x").GetDecimal());
        await AssertLayoutOverlap(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Too close", 9.99994m)));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        db.LayoutFeatures.Add(new LayoutFeature
        {
            Id = unit.GetProperty("id").GetGuid(),
            BuildingId = factory.BuildingId,
            FloorId = floorId,
            Kind = LayoutFeatureKind.Wall,
            Label = "Synthetic obstacle",
            Width = 10,
            Height = 20
        });
        await db.SaveChangesAsync();
        await AssertLayoutOverlap(await writer.PutAsJsonAsync($"{path}/units/{unit.GetProperty("id").GetGuid()}/layout",
            new { x = 0, y = 0, width = 10, height = 20, version = unit.GetProperty("version").GetString() }));
        var renamed = await LifecycleBody(await writer.PutAsJsonAsync($"{path}/units/{unit.GetProperty("id").GetGuid()}",
            LayoutUnit(floorId, "Renamed without moving", 0, width: 10)));
        Assert.Equal("Renamed without moving", renamed.GetProperty("number").GetString());
    }

    [Fact]
    public async Task LayoutOverlapSerializesConcurrentUnitAndFeatureCreationInTheSameEmptySpace()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var administrator = factory.Client(ApiFactory.AdminOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Concurrent placement" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var results = await Task.WhenAll(
            manager.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Concurrent unit", 100)),
            administrator.PostAsJsonAsync(path + "/layout-features", LayoutFeatureBody(floorId, "Elevator", 100)));
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.Created);
        await AssertLayoutOverlap(Assert.Single(results, result => result.StatusCode == HttpStatusCode.Conflict));
        var map = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.Equal(1, map.GetProperty("units").EnumerateArray().Count(u => u.GetProperty("floorId").GetGuid() == floorId) +
            map.GetProperty("features").EnumerateArray().Count(f => f.GetProperty("floorId").GetGuid() == floorId));
    }

    [Fact]
    public async Task LayoutOverlapSerializesConcurrentMovesAndRejectsMovingToAnOccupiedFloor()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var administrator = factory.Client(ApiFactory.AdminOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Move races" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var first = await LifecycleBody(await manager.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "First", 0)));
        var second = await LifecycleBody(await manager.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Second", 40)));
        var responses = await Task.WhenAll(
            manager.PutAsJsonAsync($"{path}/units/{first.GetProperty("id").GetGuid()}/layout",
                new { x = 100, y = 0, width = 20, height = 20, version = first.GetProperty("version").GetString() }),
            administrator.PutAsJsonAsync($"{path}/units/{second.GetProperty("id").GetGuid()}/layout",
                new { x = 100, y = 0, width = 20, height = 20, version = second.GetProperty("version").GetString() }));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        await AssertLayoutOverlap(Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict));
        var otherFloor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors", new { number = 83, name = "Occupied floor" }));
        var otherFloorId = otherFloor.GetProperty("id").GetGuid();
        (await manager.PostAsJsonAsync(path + "/units", LayoutUnit(otherFloorId, "Other floor", 0))).EnsureSuccessStatusCode();
        await AssertLayoutOverlap(await manager.PutAsJsonAsync($"{path}/units/{first.GetProperty("id").GetGuid()}",
            LayoutUnit(otherFloorId, "First", 0)));
    }

    [Fact]
    public async Task LayoutOverlapAllowsConcurrentOppositeDirectionFloorMovesWithoutLockOrderInversion()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var administrator = factory.Client(ApiFactory.AdminOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var firstFloor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors", new { number = 82, name = "First floor" }));
        var secondFloor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors", new { number = 83, name = "Second floor" }));
        var firstFloorId = firstFloor.GetProperty("id").GetGuid();
        var secondFloorId = secondFloor.GetProperty("id").GetGuid();
        var first = await LifecycleBody(await manager.PostAsJsonAsync(path + "/units", LayoutUnit(firstFloorId, "First", 0)));
        var second = await LifecycleBody(await manager.PostAsJsonAsync(path + "/units", LayoutUnit(secondFloorId, "Second", 0)));
        var responses = await Task.WhenAll(
            manager.PutAsJsonAsync($"{path}/units/{first.GetProperty("id").GetGuid()}", LayoutUnit(secondFloorId, "First", 40)),
            administrator.PutAsJsonAsync($"{path}/units/{second.GetProperty("id").GetGuid()}", LayoutUnit(firstFloorId, "Second", 40)));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var map = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.Equal(secondFloorId, Assert.Single(map.GetProperty("units").EnumerateArray(),
            unit => unit.GetProperty("id").GetGuid() == first.GetProperty("id").GetGuid()).GetProperty("floorId").GetGuid());
        Assert.Equal(firstFloorId, Assert.Single(map.GetProperty("units").EnumerateArray(),
            unit => unit.GetProperty("id").GetGuid() == second.GetProperty("id").GetGuid()).GetProperty("floorId").GetGuid());
    }
}
