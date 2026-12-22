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
    [Theory]
    [InlineData(null, null, false, -10, 10, false)]
    [InlineData(0, null, false, -10, 10, true)]
    [InlineData(-5, 1, false, -10, 10, true)]
    [InlineData(-5, 0, false, -10, 10, false)]
    [InlineData(1, null, false, -10, 10, false)]
    [InlineData(-5, -1, false, -10, 10, false)]
    [InlineData(-5, null, true, -10, 10, false)]
    [InlineData(-5, null, false, -10, 0, false)]
    public async Task UnitStatusOccupancyUsesActualMoveInAndExclusiveUtcDateBounds(
        int? from, int? until, bool cancelled, int leaseFrom, int leaseUntil, bool expected)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        lease.From = today.AddDays(leaseFrom);
        lease.Until = today.AddDays(leaseUntil);
        lease.Cancelled = cancelled;
        if (from is { } start)
            db.Occupancies.Add(new Occupancy
            {
                LeaseId = lease.Id,
                From = today.AddDays(start),
                Until = until is { } end ? today.AddDays(end) : null
            });
        await db.SaveChangesAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var map = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/map");
        Assert.Equal(expected, map.GetProperty("occupiedUnitIds").EnumerateArray().Any(id => id.GetGuid() == factory.UnitId));
        Assert.Equal(expected ? "Occupied" : "Vacant", Status(map, factory.UnitId).GetProperty("occupancy").GetString());
    }

    [Theory]
    [InlineData(WorkStatus.Submitted, "OpenIssue")]
    [InlineData(WorkStatus.Triaged, "OpenIssue")]
    [InlineData(WorkStatus.Assigned, "OpenIssue")]
    [InlineData(WorkStatus.InProgress, "UnderMaintenance")]
    [InlineData(WorkStatus.OnHold, "OpenIssue")]
    [InlineData(WorkStatus.Resolved, "Normal")]
    [InlineData(WorkStatus.Closed, "Normal")]
    [InlineData(WorkStatus.Cancelled, "Normal")]
    public async Task UnitStatusClassifiesEveryWorkOrderState(WorkStatus state, string expected)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        (await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId)).Status = state;
        await db.SaveChangesAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var map = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/map");
        Assert.Equal(expected, Status(map, factory.UnitId).GetProperty("operationalState").GetString());
        Assert.Equal(expected != "Normal", map.GetProperty("openWorkOrderUnitIds").EnumerateArray().Any(id => id.GetGuid() == factory.UnitId));
    }

    [Fact]
    public async Task UnitStatusPriorityClearingAndReopeningRecalculateWithoutChangingOccupancy()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}/units/{factory.UnitId}/availability";
        var initial = await manager.GetFromJsonAsync<JsonElement>(path);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.InProgress;
        var other = new WorkOrder
        {
            BuildingId = factory.BuildingId,
            UnitId = factory.UnitId,
            ReportedBy = factory.ResidentId,
            Title = "Second synthetic repair",
            Description = "Synthetic",
            Status = WorkStatus.OnHold
        };
        db.WorkOrders.Add(other);
        await db.SaveChangesAsync();
        await AssertState("UnderMaintenance");
        var saved = await LifecycleBody(await manager.PutAsJsonAsync(path, new
        { isUnavailable = true, reason = " Temporary refurbishment ", version = initial.GetProperty("version").GetString() }));
        Assert.Equal("Temporary refurbishment", saved.GetProperty("reason").GetString());
        await AssertState("Unavailable");
        var cleared = await LifecycleBody(await manager.PutAsJsonAsync(path, new
        { isUnavailable = false, reason = (string?)null, version = saved.GetProperty("version").GetString() }));
        Assert.False(cleared.GetProperty("isUnavailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("reason").ValueKind);
        await AssertState("UnderMaintenance");
        work.Status = WorkStatus.Resolved;
        await db.SaveChangesAsync();
        await AssertState("OpenIssue");
        other.Status = WorkStatus.Cancelled;
        await db.SaveChangesAsync();
        await AssertState("Normal");
        work.Status = WorkStatus.InProgress;
        await db.SaveChangesAsync();
        await AssertState("UnderMaintenance");
        Assert.All(await db.Audit.Where(a => a.ResourceId == factory.UnitId &&
            a.Action == "unit.availability_updated").ToListAsync(), a =>
        {
            Assert.DoesNotContain("refurbishment", a.ChangesJson);
            Assert.Contains("[redacted]", a.ChangesJson);
        });

        async Task AssertState(string state)
        {
            var map = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/map");
            Assert.Equal(state, Status(map, factory.UnitId).GetProperty("operationalState").GetString());
            Assert.Equal("Vacant", Status(map, factory.UnitId).GetProperty("occupancy").GetString());
        }
    }

    [Fact]
    public async Task UnitAvailabilityRejectsInvalidInputAndStaleOrReplayedWrites()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}/units/{factory.UnitId}/availability";
        var original = await manager.GetFromJsonAsync<JsonElement>(path);
        var version = original.GetProperty("version").GetString();
        foreach (var reason in new string?[] { null, "", " \t\r\n " })
            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                (await manager.PutAsJsonAsync(path, new { isUnavailable = true, reason, version })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await manager.PutAsJsonAsync(path, new { isUnavailable = false, reason = "Not cleared", version })).StatusCode);
        foreach (var request in new object[] {
            new { isUnavailable = true, reason = new string('x', 501), version },
            new { reason = "Missing choice", version },
            new { isUnavailable = true, reason = "Missing version" },
            new { isUnavailable = true, reason = "Short version", version = "AA==" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await manager.PutAsJsonAsync(path, request)).StatusCode);
        var requestBody = new { isUnavailable = true, reason = new string('x', 500), version };
        var results = await Task.WhenAll(manager.PutAsJsonAsync(path, requestBody), manager.PutAsJsonAsync(path, requestBody));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        foreach (var result in results) result.Dispose();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, requestBody)).StatusCode);
        var current = await manager.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(new string('x', 500), current.GetProperty("reason").GetString());
        Assert.NotEqual(version, current.GetProperty("version").GetString());
    }

    [Fact]
    public async Task UnitStatusPreservesRoleScopeCommonAreasAndPrivateReasonsAcrossWarmCache()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        (await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId)).TechnicianId = factory.TechnicianId;
        await db.SaveChangesAsync();
        var building = $"/api/v1/buildings/{factory.BuildingId}";
        var path = $"{building}/units/{factory.UnitId}/availability";
        var value = await manager.GetFromJsonAsync<JsonElement>(path);
        (await manager.PutAsJsonAsync(path, new
        {
            isUnavailable = true,
            reason = "Private synthetic reason",
            version = value.GetProperty("version").GetString()
        })).EnsureSuccessStatusCode();
        var common = await LifecycleBody(await manager.PostAsJsonAsync(building + "/units",
            PropertyUnit(factory.FloorId, "Shared synthetic space", null, null, true)));
        var commonId = common.GetProperty("id").GetGuid();
        var staffMap = await manager.GetFromJsonAsync<JsonElement>(building + "/map");
        Assert.Equal(JsonValueKind.Null, Status(staffMap, commonId).GetProperty("occupancy").ValueKind);
        Assert.DoesNotContain("Private synthetic reason", staffMap.GetRawText());
        Assert.DoesNotContain("unavailableReason", staffMap.GetRawText());
        var units = await manager.GetStringAsync(building + "/units");
        Assert.DoesNotContain("Private synthetic reason", units);
        Assert.DoesNotContain("unavailableReason", units);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(path)).StatusCode);
        foreach (var oid in new[] { ApiFactory.ResidentOid, ApiFactory.TechnicianOid, ApiFactory.OutsiderOid, ApiFactory.AdminOid })
        {
            using var caller = factory.Client(oid);
            Assert.Equal(HttpStatusCode.Forbidden, (await caller.PutAsJsonAsync(path, new
            { isUnavailable = false, version = value.GetProperty("version").GetString() })).StatusCode);
            if (oid == ApiFactory.AdminOid) continue;
            Assert.Equal(HttpStatusCode.Forbidden, (await caller.GetAsync(path)).StatusCode);
            if (oid == ApiFactory.OutsiderOid)
            {
                Assert.Equal(HttpStatusCode.NotFound, (await caller.GetAsync(building + "/map")).StatusCode);
                continue;
            }
            var map = await caller.GetFromJsonAsync<JsonElement>(building + "/map");
            Assert.Equal(JsonValueKind.Null, map.GetProperty("occupiedUnitIds").ValueKind);
            Assert.All(map.GetProperty("unitStatuses").EnumerateArray(), s =>
                Assert.Equal(JsonValueKind.Null, s.GetProperty("occupancy").ValueKind));
            Assert.Equal("Unavailable", Status(map, factory.UnitId).GetProperty("operationalState").GetString());
            Assert.DoesNotContain("Private synthetic reason", map.GetRawText());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(
            $"{building}/units/{Guid.NewGuid()}/availability")).StatusCode);
        var otherUnit = await db.Units.Where(u => u.BuildingId == factory.OtherBuildingId).Select(u => u.Id).FirstAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsJsonAsync($"{building}/units/{otherUnit}/availability",
            new { isUnavailable = true, reason = "Wrong building", version = value.GetProperty("version").GetString() })).StatusCode);
    }

    [Fact]
    public async Task UnitStatusRepairSignalsAreScopedToTheCallerRatherThanSharedGeometry()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.InProgress;
        work.ReportedBy = factory.TechnicianId;
        db.WorkOrders.Add(new WorkOrder
        {
            BuildingId = factory.BuildingId,
            UnitId = factory.UnitId,
            ReportedBy = factory.TechnicianId,
            TechnicianId = factory.TechnicianId,
            Title = "Completed assignment",
            Description = "Synthetic",
            Status = WorkStatus.Closed
        });
        await db.SaveChangesAsync();
        var path = $"/api/v1/buildings/{factory.BuildingId}/map";
        Assert.Equal("UnderMaintenance", Status(await manager.GetFromJsonAsync<JsonElement>(path), factory.UnitId)
            .GetProperty("operationalState").GetString());
        foreach (var client in new[] { resident, technician })
            Assert.Equal("Normal", Status(await client.GetFromJsonAsync<JsonElement>(path), factory.UnitId)
                .GetProperty("operationalState").GetString());
        work.TechnicianId = factory.TechnicianId;
        await db.SaveChangesAsync();
        Assert.Equal("UnderMaintenance", Status(await technician.GetFromJsonAsync<JsonElement>(path), factory.UnitId)
            .GetProperty("operationalState").GetString());
    }

    private static JsonElement Status(JsonElement map, Guid unitId) => Assert.Single(
        map.GetProperty("unitStatuses").EnumerateArray(), s => s.GetProperty("unitId").GetGuid() == unitId);
}
