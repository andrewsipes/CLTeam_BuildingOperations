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
    private object FeatureBody(string kind = "Corridor", decimal x = 10, decimal width = 24,
        string label = " Synthetic feature ", int quarterTurns = 0, Guid? floorId = null, string? version = null) =>
        new
        {
            floorId = floorId ?? factory.FloorId,
            kind,
            label,
            x,
            y = 300,
            width = kind is "Stairwell" or "Elevator" ? 90 : width,
            height = kind is "Stairwell" or "Elevator" ? 80 : 16,
            quarterTurns,
            version
        };

    [Theory]
    [InlineData("Corridor", Role.BuildingManager)]
    [InlineData("Stairwell", Role.BuildingManager)]
    [InlineData("Elevator", Role.BuildingManager)]
    [InlineData("Wall", Role.BuildingManager)]
    [InlineData("Corridor", Role.Administrator)]
    [InlineData("Stairwell", Role.Administrator)]
    [InlineData("Elevator", Role.Administrator)]
    [InlineData("Wall", Role.Administrator)]
    public async Task SharedLayoutPersistsFeaturesForEveryAuthorizedViewerAndInvalidatesWarmCache(string kind, Role role)
    {
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var data = setup.ServiceProvider.GetRequiredService<OperationsDbContext>();
            (await data.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId)).TechnicianId = factory.TechnicianId;
            await data.SaveChangesAsync();
        }
        using var writer = factory.Client(role == Role.Administrator ? ApiFactory.AdminOid : ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        await writer.GetAsync(path + "/map");
        var response = await writer.PostAsJsonAsync(path + "/layout-features", FeatureBody(kind));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var feature = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = feature.GetProperty("id").GetGuid();
        (await writer.GetAsync(response.Headers.Location)).EnsureSuccessStatusCode();
        var version = feature.GetProperty("version").GetString();
        var updated = await LifecycleBody(await writer.PutAsJsonAsync($"{path}/layout-features/{id}",
            FeatureBody(kind, x: 123.0625m, quarterTurns: 3, version: version)));
        Assert.Equal("Synthetic feature", updated.GetProperty("label").GetString());
        Assert.NotEqual(version, updated.GetProperty("version").GetString());
        foreach (var oid in new[] { ApiFactory.ManagerOid, ApiFactory.AdminOid, ApiFactory.ResidentOid, ApiFactory.TechnicianOid })
        {
            using var viewer = factory.Client(oid);
            var map = await viewer.GetFromJsonAsync<JsonElement>(path + "/map");
            var shared = Assert.Single(map.GetProperty("features").EnumerateArray(), f => f.GetProperty("id").GetGuid() == id);
            Assert.Equal(123.0625m, shared.GetProperty("x").GetDecimal());
            Assert.Equal(3, shared.GetProperty("quarterTurns").GetInt32());
            Assert.Equal(kind, shared.GetProperty("kind").GetString());
            if (oid == ApiFactory.TechnicianOid)
                Assert.Equal(JsonValueKind.Null, map.GetProperty("occupiedUnitIds").ValueKind);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await writer.PutAsJsonAsync($"{path}/layout-features/{id}",
            FeatureBody(kind, x: 123.0625m, quarterTurns: 3, version: version))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(writer, $"{path}/layout-features/{id}", feature)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(writer, $"{path}/layout-features/{id}", updated)).StatusCode);
        var after = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.DoesNotContain(after.GetProperty("features").EnumerateArray(), f => f.GetProperty("id").GetGuid() == id);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.False(await db.LayoutFeatures.AnyAsync(f => f.Id == id));
        var audits = await db.Audit.Where(a => a.ResourceId == id).ToListAsync();
        Assert.Equal(3, audits.Count);
        Assert.DoesNotContain(audits, a => a.ChangesJson.Contains("Synthetic feature"));
    }

    [Fact]
    public async Task SharedLayoutCannotCreateOrConvertFeaturesToRemovedDoorKind()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}/layout-features";
        var feature = await LifecycleBody(await manager.PostAsJsonAsync(path, FeatureBody()));
        var resource = $"{path}/{feature.GetProperty("id").GetGuid()}";
        var before = await manager.GetFromJsonAsync<JsonElement>(resource);
        var numericDoor = new
        {
            floorId = factory.FloorId,
            kind = 2,
            label = "Unsupported",
            x = 10,
            y = 20,
            width = 24,
            height = 16,
            quarterTurns = 0,
            version = feature.GetProperty("version").GetString()
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync(path, numericDoor)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PutAsJsonAsync(resource, numericDoor)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PutAsJsonAsync(resource,
            FeatureBody("Door", version: feature.GetProperty("version").GetString()))).StatusCode);
        var unchanged = await manager.GetFromJsonAsync<JsonElement>(resource);
        Assert.Equal(before.GetRawText(), unchanged.GetRawText());
    }

    [Fact]
    public async Task OnlyAdministratorsOrAssignedBuildingManagersCanChangeLayoutThroughNewOrLegacyRoutes()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var feature = await LifecycleBody(await manager.PostAsJsonAsync(path + "/layout-features", FeatureBody()));
        var id = feature.GetProperty("id").GetGuid();
        var map = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        var unit = Assert.Single(map.GetProperty("units").EnumerateArray(), u => u.GetProperty("id").GetGuid() == factory.UnitId);
        foreach (var oid in new[] { ApiFactory.ResidentOid, ApiFactory.TechnicianOid, ApiFactory.OutsiderOid })
        {
            using var other = factory.Client(oid);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(path + "/layout-features", FeatureBody())).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"{path}/layout-features/{id}",
                FeatureBody(version: feature.GetProperty("version").GetString()))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await LifecycleDelete(other, $"{path}/layout-features/{id}", feature)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"{path}/units/{factory.UnitId}/layout",
                new { x = 40, y = 50, width = 80, height = 60, version = unit.GetProperty("version").GetString() })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"{path}/units/{factory.UnitId}",
                PropertyUnit(factory.FloorId, "Moved without permission", "Apartment", 2))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(path + "/floors", new { name = "Forbidden", number = 5 })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(path + "/units",
                PropertyUnit(factory.FloorId, "Forbidden", "Apartment", 2))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await LifecycleDelete(other, $"{path}/units/{factory.UnitId}", unit)).StatusCode);
        }
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{path}/layout-features/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync(
            $"/api/v1/buildings/{factory.OtherBuildingId}/layout-features", FeatureBody())).StatusCode);
    }

    [Theory]
    [InlineData(Role.BuildingManager)]
    [InlineData(Role.Administrator)]
    public async Task UnitPlacementUsesConcurrencyAndPreservesAllNonGeometryFieldsAndPrivateStatus(Role role)
    {
        using var manager = factory.Client(role == Role.Administrator ? ApiFactory.AdminOid : ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var before = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        var unit = Assert.Single(before.GetProperty("units").EnumerateArray(), u => u.GetProperty("id").GetGuid() == factory.UnitId);
        var request = new { x = 800.0625m, y = 300m, width = 103m, height = 79m, version = unit.GetProperty("version").GetString() };
        var updated = await LifecycleBody(await manager.PutAsJsonAsync($"{path}/units/{factory.UnitId}/layout", request));
        foreach (var field in new[] { "number", "area", "type", "rooms", "isCommonSpace", "floorId", "buildingId" })
            Assert.Equal(unit.GetProperty(field).GetRawText(), updated.GetProperty(field).GetRawText());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync($"{path}/units/{factory.UnitId}/layout", request)).StatusCode);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var shared = await resident.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.Equal(800.0625m, Assert.Single(shared.GetProperty("units").EnumerateArray(),
            u => u.GetProperty("id").GetGuid() == factory.UnitId).GetProperty("x").GetDecimal());
        var after = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.Equal(before.GetProperty("unitStatuses").GetRawText(), after.GetProperty("unitStatuses").GetRawText());
    }

    [Theory]
    [InlineData("Unknown", 0, 20, "Label", 0)]
    [InlineData("Door", 0, 20, "Label", 0)]
    [InlineData("2", 0, 20, "Label", 0)]
    [InlineData("Corridor", -1, 20, "Label", 0)]
    [InlineData("Corridor", 1000001, 20, "Label", 0)]
    [InlineData("Corridor", 0, 0, "Label", 0)]
    [InlineData("Corridor", 0, 20, "   ", 0)]
    [InlineData("Corridor", 0, 20, "Label", 4)]
    public async Task SharedLayoutRejectsInvalidFeaturesWithoutPersisting(string kind, int x, int width, string label, int turns)
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var response = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/layout-features",
            FeatureBody(kind, x, width, label, turns));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(response.Headers.GetValues("X-Correlation-ID").Single(), body.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task SharedLayoutRejectsWrongFloorScopeMissingVersionAndDeletingFeatureBearingFloors()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var otherFloor = await db.Floors.Where(f => f.BuildingId == factory.OtherBuildingId).Select(f => f.Id).FirstAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsJsonAsync(path + "/layout-features", FeatureBody(floorId: otherFloor))).StatusCode);
        var floor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors", new { name = "Feature only", number = 81 }));
        var feature = await LifecycleBody(await manager.PostAsJsonAsync(path + "/layout-features",
            FeatureBody(floorId: floor.GetProperty("id").GetGuid())));
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(manager, $"{path}/floors/{floor.GetProperty("id").GetGuid()}", floor)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PutAsJsonAsync($"{path}/layout-features/{feature.GetProperty("id").GetGuid()}",
            FeatureBody())).StatusCode);
    }
}
