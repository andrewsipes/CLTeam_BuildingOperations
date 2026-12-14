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
    [Fact]
    public async Task ExistingResidentCanJoinANewBuildingWithoutCreatingADuplicateIdentity()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.OutsiderOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var personId = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        (await admin.PostAsJsonAsync($"/api/v1/accounts/{factory.ResidentId}/roles",
            new { role = "Resident", buildingId = factory.OtherBuildingId })).EnsureSuccessStatusCode();
        var people = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.OtherBuildingId}/people");
        Assert.Contains(people.GetProperty("items").EnumerateArray(), p => p.GetProperty("id").GetGuid() == personId);
        var household = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/households",
            new { buildingId = factory.OtherBuildingId, name = "Returning resident household" }));
        var householdId = household.GetProperty("id").GetGuid();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        (await manager.PostAsJsonAsync($"/api/v1/households/{householdId}/members",
            new { personId, from = today })).EnsureSuccessStatusCode();
        var floorId = await db.Floors.Where(f => f.BuildingId == factory.OtherBuildingId).Select(f => f.Id).FirstAsync();
        var unit = await LifecycleBody(await admin.PostAsJsonAsync($"/api/v1/buildings/{factory.OtherBuildingId}/units",
            new { floorId, number = "Returning", area = 70, x = 0, y = 0, width = 90, height = 80, isCommonSpace = false }));
        var unitId = unit.GetProperty("id").GetGuid();
        (await manager.PostAsJsonAsync($"/api/v1/units/{unitId}/leases",
            new { householdId, from = today, until = today.AddMonths(1), monthlyRent = 900 })).EnsureSuccessStatusCode();
        var choices = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.OtherBuildingId}/maintenance-units");
        Assert.Equal(unitId, Assert.Single(choices.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(1, await db.Accounts.CountAsync(a => a.PersonId == personId));
        using var tech = factory.Client(ApiFactory.TechnicianOid);
        Assert.Empty((await tech.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/maintenance-units"))
            .GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task OnlyUnusedPropertyRecordsCanBeRemovedAndDeletesCheckVersions()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var building = await LifecycleBody(await admin.PostAsJsonAsync("/api/v1/buildings", new { name = "Temporary property", address = "Synthetic" }));
        var buildingId = building.GetProperty("id").GetGuid();
        var floor = await LifecycleBody(await admin.PostAsJsonAsync($"/api/v1/buildings/{buildingId}/floors", new { number = 1, name = "Empty floor" }));
        var floorId = floor.GetProperty("id").GetGuid();
        var path = $"/api/v1/buildings/{buildingId}";
        Assert.Equal(HttpStatusCode.Forbidden, (await LifecycleDelete(manager, path, building)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(admin, path, building)).StatusCode);
        var unit = await LifecycleBody(await admin.PostAsJsonAsync(path + "/units",
            new { floorId, number = "Unused", area = 70, x = 0, y = 0, width = 90, height = 80 }));
        var unitPath = $"{path}/units/{unit.GetProperty("id").GetGuid()}";
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(admin, $"{path}/floors/{floorId}", floor)).StatusCode);
        var saved = await LifecycleBody(await admin.PutAsJsonAsync(unitPath,
            new { floorId, number = "Renamed", area = 70, x = 0, y = 0, width = 90, height = 80 }));
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(admin, unitPath, unit)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(admin, unitPath, saved)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(admin, $"{path}/floors/{floorId}", floor)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(admin, path, building)).StatusCode);
        var inUse = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/map");
        var occupiedUnit = inUse.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetGuid() == factory.UnitId);
        Assert.Equal(HttpStatusCode.Conflict, (await LifecycleDelete(manager,
            $"/api/v1/buildings/{factory.BuildingId}/units/{factory.UnitId}", occupiedUnit)).StatusCode);
    }

    [Fact]
    public async Task ManagerCanAmendEndAndCancelLeasesButOtherRolesAndStaleWritesAreRejected()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var lease = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/units/{factory.UnitId}/leases"))
            .GetProperty("items").EnumerateArray());
        var path = $"/api/v1/leases/{lease.GetProperty("id").GetGuid()}";
        var from = DateOnly.Parse(lease.GetProperty("from").GetString()!);
        var until = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(1);
        var body = new { from, until, monthlyRent = 1200, cancelled = false, version = lease.GetProperty("version").GetString() };
        foreach (var oid in new[] { ApiFactory.AdminOid, ApiFactory.ResidentOid, ApiFactory.TechnicianOid, ApiFactory.OutsiderOid })
        {
            using var denied = factory.Client(oid);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PutAsJsonAsync(path, body)).StatusCode);
        }
        var saved = await LifecycleBody(await manager.PutAsJsonAsync(path, body));
        Assert.Equal(until.ToString("yyyy-MM-dd"), saved.GetProperty("until").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, body)).StatusCode);
        var cancelled = await LifecycleBody(await manager.PutAsJsonAsync(path,
            new { from, until, monthlyRent = 1200, cancelled = true, version = saved.GetProperty("version").GetString() }));
        Assert.True(cancelled.GetProperty("cancelled").GetBoolean());
        using var resident = factory.Client(ApiFactory.ResidentOid);
        Assert.Empty((await resident.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/maintenance-units"))
            .GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/leases",
            new { householdId = factory.HouseholdId, from, until, monthlyRent = 1300 })).StatusCode);
    }

    [Fact]
    public async Task OwnershipHouseholdMembershipAndOccupancyDatesHaveScopedVersionedEditors()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var owner = await LifecycleBody(await manager.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/owners", new { personId = person, from = today.AddMonths(-1) }));
        var ownerPath = $"/api/v1/units/{factory.UnitId}/owners/{owner.GetProperty("id").GetGuid()}";
        var dates = new { from = today.AddMonths(-1), until = today, version = owner.GetProperty("version").GetString() };
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(ownerPath, dates)).StatusCode);
        (await manager.PutAsJsonAsync(ownerPath, dates)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(ownerPath, dates)).StatusCode);
        var membersPath = $"/api/v1/households/{factory.HouseholdId}/members";
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(membersPath)).StatusCode);
        var member = Assert.Single((await manager.GetFromJsonAsync<JsonElement>(membersPath)).GetProperty("items").EnumerateArray());
        (await manager.PutAsJsonAsync($"{membersPath}/{member.GetProperty("id").GetGuid()}",
            new { from = member.GetProperty("from").GetString(), until = today.AddMonths(1), version = member.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
        var household = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/households"))
            .GetProperty("items").EnumerateArray(), h => h.GetProperty("id").GetGuid() == factory.HouseholdId);
        (await manager.PutAsJsonAsync($"/api/v1/households/{factory.HouseholdId}",
            new { name = "Updated household", version = household.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
        var leaseId = await db.Leases.Where(l => l.UnitId == factory.UnitId).Select(l => l.Id).SingleAsync();
        var occupancy = await LifecycleBody(await manager.PostAsJsonAsync($"/api/v1/leases/{leaseId}/occupancy", new { from = today.AddDays(-10) }));
        (await manager.PutAsJsonAsync($"/api/v1/leases/{leaseId}/occupancy/{occupancy.GetProperty("id").GetGuid()}",
            new { from = today.AddDays(-10), until = today, version = occupancy.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task IssuedFinancialPeriodsPreventLeaseAndMembershipHistoryRewrites()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var from = today.AddMonths(-1);
        (await manager.PostAsJsonAsync("/api/v1/billing-runs", new
        {
            buildingId = factory.BuildingId,
            from,
            until = today,
            dueDate = today,
            sharedCost = 0,
            allocation = "Equal"
        })).EnsureSuccessStatusCode();
        var lease = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/units/{factory.UnitId}/leases")).GetProperty("items").EnumerateArray());
        var leasePath = $"/api/v1/leases/{lease.GetProperty("id").GetGuid()}";
        var version = lease.GetProperty("version").GetString();
        foreach (var body in new object[] {
            new { from = lease.GetProperty("from").GetString(), until = today.AddDays(-1), monthlyRent = 1100, cancelled = false, version },
            new { from = lease.GetProperty("from").GetString(), until = today, monthlyRent = 1100, cancelled = true, version },
            new { from = lease.GetProperty("from").GetString(), until = today, monthlyRent = 9999, cancelled = false, version }
        })
            Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(leasePath, body)).StatusCode);
        (await manager.PutAsJsonAsync(leasePath, new
        {
            from = lease.GetProperty("from").GetString(),
            until = today,
            monthlyRent = lease.GetProperty("monthlyRent").GetDecimal(),
            cancelled = false,
            version
        })).EnsureSuccessStatusCode();
        var membersPath = $"/api/v1/households/{factory.HouseholdId}/members";
        var member = Assert.Single((await manager.GetFromJsonAsync<JsonElement>(membersPath)).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync($"{membersPath}/{member.GetProperty("id").GetGuid()}",
            new { from = today, until = (string?)null, version = member.GetProperty("version").GetString() })).StatusCode);
    }

    [Fact]
    public async Task MeterRetirementRequiresFinalReadingPreservesHistoryAndStopsFutureBillingRequirements()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var retired = today.AddDays(-5);
        var start = retired.AddDays(-10);
        var meter = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/meters",
            new { buildingId = factory.BuildingId, unitId = factory.UnitId, serialNumber = "Retirement meter", utility = "water" }));
        var path = $"/api/v1/meters/{meter.GetProperty("id").GetGuid()}";
        var body = new { unitId = factory.UnitId, serialNumber = "Updated serial", utility = "water", retiredOn = retired, version = meter.GetProperty("version").GetString() };
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(path, body)).StatusCode);
        using var future = await manager.PutAsJsonAsync(path, body with { retiredOn = today.AddDays(1) });
        var problem = await ReadProblemAsync(future, HttpStatusCode.UnprocessableEntity);
        Assert.Equal("future_retirement", problem.GetProperty("title").GetString());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            var id = meter.GetProperty("id").GetGuid();
            var stored = await db.Meters.SingleAsync(m => m.Id == id);
            Assert.Null(stored.RetiredOn);
            Assert.Equal("Retirement meter", stored.SerialNumber);
            Assert.False(await db.Audit.AnyAsync(a => a.ResourceId == id && a.Action == "meter.updated"));
        }
        (await resident.PostAsJsonAsync(path + "/readings", new { date = start, value = 10 })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, body)).StatusCode);
        (await resident.PostAsJsonAsync(path + "/readings", new { date = retired, value = 20 })).EnsureSuccessStatusCode();
        (await manager.PutAsJsonAsync(path, body)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await resident.PostAsJsonAsync(path + "/readings", new { date = retired.AddDays(1), value = 21 })).StatusCode);
        (await manager.PostAsJsonAsync("/api/v1/tariffs", new { buildingId = factory.BuildingId, utility = "water", effectiveFrom = start, rate = 2 })).EnsureSuccessStatusCode();
        var previewPath = "/api/v1/billing-runs/preview";
        var historical = await LifecycleBody(await manager.PostAsJsonAsync(previewPath, new
        {
            buildingId = factory.BuildingId,
            from = start,
            until = retired,
            dueDate = today,
            sharedCost = 0,
            allocation = "Equal"
        }));
        var historicalUnit = Assert.Single(historical.EnumerateArray(), u => u.GetProperty("unitId").GetGuid() == factory.UnitId);
        Assert.Equal(20, Assert.Single(historicalUnit.GetProperty("lines").EnumerateArray(),
            l => l.GetProperty("description").GetString() == "water").GetProperty("amount").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(previewPath, new
        {
            buildingId = factory.BuildingId,
            from = start,
            until = today,
            dueDate = today,
            sharedCost = 0,
            allocation = "Equal"
        })).StatusCode);
        (await manager.PostAsJsonAsync(previewPath, new
        {
            buildingId = factory.BuildingId,
            from = retired,
            until = today,
            dueDate = today,
            sharedCost = 0,
            allocation = "Equal"
        })).EnsureSuccessStatusCode();
        var readings = await resident.GetFromJsonAsync<JsonElement>(path + "/readings");
        Assert.Equal(2, readings.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task AnnouncementsCanBeEditedAndWithdrawnWithoutRepublishingOrCrossBuildingWrites()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var now = DateTimeOffset.UtcNow;
        var notice = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/announcements", new
        {
            buildingId = factory.BuildingId,
            title = "Before editing",
            body = "Original body",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Resident"
        }));
        var id = notice.GetProperty("id").GetGuid();
        var path = $"/api/v1/announcements/{id}";
        var body = new
        {
            floorId = (Guid?)null,
            title = "After editing",
            body = "Updated body",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Resident",
            version = notice.GetProperty("version").GetString()
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PutAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(path, body)).StatusCode);
        var saved = await LifecycleBody(await admin.PutAsJsonAsync(path, body));
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await LifecycleDelete(outsider, path, saved)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(manager, path, saved)).StatusCode);
        var withdrawn = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/announcements?buildingId={factory.BuildingId}"))
            .GetProperty("items").EnumerateArray(), a => a.GetProperty("id").GetGuid() == id);
        using var rejectedEdit = await manager.PutAsJsonAsync(path, body with
        {
            title = "Do not save",
            version = withdrawn.GetProperty("version").GetString()
        });
        var problem = await ReadProblemAsync(rejectedEdit, HttpStatusCode.Conflict);
        Assert.Equal("invalid_announcement", problem.GetProperty("title").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ScheduledOperations>().RunAsync(default);
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var stored = await db.Announcements.SingleAsync(a => a.Id == id);
        Assert.True(stored.Expired);
        Assert.False(stored.Published);
        Assert.Equal("After editing", stored.Title);
        var correlationId = Assert.Single(rejectedEdit.Headers.GetValues("X-Correlation-ID"));
        var rejection = await db.Audit.SingleAsync(a => a.CorrelationId == correlationId);
        Assert.Equal("announcement.updated", rejection.Action);
        Assert.Equal("Failure", rejection.Outcome);
        using var auditChanges = JsonDocument.Parse(rejection.ChangesJson!);
        Assert.Equal((int)HttpStatusCode.Conflict, auditChanges.RootElement.GetProperty("status").GetInt32());
        Assert.False(auditChanges.RootElement.GetProperty("committed").GetBoolean());
        Assert.Empty((await resident.GetFromJsonAsync<JsonElement>($"/api/v1/announcements?buildingId={factory.BuildingId}")).GetProperty("items").EnumerateArray());
        Assert.False(await db.Notifications.AnyAsync(n => n.ResourceId == id));
    }

    [Fact]
    public async Task InvalidAnnouncementDatesReturnUnprocessableWithoutWriting()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var publishAt = DateTimeOffset.UtcNow.AddHours(1);
        var body = new { buildingId = factory.BuildingId, title = "Synthetic notice", body = "Synthetic content", publishAt, expiresAt = publishAt.AddHours(1) };
        using var rejectedCreate = await manager.PostAsJsonAsync("/api/v1/announcements", body with { expiresAt = publishAt });
        Assert.Equal("invalid_announcement",
            (await ReadProblemAsync(rejectedCreate, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());

        var notice = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/announcements", body));
        var id = notice.GetProperty("id").GetGuid();
        using var rejectedUpdate = await manager.PutAsJsonAsync($"/api/v1/announcements/{id}", new
        {
            title = "Do not save", body = body.body, publishAt, expiresAt = publishAt.AddMinutes(-1),
            version = notice.GetProperty("version").GetString()
        });
        Assert.Equal("invalid_announcement",
            (await ReadProblemAsync(rejectedUpdate, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var stored = Assert.Single(await db.Announcements.Where(a => a.BuildingId == factory.BuildingId).ToListAsync());
        Assert.Equal(id, stored.Id);
        Assert.Equal(body.title, stored.Title);
        Assert.Equal(body.expiresAt, stored.ExpiresAt);
    }

    [Fact]
    public async Task PublishedAnnouncementEditsKeepAudienceAndDoNotSendDuplicateNotifications()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var now = DateTimeOffset.UtcNow;
        var created = await LifecycleBody(await manager.PostAsJsonAsync("/api/v1/announcements", new
        {
            buildingId = factory.BuildingId,
            title = "Published notice",
            body = "Original",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Resident"
        }));
        var id = created.GetProperty("id").GetGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var jobs = scope.ServiceProvider.GetRequiredService<ScheduledOperations>();
        await jobs.RunAsync(default);
        var current = Assert.Single((await manager.GetFromJsonAsync<JsonElement>($"/api/v1/announcements?buildingId={factory.BuildingId}"))
            .GetProperty("items").EnumerateArray(), a => a.GetProperty("id").GetGuid() == id);
        var path = $"/api/v1/announcements/{id}";
        var version = current.GetProperty("version").GetString();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path, new
        {
            title = "Wrong audience",
            body = "Body",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Technician",
            version
        })).StatusCode);
        var edited = await LifecycleBody(await manager.PutAsJsonAsync(path, new
        {
            title = "Corrected notice",
            body = "Corrected",
            publishAt = now.AddMinutes(-1),
            expiresAt = now.AddDays(1),
            targetRole = "Resident",
            version
        }));
        await jobs.RunAsync(default);
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.ResourceId == id));
        Assert.Equal("Corrected notice", Assert.Single((await resident.GetFromJsonAsync<JsonElement>(
            $"/api/v1/announcements?buildingId={factory.BuildingId}")).GetProperty("items").EnumerateArray()).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await LifecycleDelete(manager, path, edited)).StatusCode);
        Assert.Empty((await resident.GetFromJsonAsync<JsonElement>($"/api/v1/announcements?buildingId={factory.BuildingId}")).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task OnBehalfChoicesContainOnlyCurrentResidentsEligibleForTheSelectedUnit()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var path = $"/api/v1/buildings/{factory.BuildingId}/residents?current=true";
        var own = await manager.GetFromJsonAsync<JsonElement>($"{path}&unitId={factory.UnitId}");
        Assert.Equal(factory.ResidentId, Assert.Single(own.GetProperty("items").EnumerateArray()).GetProperty("accountId").GetGuid());
        var otherUnit = await db.Units.Where(u => u.BuildingId == factory.BuildingId && u.Id != factory.UnitId).Select(u => u.Id).FirstAsync();
        var other = await manager.GetFromJsonAsync<JsonElement>($"{path}&unitId={otherUnit}");
        Assert.DoesNotContain(other.GetProperty("items").EnumerateArray(),
            p => p.GetProperty("accountId").ValueKind != JsonValueKind.Null && p.GetProperty("accountId").GetGuid() == factory.ResidentId);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"{path}&unitId={Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task LocalProvisioningIsUnavailableInMicrosoftSignInMode()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.False(me.GetProperty("localAccountsEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/v1/accounts/local",
            new { personId = Guid.NewGuid(), userName = "notcreated", password = "password" })).StatusCode);
    }

    private static async Task<JsonElement> LifecycleBody(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> LifecycleDelete(HttpClient client, string path, JsonElement entity) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, path)
        { Content = JsonContent.Create(new { version = entity.GetProperty("version").GetString() }) });
}
