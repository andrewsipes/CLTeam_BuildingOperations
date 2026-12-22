using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task OwnershipSupportsCoOwnersHistoryLocationAndVersionedOpenEndedUpdates()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        var coOwner = new Person
        {
            DisplayName = "Synthetic co-owner",
            BuildingId = factory.BuildingId,
            Email = "co-owner@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        db.People.Add(coOwner);
        await db.SaveChangesAsync();
        var path = $"/api/v1/units/{factory.UnitId}/owners";
        var from = new DateOnly(2020, 1, 1);
        var until = from.AddYears(1);
        var firstResponse = await manager.PostAsJsonAsync(path, new { personId = person, from });
        var first = await LifecycleBody(firstResponse);
        var firstPath = firstResponse.Headers.Location!.ToString();
        var retrieved = await manager.GetFromJsonAsync<JsonElement>(firstPath);
        Assert.Equal(person, retrieved.GetProperty("personId").GetGuid());
        Assert.Equal(first.GetProperty("version").GetString(), retrieved.GetProperty("version").GetString());
        var second = await LifecycleBody(await manager.PostAsJsonAsync(path, new { personId = coOwner.Id, from, until }));
        var secondPath = $"{path}/{second.GetProperty("id").GetGuid()}";
        var page = await manager.GetFromJsonAsync<JsonElement>($"{path}?pageSize=1");
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.Single(page.GetProperty("items").EnumerateArray());
        var next = await manager.GetFromJsonAsync<JsonElement>($"{path}?pageSize=1&page=2");
        Assert.NotEqual(page.GetProperty("items")[0].GetProperty("id").GetGuid(),
            next.GetProperty("items")[0].GetProperty("id").GetGuid());
        var dates = new { from, until = (DateOnly?)null, version = second.GetProperty("version").GetString() };
        var updated = await LifecycleBody(await manager.PutAsJsonAsync(secondPath, dates));
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("until").ValueKind);
        Assert.NotEqual(second.GetProperty("version").GetString(), updated.GetProperty("version").GetString());
        Assert.Equal("concurrent_change",
            (await ReadProblemAsync(await manager.PutAsJsonAsync(secondPath, dates), HttpStatusCode.Conflict))
                .GetProperty("title").GetString());
        var history = await manager.GetFromJsonAsync<JsonElement>(firstPath);
        Assert.Equal("2020-01-01", history.GetProperty("from").GetString());
        Assert.Equal(JsonValueKind.Null, history.GetProperty("until").ValueKind);
        Assert.Equal(2, await db.Ownerships.CountAsync(o => o.UnitId == factory.UnitId));
        Assert.Equal(2, await db.Audit.CountAsync(a => a.Action == "ownership.recorded"));
        Assert.Single(await db.Audit.Where(a => a.Action == "ownership.updated").ToListAsync());
    }

    [Fact]
    public async Task OwnershipRejectsMissingAndInvalidDatesWithoutWritingRecordsOrAuditSuccess()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        var path = $"/api/v1/units/{factory.UnitId}/owners";
        foreach (var json in new[] { $$"""{"personId":"{{person}}"}""", """{"from":"2026-01-01"}""" })
            await ReadProblemAsync(await manager.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json")),
                HttpStatusCode.BadRequest);
        foreach (var dates in new[] {
            new { from = "0001-01-01", until = (string?)null },
            new { from = "2026-01-02", until = (string?)"2026-01-02" },
            new { from = "2026-01-02", until = (string?)"2026-01-01" }
        })
            Assert.Equal("invalid_dates", (await ReadProblemAsync(await manager.PostAsJsonAsync(path,
                new { personId = person, dates.from, dates.until }), HttpStatusCode.UnprocessableEntity))
                .GetProperty("title").GetString());
        Assert.False(await db.Ownerships.AnyAsync(o => o.UnitId == factory.UnitId));
        Assert.False(await db.Audit.AnyAsync(a => a.Action == "ownership.recorded"));
        var owner = await LifecycleBody(await manager.PostAsJsonAsync(path, new { personId = person, from = "2026-01-01" }));
        var ownerPath = $"{path}/{owner.GetProperty("id").GetGuid()}";
        var version = owner.GetProperty("version").GetString();
        await ReadProblemAsync(await manager.PutAsJsonAsync(ownerPath, new { until = "2026-02-01", version }), HttpStatusCode.BadRequest);
        Assert.Equal("invalid_dates", (await ReadProblemAsync(await manager.PutAsJsonAsync(ownerPath,
            new { from = "2026-01-01", until = "2025-12-31", version }), HttpStatusCode.UnprocessableEntity))
            .GetProperty("title").GetString());
        var unchanged = await manager.GetFromJsonAsync<JsonElement>(ownerPath);
        Assert.Equal(version, unchanged.GetProperty("version").GetString());
        Assert.False(await db.Audit.AnyAsync(a => a.Action == "ownership.updated"));
    }

    [Fact]
    public async Task OwnershipReadsAndWritesRespectBuildingPersonAndResidentScope()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        var coOwner = new Person
        {
            DisplayName = "Synthetic private co-owner",
            BuildingId = factory.BuildingId,
            Email = "private-co-owner@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        var otherPerson = new Person
        {
            DisplayName = "Synthetic other building",
            BuildingId = factory.OtherBuildingId,
            Email = "other-building@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        db.People.AddRange(coOwner, otherPerson);
        await db.SaveChangesAsync();
        var path = $"/api/v1/units/{factory.UnitId}/owners";
        var body = new { personId = person, from = "2026-01-01" };
        var own = await LifecycleBody(await manager.PostAsJsonAsync(path, body));
        var other = await LifecycleBody(await manager.PostAsJsonAsync(path, new { personId = coOwner.Id, body.from }));
        var ownPath = $"{path}/{own.GetProperty("id").GetGuid()}";
        var otherPath = $"{path}/{other.GetProperty("id").GetGuid()}";
        Assert.Equal(person, (await resident.GetFromJsonAsync<JsonElement>(ownPath)).GetProperty("personId").GetGuid());
        var visible = await resident.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(person, Assert.Single(visible.GetProperty("items").EnumerateArray()).GetProperty("personId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await resident.GetAsync(otherPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(
            $"/api/v1/units/{Guid.NewGuid()}/owners/{own.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync(path, new { personId = otherPerson.Id, body.from })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsJsonAsync(path, new { personId = Guid.NewGuid(), body.from })).StatusCode);
        foreach (var oid in new[] { ApiFactory.AdminOid, ApiFactory.TechnicianOid, ApiFactory.OutsiderOid, ApiFactory.ResidentOid })
        {
            using var denied = factory.Client(oid);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PostAsJsonAsync(path, body)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PutAsJsonAsync(ownPath,
                new { body.from, until = "2026-02-01", version = own.GetProperty("version").GetString() })).StatusCode);
            if (oid != ApiFactory.AdminOid && oid != ApiFactory.ResidentOid)
                Assert.Equal(HttpStatusCode.NotFound, (await denied.GetAsync(ownPath)).StatusCode);
        }
        using var admin = factory.Client(ApiFactory.AdminOid);
        (await admin.GetAsync(otherPath)).EnsureSuccessStatusCode();
        using var anonymous = factory.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(ownPath)).StatusCode);
    }

    [Fact]
    public async Task CurrentOwnershipWithoutALeaseGrantsOnlyTheOwnedUnitWhileDatesAndRoleStillApply()
    {
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var floor = await db.Floors.FirstAsync(f => f.BuildingId == factory.BuildingId);
        var units = Enumerable.Range(1, 4).Select(n => new Unit
        {
            FloorId = floor.Id,
            BuildingId = floor.BuildingId,
            Number = $"Owner-only-{n}",
            Area = 50
        }).ToArray();
        db.Units.AddRange(units);
        db.Ownerships.AddRange(
            new UnitOwnership { UnitId = units[0].Id, PersonId = person, From = today },
            new UnitOwnership { UnitId = units[1].Id, PersonId = person, From = today.AddMonths(-1), Until = today },
            new UnitOwnership { UnitId = units[2].Id, PersonId = person, From = today.AddDays(1) });
        var otherUnit = await db.Units.FirstAsync(u => u.BuildingId == factory.OtherBuildingId);
        db.Ownerships.Add(new UnitOwnership { UnitId = otherUnit.Id, PersonId = person, From = today });
        await db.SaveChangesAsync();
        var choices = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/maintenance-units");
        var visible = choices.GetProperty("items").EnumerateArray().Select(u => u.GetProperty("id").GetGuid()).ToArray();
        Assert.Contains(factory.UnitId, visible);
        Assert.Contains(units[0].Id, visible);
        Assert.DoesNotContain(units[1].Id, visible);
        Assert.DoesNotContain(units[2].Id, visible);
        Assert.DoesNotContain(units[3].Id, visible);
        var otherChoices = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.OtherBuildingId}/maintenance-units");
        Assert.Empty(otherChoices.GetProperty("items").EnumerateArray());
    }
}
