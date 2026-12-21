using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    private static object FloorMove(JsonElement unit, decimal x, decimal y = 0) =>
        new
        {
            id = unit.GetProperty("id").GetGuid(),
            layout = new
            {
                x,
                y,
                width = 20,
                height = 20,
                version = unit.GetProperty("version").GetString()
            }
        };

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
    [InlineData("removedUnits")]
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

    [Theory]
    [InlineData(Role.BuildingManager)]
    [InlineData(Role.Administrator)]
    public async Task FloorDraftDeletesUnusedUnitAndReusesItsSpaceAtomically(Role role)
    {
        using var writer = factory.Client(role == Role.Administrator ? ApiFactory.AdminOid : ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Delete unit draft" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var first = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Remove", 0)));
        var second = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Keep", 40)));
        await writer.GetAsync(path + "/map");
        var response = await writer.PutAsJsonAsync($"{path}/floors/{floorId}/layout", new
        {
            units = new[] { FloorMove(second, 0) },
            removedUnits = new[] { new { id = first.GetProperty("id").GetGuid(), version = first.GetProperty("version").GetString() } }
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var current = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.DoesNotContain(current.GetProperty("units").EnumerateArray(), u => u.GetProperty("id").GetGuid() == first.GetProperty("id").GetGuid());
        Assert.Equal(0m, current.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetGuid() ==
            second.GetProperty("id").GetGuid()).GetProperty("x").GetDecimal());
    }

    [Fact]
    public async Task FloorDraftUnitDeletionRejectsHistoryWrongScopeDuplicateAndStaleVersionsWithoutPartialWrites()
    {
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        var floor = await LifecycleBody(await writer.PostAsJsonAsync(path + "/floors", new { number = 82, name = "Delete guard draft" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var unit = await LifecycleBody(await writer.PostAsJsonAsync(path + "/units", LayoutUnit(floorId, "Remove", 0)));
        var removal = new { id = unit.GetProperty("id").GetGuid(), version = unit.GetProperty("version").GetString() };
        var url = $"{path}/floors/{floorId}/layout";
        Assert.Equal(HttpStatusCode.BadRequest, (await writer.PutAsJsonAsync(url,
            new { units = new[] { FloorMove(unit, 100) }, removedUnits = new[] { removal } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await writer.PutAsJsonAsync($"{path}/floors/{factory.FloorId}/layout",
            new { removedUnits = new[] { removal } })).StatusCode);
        (await writer.PutAsJsonAsync($"{path}/units/{removal.id}/layout",
            new { x = 20, y = 0, width = 20, height = 20, version = removal.version })).EnsureSuccessStatusCode();
        var before = await writer.GetFromJsonAsync<JsonElement>(path + "/map");
        var stale = await writer.PutAsJsonAsync(url, new
        {
            removedUnits = new[] { removal },
            newFeatures = new[] { new { id = Guid.NewGuid(), feature = LayoutFeatureBody(floorId, "Wall", 100) } }
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(before.GetRawText(), (await writer.GetFromJsonAsync<JsonElement>(path + "/map")).GetRawText());
        var protectedUnit = before.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetGuid() == factory.UnitId);
        var response = await writer.PutAsJsonAsync($"{path}/floors/{protectedUnit.GetProperty("floorId").GetGuid()}/layout", new
        {
            removedUnits = new[] { new { id = factory.UnitId, version = protectedUnit.GetProperty("version").GetString() } },
            newFeatures = new[] { new { id = Guid.NewGuid(), feature = LayoutFeatureBody(
                protectedUnit.GetProperty("floorId").GetGuid(), "Wall", 5000) } }
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("unit_in_use", problem.GetProperty("title").GetString());
        Assert.Equal(response.Headers.GetValues("X-Correlation-ID").Single(), problem.GetProperty("traceId").GetString());
        Assert.Equal(before.GetRawText(), (await writer.GetFromJsonAsync<JsonElement>(path + "/map")).GetRawText());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FloorDraftAndInventoryDeletionWaitForLeaseHistoryAndRecheckAfterCommit(bool floorBatch)
    {
        var unit = await IntegrityUnitAsync();
        using var writer = factory.Client(ApiFactory.ManagerOid);
        await using var holderScope = factory.Services.CreateAsyncScope();
        await using var observerScope = factory.Services.CreateAsyncScope();
        var holderDb = holderScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var observer = observerScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = timeout.Token;
        await using var tx = await holderDb.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(holderDb, unit.Id, ct);
        var holder = await holderDb.Database.SqlQuery<short>($"SELECT @@SPID AS [Value]").SingleAsync(ct);
        var path = $"/api/v1/buildings/{unit.BuildingId}";
        var waiter = floorBatch
            ? writer.PutAsJsonAsync($"{path}/floors/{unit.FloorId}/layout",
                new { removedUnits = new[] { new { id = unit.Id, version = unit.Version } } }, ct)
            : writer.SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"{path}/units/{unit.Id}")
            { Content = JsonContent.Create(new { version = unit.Version }) }, ct);
        try
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(10));
            while (!waiter.IsCompleted && !wait.IsCancellationRequested)
            {
                var blocked = await observer.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests AS r
                    CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) AS s
                    WHERE r.blocking_session_id = {holder}
                      AND s.text LIKE N'%UPDLOCK, HOLDLOCK, INDEX(%PK_Units%'
                    """).SingleAsync(ct);
                if (blocked == 1) break;
                await Task.Delay(25, ct);
            }
            Assert.False(wait.IsCancellationRequested || waiter.IsCompleted,
                "Deletion must wait on the shared unit guard before checking history.");
            holderDb.LeaseDrafts.Add(new LeaseDraft
            {
                UnitId = unit.Id,
                HouseholdId = factory.HouseholdId,
                From = new DateOnly(2035, 1, 1),
                Until = new DateOnly(2035, 1, 6),
                MonthlyRent = 825m
            });
            await holderDb.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally
        {
            await tx.DisposeAsync();
        }
        using var response = await waiter;
        var problem = await ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("unit_in_use", problem.GetProperty("title").GetString());
        Assert.True(await observer.Units.AnyAsync(u => u.Id == unit.Id, ct));
        Assert.False(await observer.Audit.AnyAsync(a => a.ResourceId == unit.Id && a.Action == "unit.deleted", ct));
    }
}
