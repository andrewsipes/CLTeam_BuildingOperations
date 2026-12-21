using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FloorLayoutRectanglesPersistAndEditsRefreshGeometryWithoutChangingStatus(bool common)
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        (await manager.GetAsync(path + "/map")).EnsureSuccessStatusCode();
        var sourceFloor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors",
            new { number = 41, name = "Initial layout floor" }));
        var created = await LifecycleBody(await manager.PostAsJsonAsync(path + "/units", new
        {
            floorId = sourceFloor.GetProperty("id").GetGuid(),
            number = "Layout shape",
            area = 42.5m,
            x = 12.125m,
            y = 31.0625m,
            width = 87.5m,
            height = 68.25m,
            isCommonSpace = common
        }));
        var id = created.GetProperty("id").GetGuid();
        var before = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        var initial = Assert.Single(before.GetProperty("units").EnumerateArray(),
            u => u.GetProperty("id").GetGuid() == id);
        Assert.Equal(12.125m, initial.GetProperty("x").GetDecimal());
        Assert.Equal(31.0625m, initial.GetProperty("y").GetDecimal());
        Assert.Equal(87.5m, initial.GetProperty("width").GetDecimal());
        Assert.Equal(68.25m, initial.GetProperty("height").GetDecimal());
        var status = Assert.Single(before.GetProperty("unitStatuses").EnumerateArray(),
            s => s.GetProperty("unitId").GetGuid() == id).GetRawText();
        var floor = await LifecycleBody(await manager.PostAsJsonAsync(path + "/floors",
            new { number = 42, name = "Stored layout floor" }));
        var floorId = floor.GetProperty("id").GetGuid();
        (await manager.GetAsync(path + "/map")).EnsureSuccessStatusCode();
        (await manager.PutAsJsonAsync($"{path}/units/{id}", new
        {
            floorId,
            number = "Layout shape",
            area = 42.5m,
            x = 0m,
            y = 105.75m,
            width = 120.125m,
            height = 90.0625m,
            isCommonSpace = common
        })).EnsureSuccessStatusCode();
        var after = await manager.GetFromJsonAsync<JsonElement>(path + "/map");
        var changed = Assert.Single(after.GetProperty("units").EnumerateArray(),
            u => u.GetProperty("id").GetGuid() == id);
        Assert.Equal(floorId, changed.GetProperty("floorId").GetGuid());
        Assert.Equal(common, changed.GetProperty("isCommonSpace").GetBoolean());
        Assert.Equal(0m, changed.GetProperty("x").GetDecimal());
        Assert.Equal(105.75m, changed.GetProperty("y").GetDecimal());
        Assert.Equal(120.125m, changed.GetProperty("width").GetDecimal());
        Assert.Equal(90.0625m, changed.GetProperty("height").GetDecimal());
        Assert.Equal(status, Assert.Single(after.GetProperty("unitStatuses").EnumerateArray(),
            s => s.GetProperty("unitId").GetGuid() == id).GetRawText());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var stored = await db.Units.AsNoTracking().SingleAsync(u => u.Id == id);
        Assert.Equal(floorId, stored.FloorId);
        Assert.Equal((0m, 105.75m, 120.125m, 90.0625m),
            (stored.X, stored.Y, stored.Width, stored.Height));
    }
}
