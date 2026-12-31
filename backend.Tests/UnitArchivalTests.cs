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
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnitArchivalAndNewWorkSerializeWithoutCreatingWorkOnRemovedUnit(bool floorBatch)
    {
        var unit = await IntegrityUnitAsync();
        using var remover = factory.Client(ApiFactory.ManagerOid);
        using var creator = factory.Client(ApiFactory.ManagerOid);
        var removal = floorBatch
            ? remover.PutAsJsonAsync($"/api/v1/buildings/{unit.BuildingId}/floors/{unit.FloorId}/layout",
                new { removedUnits = new[] { new { id = unit.Id, version = unit.Version } } })
            : remover.SendAsync(new HttpRequestMessage(HttpMethod.Delete,
                $"/api/v1/buildings/{unit.BuildingId}/units/{unit.Id}")
            { Content = JsonContent.Create(new { version = unit.Version }) });
        var creation = creator.PostAsJsonAsync("/api/v1/work-orders",
            new { unitId = unit.Id, title = "Concurrent work", description = "Synthetic removal race" });
        var responses = await Task.WhenAll(removal, creation);
        using var removedResponse = responses[0];
        using var createdResponse = responses[1];
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var persisted = await db.Units.AsNoTracking().SingleAsync(u => u.Id == unit.Id);
        if (persisted.DeletedAt is not null)
        {
            Assert.Equal(floorBatch ? HttpStatusCode.OK : HttpStatusCode.NoContent, removedResponse.StatusCode);
            Assert.Equal("unit_archived", (await ReadProblemAsync(createdResponse, HttpStatusCode.Conflict))
                .GetProperty("title").GetString());
            Assert.False(await db.WorkOrders.AnyAsync(w => w.UnitId == unit.Id));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
            Assert.Equal("unit_in_use", (await ReadProblemAsync(removedResponse, HttpStatusCode.Conflict))
                .GetProperty("title").GetString());
            Assert.Single(await db.WorkOrders.Where(w => w.UnitId == unit.Id).ToListAsync());
        }
    }

    [Fact]
    public async Task M306SchedulerEndsNaturallyExpiredLeaseAfterUnitArchival()
    {
        var unit = await IntegrityUnitAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var lease = new Lease
        {
            UnitId = unit.Id,
            HouseholdId = factory.HouseholdId,
            From = today.AddMonths(-1),
            Until = today
        };
        var run = new BillingRun
        {
            BuildingId = unit.BuildingId,
            From = lease.From,
            Until = lease.Until,
            DueDate = today,
            IssuedAt = now
        };
        db.AddRange(lease, run, new Statement { BillingRunId = run.Id, UnitId = unit.Id, HouseholdId = lease.HouseholdId });
        await db.SaveChangesAsync();
        using var archived = await manager.PutAsJsonAsync($"/api/v1/buildings/{unit.BuildingId}/floors/{unit.FloorId}/layout",
            new { removedUnits = new[] { new { id = unit.Id, version = unit.Version } } });
        archived.EnsureSuccessStatusCode();
        Assert.Null(lease.EndedAt);

        var services = scope.ServiceProvider;
        var scheduler = new ScheduledOperations(db, new WorkOrderClock(now),
            services.GetRequiredService<ReadCache>(), services.GetRequiredService<AuditFailureWriter>());
        db.ChangeTracker.Clear();
        await scheduler.RunAsync(default);
        db.ChangeTracker.Clear();
        await scheduler.RunAsync(default);
        Assert.Equal(now, await db.Leases.Where(l => l.Id == lease.Id).Select(l => l.EndedAt).SingleAsync());
        Assert.NotNull(await db.Units.Where(u => u.Id == unit.Id).Select(u => u.DeletedAt).SingleAsync());
        Assert.Single(await db.Audit.Where(a => a.ResourceId == lease.Id && a.Action == "lease.ended" && a.Outcome == "Success").ToListAsync());
        Assert.False(await db.Notifications.AnyAsync(n => n.ResourceId == lease.Id && n.Kind == "lease.expiring"));
    }

    [Fact]
    public async Task UnitArchivalPreservesHistoryRejectsNewAssignmentsAndRestoresOriginalIdentity()
    {
        var unit = await IntegrityUnitAsync();
        using var writer = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var lease = new Lease
        {
            UnitId = unit.Id,
            HouseholdId = factory.HouseholdId,
            From = today.AddMonths(-2),
            Until = today.AddMonths(-1),
            MonthlyRent = 825
        };
        var run = new BillingRun
        {
            BuildingId = unit.BuildingId,
            From = lease.From,
            Until = lease.Until,
            DueDate = today,
            IssuedAt = DateTimeOffset.UtcNow
        };
        var statement = new Statement { BillingRunId = run.Id, UnitId = unit.Id, HouseholdId = lease.HouseholdId, Total = 825 };
        var work = new WorkOrder
        {
            BuildingId = unit.BuildingId,
            UnitId = unit.Id,
            ReportedBy = factory.ResidentId,
            Title = "Retained repair",
            Description = "Synthetic history",
            Status = WorkStatus.Closed,
            CreatedAt = DateTimeOffset.UtcNow.AddMonths(-1),
            DueAt = DateTimeOffset.UtcNow
        };
        db.AddRange(lease, run, statement, work,
            new Occupancy { LeaseId = lease.Id, From = lease.From, Until = lease.Until },
            new LeaseDraft
            {
                UnitId = unit.Id,
                HouseholdId = factory.HouseholdId,
                From = today,
                Until = today.AddMonths(1),
                CancelledAt = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();
        var path = $"/api/v1/buildings/{unit.BuildingId}";
        var url = $"{path}/floors/{unit.FloorId}/layout";
        (await writer.PutAsJsonAsync(url, new { removedUnits = new[] { new { id = unit.Id, version = unit.Version } } }))
            .EnsureSuccessStatusCode();
        db.ChangeTracker.Clear();
        var archived = await db.Units.SingleAsync(u => u.Id == unit.Id);
        Assert.NotNull(archived.DeletedAt);
        var active = await writer.GetFromJsonAsync<JsonElement>(path + "/units?pageSize=100");
        Assert.DoesNotContain(active.GetProperty("items").EnumerateArray(), u => u.GetProperty("id").GetGuid() == unit.Id);
        var inventory = await writer.GetFromJsonAsync<JsonElement>(path + "/units?includeArchived=true&pageSize=100");
        Assert.Contains(inventory.GetProperty("items").EnumerateArray(), u => u.GetProperty("id").GetGuid() == unit.Id &&
            u.GetProperty("deletedAt").ValueKind == JsonValueKind.String);
        var history = await writer.GetFromJsonAsync<JsonElement>($"/api/v1/units/{unit.Id}/leases");
        Assert.Contains(history.GetProperty("items").EnumerateArray(), l => l.GetProperty("id").GetGuid() == lease.Id);
        var detail = await writer.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders/{work.Id}");
        Assert.True(detail.GetProperty("unitArchived").GetBoolean());
        var blocked = new[]
        {
            await writer.PostAsJsonAsync("/api/v1/work-orders", new { unitId = unit.Id, title = "Denied", description = "Archived unit" }),
            await writer.PutAsJsonAsync($"/api/v1/work-orders/{work.Id}/assignment", new { technicianId = factory.TechnicianId, version = work.Version }),
            await writer.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions", new { status = "Triaged", version = work.Version }),
            await writer.PostAsJsonAsync($"/api/v1/units/{unit.Id}/leases",
                new { householdId = factory.HouseholdId, from = today, until = today.AddMonths(1), monthlyRent = 825 }),
        };
        foreach (var response in blocked)
            Assert.Equal("unit_archived", (await ReadProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        var restoredResponse = await writer.PutAsJsonAsync(url, new
        {
            restoredUnits = new[]
        {
            new { id = unit.Id, layout = new { x = 5000, y = 0, width = 90, height = 80, version = archived.Version } }
        }
        });
        restoredResponse.EnsureSuccessStatusCode();
        db.ChangeTracker.Clear();
        Assert.Null((await db.Units.SingleAsync(u => u.Id == unit.Id)).DeletedAt);
        Assert.Equal(lease.Id, (await db.Leases.SingleAsync(l => l.UnitId == unit.Id)).Id);
        Assert.Equal(statement.Id, (await db.Statements.SingleAsync(s => s.UnitId == unit.Id)).Id);
        Assert.Equal(WorkStatus.Closed, (await db.WorkOrders.SingleAsync(w => w.Id == work.Id)).Status);
        Assert.NotNull((await db.LeaseDrafts.SingleAsync(d => d.UnitId == unit.Id)).CancelledAt);
        Assert.Equal(HttpStatusCode.Created, (await writer.PostAsJsonAsync("/api/v1/work-orders",
            new { unitId = unit.Id, title = "Restored", description = "New work is now allowed" })).StatusCode);
    }

    [Theory]
    [InlineData("lease")]
    [InlineData("draft")]
    [InlineData("work")]
    [InlineData("ownership")]
    [InlineData("meter")]
    [InlineData("unbilled")]
    public async Task UnitArchivalBlocksActiveRecordsAndUnbilledHistoryWithoutChangingUnit(string blocker)
    {
        var unit = await IntegrityUnitAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        switch (blocker)
        {
            case "lease":
            case "unbilled":
                db.Leases.Add(new Lease
                {
                    UnitId = unit.Id,
                    HouseholdId = factory.HouseholdId,
                    From = today.AddMonths(-2),
                    Until = blocker == "lease" ? today.AddMonths(1) : today.AddMonths(-1),
                    MonthlyRent = 825
                });
                break;
            case "draft":
                db.LeaseDrafts.Add(new LeaseDraft
                {
                    UnitId = unit.Id,
                    HouseholdId = factory.HouseholdId,
                    From = today,
                    Until = today.AddMonths(1),
                    MonthlyRent = 825
                });
                break;
            case "work":
                db.WorkOrders.Add(new WorkOrder
                {
                    UnitId = unit.Id,
                    BuildingId = unit.BuildingId,
                    ReportedBy = factory.ResidentId,
                    Title = "Unclosed work",
                    Status = WorkStatus.Resolved,
                    CreatedAt = DateTimeOffset.UtcNow,
                    DueAt = DateTimeOffset.UtcNow
                });
                break;
            case "ownership":
                db.Ownerships.Add(new UnitOwnership
                {
                    UnitId = unit.Id,
                    PersonId = await db.Accounts
                    .Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync(),
                    From = today
                });
                break;
            case "meter":
                db.Meters.Add(new Meter { BuildingId = unit.BuildingId, UnitId = unit.Id, SerialNumber = "Archive blocker", Utility = "Water" });
                break;
        }
        await db.SaveChangesAsync();
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var response = await writer.SendAsync(new HttpRequestMessage(HttpMethod.Delete,
            $"/api/v1/buildings/{unit.BuildingId}/units/{unit.Id}")
        { Content = JsonContent.Create(new { version = unit.Version }) });
        Assert.Equal(blocker == "unbilled" ? "unit_unbilled" : "unit_in_use",
            (await ReadProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        Assert.Null((await db.Units.AsNoTracking().SingleAsync(u => u.Id == unit.Id)).DeletedAt);
    }

    [Fact]
    public async Task UnitArchivalRestorationRejectsStaleDuplicateWrongScopeAndOverlappingRequestsAtomically()
    {
        var unit = await IntegrityUnitAsync();
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{unit.BuildingId}";
        var url = $"{path}/floors/{unit.FloorId}/layout";
        (await writer.PutAsJsonAsync(url, new { removedUnits = new[] { new { id = unit.Id, version = unit.Version } } }))
            .EnsureSuccessStatusCode();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var archived = await db.Units.AsNoTracking().SingleAsync(u => u.Id == unit.Id);
        var move = new { id = unit.Id, layout = new { x = 5000, y = 0, width = 90, height = 80, version = archived.Version } };
        Assert.Equal(HttpStatusCode.BadRequest, (await writer.PutAsJsonAsync(url,
            new { restoredUnits = new[] { move, move } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await writer.PutAsJsonAsync(url, new
        {
            restoredUnits = new[]
        { new { id = unit.Id, layout = new { x = 5000, y = 0, width = 90, height = 80, version = unit.Version } } }
        })).StatusCode);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PutAsJsonAsync(url, new { restoredUnits = new[] { move } })).StatusCode);
        await AssertLayoutOverlap(await writer.PutAsJsonAsync(url, new
        {
            restoredUnits = new[] { move },
            newFeatures = new[] { new { id = Guid.NewGuid(), feature = LayoutFeatureBody(unit.FloorId, "Wall", 5000) } }
        }));
        Assert.NotNull((await db.Units.AsNoTracking().SingleAsync(u => u.Id == unit.Id)).DeletedAt);
        Assert.False(await db.Audit.AnyAsync(a => a.ResourceId == unit.Id && a.Action == "unit.restored"));
        (await writer.PutAsJsonAsync(url, new { restoredUnits = new[] { move } })).EnsureSuccessStatusCode();
        Assert.Equal("unit_not_archived", (await ReadProblemAsync(
            await writer.PutAsJsonAsync(url, new { restoredUnits = new[] { move } }), HttpStatusCode.Conflict)).GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("Stairwell")]
    [InlineData("Elevator")]
    public async Task FixedLayoutSizeRejectsResizingButAllowsMovingAndRotating(string kind)
    {
        using var writer = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}/layout-features";
        var invalid = await writer.PostAsJsonAsync(path, LayoutFeatureBody(factory.FloorId, kind, 5000, width: 52, height: 60));
        Assert.Equal("layout_fixed_size", (await ReadProblemAsync(invalid, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());
        var feature = await LifecycleBody(await writer.PostAsJsonAsync(path, LayoutFeatureBody(factory.FloorId, kind, 5000)));
        var id = feature.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await writer.PutAsJsonAsync(path + "/" + id,
            LayoutFeatureBody(factory.FloorId, kind, 5010, width: 95, version: feature.GetProperty("version").GetString()))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await writer.PutAsJsonAsync(path + "/" + id, new
        {
            floorId = factory.FloorId,
            kind,
            label = "Fixed core",
            x = 5010,
            y = 0,
            width = 90,
            height = 80,
            quarterTurns = 1,
            version = feature.GetProperty("version").GetString()
        })).StatusCode);
    }
}
