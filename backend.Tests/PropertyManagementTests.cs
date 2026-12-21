using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Theory]
    [InlineData("Active")]
    [InlineData("Inactive")]
    public async Task PropertyInventoryPersistsBuildingDetailsAndKeepsBuildingStatusSeparate(string status)
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var created = await LifecycleBody(await admin.PostAsJsonAsync("/api/v1/buildings", new
        {
            name = " Synthetic property ",
            address = " 1 Example Lane ",
            contact = " Synthetic office - office@example.invalid ",
            status
        }));
        var id = created.GetProperty("id").GetGuid();
        var saved = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{id}");
        Assert.Equal("Synthetic property", saved.GetProperty("name").GetString());
        Assert.Equal("1 Example Lane", saved.GetProperty("address").GetString());
        Assert.Equal("Synthetic office - office@example.invalid", saved.GetProperty("contact").GetString());
        Assert.Equal(status, saved.GetProperty("status").GetString());
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var mapBefore = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        (await manager.PutAsJsonAsync(path, new
        {
            name = "Managed property",
            address = "2 Example Lane",
            contact = "Synthetic reception",
            status = "Inactive"
        })).EnsureSuccessStatusCode();
        var mapAfter = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.Equal(mapBefore.GetProperty("occupiedUnitIds").GetRawText(), mapAfter.GetProperty("occupiedUnitIds").GetRawText());
        Assert.Equal(mapBefore.GetProperty("openWorkOrderUnitIds").GetRawText(), mapAfter.GetProperty("openWorkOrderUnitIds").GetRawText());
        // An older client can rename a building without erasing newly recorded metadata.
        (await manager.PutAsJsonAsync(path, new { name = "Renamed property", address = "3 Example Lane" })).EnsureSuccessStatusCode();
        var updated = await manager.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("Synthetic reception", updated.GetProperty("contact").GetString());
        Assert.Equal("Inactive", updated.GetProperty("status").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var audit = await db.Audit.Where(a => a.ResourceId == id && a.Action == "building.created").SingleAsync();
        Assert.DoesNotContain("office@example.invalid", audit.ChangesJson);
        using var changes = JsonDocument.Parse(audit.ChangesJson);
        Assert.Equal("[redacted]", changes.RootElement.GetProperty("changes")[0].GetProperty("after").GetProperty("Contact").GetString());
    }

    [Theory]
    [InlineData("Apartment", 3)]
    [InlineData("Commercial", 2)]
    [InlineData("Storage", 0)]
    [InlineData("Parking", 0)]
    public async Task PropertyInventoryRoundTripsEveryUnitTypeAndRefreshesTheMap(string type, int rooms)
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        await manager.GetAsync(path + "/map");
        var created = await LifecycleBody(await manager.PostAsJsonAsync(path + "/units",
            PropertyUnit(factory.FloorId, type, type, rooms)));
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(type, created.GetProperty("type").GetString());
        Assert.Equal(rooms, created.GetProperty("rooms").GetInt32());
        var floor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors", new { number = -1, name = "Basement level" }));
        var floorId = floor.GetProperty("id").GetGuid();
        await manager.GetAsync(path + "/map");
        (await manager.PutAsJsonAsync($"{path}/units/{id}", PropertyUnit(floorId, "Changed", type, rooms + 1))).EnsureSuccessStatusCode();
        var map = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        var row = Assert.Single(map.GetProperty("units").EnumerateArray(), u => u.GetProperty("id").GetGuid() == id);
        Assert.Equal("Changed", row.GetProperty("number").GetString());
        Assert.Equal(type, row.GetProperty("type").GetString());
        Assert.Equal(rooms + 1, row.GetProperty("rooms").GetInt32());
        Assert.Equal(42.5m, row.GetProperty("area").GetDecimal());
        Assert.Equal(floorId, row.GetProperty("floorId").GetGuid());
        var units = await manager.GetFromJsonAsync<JsonElement>(path + "/units");
        Assert.Contains(units.GetProperty("items").EnumerateArray(), u => u.GetProperty("id").GetGuid() == id &&
            u.GetProperty("type").GetString() == type && u.GetProperty("rooms").GetInt32() == rooms + 1);
        var deleted = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        var removal = Assert.Single(deleted.GetProperty("units").EnumerateArray(), u => u.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(manager, $"{path}/units/{id}", removal)).StatusCode);
        var afterDelete = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.DoesNotContain(afterDelete.GetProperty("units").EnumerateArray(), u => u.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task PropertyInventoryManagesCommonAreasWithoutApartmentAttributesOrCrossBuildingMoves()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        foreach (var label in new[] { "Stairwell", "Basement", "Elevator", "Roof", "Laundry room" })
        {
            var created = await LifecycleBody(await manager.PostAsJsonAsync(path + "/units",
                PropertyUnit(factory.FloorId, label, null, null, common: true)));
            Assert.True(created.GetProperty("isCommonSpace").GetBoolean());
            Assert.Equal(JsonValueKind.Null, created.GetProperty("type").ValueKind);
            Assert.Equal(JsonValueKind.Null, created.GetProperty("rooms").ValueKind);
            var id = created.GetProperty("id").GetGuid();
            var edited = await LifecycleBody(await manager.PutAsJsonAsync($"{path}/units/{id}",
                PropertyUnit(factory.FloorId, label + " updated", null, null, common: true)));
            Assert.Equal(label + " updated", edited.GetProperty("number").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(manager, $"{path}/units/{id}", edited)).StatusCode);
        }
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var otherFloor = await db.Floors.Where(f => f.BuildingId == factory.OtherBuildingId).Select(f => f.Id).FirstAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsJsonAsync($"{path}/units/{factory.UnitId}",
            PropertyUnit(otherFloor, "Wrong scope", "Apartment", 2))).StatusCode);
        Assert.Equal(factory.FloorId, await db.Units.Where(u => u.Id == factory.UnitId).Select(u => u.FloorId).SingleAsync());
    }

    [Theory]
    [InlineData("Apartment", -1)]
    [InlineData("Apartment", 1001)]
    [InlineData("Unrecognised", 2)]
    [InlineData("99", 2)]
    public async Task PropertyInventoryRejectsInvalidAttributesWithCorrelatedValidation(string type, int rooms)
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var response = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/units",
            PropertyUnit(factory.FloorId, "Invalid", type, rooms));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.True(problem.GetProperty("errors").EnumerateObject().Any());
        Assert.Equal(response.Headers.GetValues("X-Correlation-ID").Single(), problem.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task PropertyInventoryRejectsBlankStatusAndOversizedContact()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        foreach (var body in new[]
        {
            new { name = "Invalid", address = "Synthetic", contact = "Office", status = "   " },
            new { name = "Invalid", address = "Synthetic", contact = new string('x', 201), status = "Active" },
            new { name = "Invalid", address = "Synthetic", contact = "Office", status = new string('x', 41) }
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/buildings", body)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Under refurbishment")]
    [InlineData("Normal")]
    [InlineData("Occupied")]
    [InlineData("99")]
    public async Task PropertyInventoryRejectsUnsupportedBuildingStatusOnCreateAndUpdate(string status)
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var before = await admin.GetFromJsonAsync<JsonElement>(path);
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put })
        {
            using var request = new HttpRequestMessage(method, method == HttpMethod.Post ? "/api/v1/buildings" : path)
            {
                Content = JsonContent.Create(new { name = "Invalid", address = "Synthetic", contact = "Office", status })
            };
            var response = await admin.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(response.Headers.GetValues("X-Correlation-ID").Single(), problem.GetProperty("traceId").GetString());
        }
        var after = await admin.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(before.GetProperty("status").GetString(), after.GetProperty("status").GetString());
    }

    [Fact]
    public async Task PropertyInventoryMetadataWritesRetainRoleAndBuildingBoundaries()
    {
        foreach (var oid in new[] { ApiFactory.ResidentOid, ApiFactory.TechnicianOid, ApiFactory.OutsiderOid })
        {
            using var denied = factory.Client(oid);
            var path = $"/api/v1/buildings/{factory.BuildingId}";
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PutAsJsonAsync(path, new
            { name = "Denied", address = "Synthetic", contact = "Office", status = "Inactive" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PostAsJsonAsync(path + "/units",
                PropertyUnit(factory.FloorId, "Denied", "Commercial", 2))).StatusCode);
        }
        using var manager = factory.Client(ApiFactory.ManagerOid);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/v1/buildings",
            new { name = "Denied", address = "Synthetic", contact = "Office", status = "Active" })).StatusCode);
    }

    [Fact]
    public async Task PropertyInventoryOlderUnitUpdatesPreserveMetadataAndOwnershipBlocksCommonConversion()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}/units";
        var created = await LifecycleBody(await manager.PostAsJsonAsync(path,
            PropertyUnit(factory.FloorId, "Owned store", "Storage", 0)));
        var id = created.GetProperty("id").GetGuid();
        var updated = await LifecycleBody(await manager.PutAsJsonAsync($"{path}/{id}", new
        {
            floorId = factory.FloorId,
            number = "Renamed store",
            area = 30,
            x = 800,
            y = 300,
            width = 90,
            height = 80
        }));
        Assert.Equal("Storage", updated.GetProperty("type").GetString());
        Assert.Equal(0, updated.GetProperty("rooms").GetInt32());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        db.Ownerships.Add(new UnitOwnership
        {
            UnitId = id,
            PersonId = await db.Accounts.Where(a => a.Id == factory.ResidentId)
                .Select(a => a.PersonId).SingleAsync(),
            From = new DateOnly(2026, 1, 1)
        });
        await db.SaveChangesAsync();
        var denied = await manager.PutAsJsonAsync($"{path}/{id}",
            PropertyUnit(factory.FloorId, "Changed", null, null, common: true));
        Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        Assert.Equal("unit_in_use", (await denied.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.False(await db.Units.Where(u => u.Id == id).Select(u => u.IsCommonSpace).SingleAsync());
    }

    [Fact]
    public async Task PropertyInventoryDatabaseChecksRejectInvalidDirectSql()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Units SET [Type] = 4 WHERE Id = {factory.UnitId}"));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Units SET Rooms = -1 WHERE Id = {factory.UnitId}"));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Buildings SET Status = N' ' WHERE Id = {factory.BuildingId}"));
        foreach (var status in new[] { "Under refurbishment", "active", "Active ", "Active  ", "Inactive " })
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE Buildings SET Status = {status} WHERE Id = {factory.BuildingId}"));
    }

    private static object PropertyUnit(Guid floorId, string number, string? type, int? rooms, bool common = false) =>
        new { floorId, number, type, rooms, area = 42.5m, x = 800, y = 300, width = 90, height = 80, isCommonSpace = common };
}
