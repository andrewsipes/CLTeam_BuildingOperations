using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task AdministratorCanSaveRoleChangesWithoutDuplicateGrantsAndStaleOrSelfDemotionWritesFail()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/accounts/{factory.TechnicianId}/roles";
        var grants = await admin.GetFromJsonAsync<JsonElement>(path);
        var grant = Assert.Single(grants.EnumerateArray());
        var roleId = grant.GetProperty("id").GetGuid();
        var version = grant.GetProperty("version").GetString();
        var change = new { role = "BuildingManager", buildingId = factory.OtherBuildingId, version };
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync($"{path}/{roleId}", change)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"{path}/{roleId}",
            new { role = "Administrator", buildingId = factory.BuildingId, version })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{path}/{roleId}",
            new { role = "Resident", buildingId = Guid.NewGuid(), version })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{path}/{roleId}", change)).StatusCode);
        var saved = Assert.Single((await admin.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
        Assert.Equal(roleId, saved.GetProperty("id").GetGuid());
        Assert.Equal("BuildingManager", saved.GetProperty("role").GetString());
        Assert.Equal(factory.OtherBuildingId, saved.GetProperty("buildingId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"{path}/{roleId}",
            new { role = "Technician", buildingId = factory.BuildingId, version })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var adminId = await db.Accounts.Where(a => a.ObjectId == ApiFactory.AdminOid).Select(a => a.Id).SingleAsync();
        var adminGrant = Assert.Single((await admin.GetFromJsonAsync<JsonElement>($"/api/v1/accounts/{adminId}/roles")).EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/v1/accounts/{adminId}/roles/{adminGrant.GetProperty("id").GetGuid()}",
            new { role = "Resident", buildingId = factory.BuildingId, version = adminGrant.GetProperty("version").GetString() })).StatusCode);
    }

    [Fact]
    public async Task NamedHouseholdAndLeaseLookupsPreserveStaffBuildingScopeAndHistoryNames()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        foreach (var resource in new[] { "households", "leases" })
        {
            var path = $"/api/v1/buildings/{factory.BuildingId}/{resource}";
            foreach (var denied in new[] { resident, technician, outsider })
                Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(path)).StatusCode);
            foreach (var allowed in new[] { manager, admin })
            {
                var result = await allowed.GetFromJsonAsync<JsonElement>(path);
                var items = result.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(3, items.Length);
                var nameField = resource == "households" ? "name" : "householdName";
                Assert.All(items, item => Assert.StartsWith("Synthetic household 1-", item.GetProperty(nameField).GetString()));
            }
        }
        var created = await manager.PostAsJsonAsync("/api/v1/households",
            new { buildingId = factory.BuildingId, name = "Unleased named household" });
        created.EnsureSuccessStatusCode();
        var households = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/households");
        Assert.Contains(households.GetProperty("items").EnumerateArray(), h => h.GetProperty("name").GetString() == "Unleased named household");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = await db.People.SingleAsync(p => db.Accounts.Any(a => a.Id == factory.ResidentId && a.PersonId == p.Id));
        var householdName = await db.Households.Where(h => h.Id == factory.HouseholdId).Select(h => h.Name).SingleAsync();
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        (await manager.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/owners", new { personId = person.Id, from = lease.From })).EnsureSuccessStatusCode();
        (await manager.PostAsJsonAsync($"/api/v1/leases/{lease.Id}/occupancy", new { from = lease.From })).EnsureSuccessStatusCode();
        var ownerRows = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/units/{factory.UnitId}/owners");
        Assert.Equal(person.DisplayName, Assert.Single(ownerRows.GetProperty("items").EnumerateArray()).GetProperty("personName").GetString());
        var leaseRows = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/units/{factory.UnitId}/leases");
        Assert.Equal(householdName, Assert.Single(leaseRows.GetProperty("items").EnumerateArray()).GetProperty("householdName").GetString());
        var occupancyRows = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/units/{factory.UnitId}/occupancy");
        Assert.Equal(householdName, Assert.Single(occupancyRows.GetProperty("items").EnumerateArray()).GetProperty("householdName").GetString());
        var managerId = await db.Accounts.Where(a => a.ObjectId == ApiFactory.ManagerOid).Select(a => a.Id).SingleAsync();
        var auditRows = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/audit?buildingId={factory.BuildingId}&actor={managerId}");
        var managerAudit = auditRows.GetProperty("items").EnumerateArray().ToArray();
        Assert.NotEmpty(managerAudit);
        Assert.All(managerAudit, a => Assert.Equal("Synthetic BuildingManager", a.GetProperty("actorName").GetString()));
    }

    [Fact]
    public async Task M307LeaseReadsFollowDatedMembershipAcrossSuccessiveLeasesAndDetailRoutes()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var first = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        var boundary = first.From.AddMonths(1);
        first.Until = boundary;
        var originalMember = await db.Members.SingleAsync(m => m.HouseholdId == first.HouseholdId);
        originalMember.Until = boundary;

        var successorHousehold = new Household { BuildingId = factory.BuildingId, Name = "Synthetic successor household" };
        var successor = new Lease
        {
            UnitId = first.UnitId,
            HouseholdId = successorHousehold.Id,
            From = boundary,
            Until = boundary.AddMonths(1)
        };
        var technicianPerson = await db.Accounts.Where(a => a.Id == factory.TechnicianId).Select(a => a.PersonId).SingleAsync();
        db.AddRange(successorHousehold, successor,
            new HouseholdMember { HouseholdId = successorHousehold.Id, PersonId = originalMember.PersonId, From = boundary.AddDays(-1), Until = boundary },
            new HouseholdMember { HouseholdId = first.HouseholdId, PersonId = technicianPerson, From = first.From });
        await db.SaveChangesAsync();

        var listPath = $"/api/v1/units/{factory.UnitId}/leases";
        string Detail(Guid id) => $"/api/v1/leases/{id}";
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var otherManager = factory.Client(ApiFactory.OutsiderOid);
        using var anonymous = factory.Client();

        foreach (var staff in new[] { manager, admin })
        {
            Assert.Equal(new[] { successor.Id, first.Id }, await LeaseIds(staff));
            using var detail = await staff.GetAsync(Detail(successor.Id));
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        }

        Assert.Equal(first.Id, Assert.Single(await LeaseIds(resident)));
        var own = await resident.GetFromJsonAsync<JsonElement>(Detail(first.Id));
        Assert.Equal(first.Id, own.GetProperty("id").GetGuid());
        Assert.Equal(factory.BuildingId, own.GetProperty("buildingId").GetGuid());
        using var successorDenied = await resident.GetAsync(Detail(successor.Id));
        await ReadProblemAsync(successorDenied, HttpStatusCode.NotFound);

        foreach (var denied in new[] { technician, otherManager })
        {
            Assert.Empty(await LeaseIds(denied));
            using var detail = await denied.GetAsync(Detail(first.Id));
            await ReadProblemAsync(detail, HttpStatusCode.NotFound);
        }

        var residentGrant = await db.Roles.SingleAsync(r => r.UserAccountId == factory.ResidentId &&
            r.BuildingId == factory.BuildingId && r.Role == Role.Resident);
        db.Roles.Remove(residentGrant);
        db.Roles.Add(new RoleAssignment
        {
            UserAccountId = factory.ResidentId,
            BuildingId = factory.OtherBuildingId,
            Role = Role.Resident
        });
        await db.SaveChangesAsync();
        Assert.Empty(await LeaseIds(resident));
        using var wrongScope = await resident.GetAsync(Detail(first.Id));
        await ReadProblemAsync(wrongScope, HttpStatusCode.NotFound);

        foreach (var path in new[] { listPath, Detail(first.Id) })
        {
            using var response = await anonymous.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        async Task<Guid[]> LeaseIds(HttpClient client) =>
            (await client.GetFromJsonAsync<JsonElement>(listPath)).GetProperty("items")
                .EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray();
    }

    [Fact]
    public async Task BuildingLeaseResidentNamesFollowTheLeaseMembershipPeriod()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        var residentName = await db.People.Where(p => db.Accounts.Any(a =>
            a.Id == factory.ResidentId && a.PersonId == p.Id)).Select(p => p.DisplayName).SingleAsync();
        var companion = new Person
        {
            DisplayName = "Synthetic companion",
            Email = "companion@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        var outside = new Person
        {
            DisplayName = "Synthetic member outside lease dates",
            Email = "outside@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        db.People.AddRange(companion, outside);
        db.Members.AddRange(
            new HouseholdMember
            {
                PersonId = companion.Id,
                HouseholdId = lease.HouseholdId,
                From = lease.From,
                Until = lease.From.AddDays(1)
            },
            new HouseholdMember
            {
                PersonId = companion.Id,
                HouseholdId = lease.HouseholdId,
                From = lease.From.AddDays(1),
                Until = lease.Until
            },
            new HouseholdMember
            {
                PersonId = outside.Id,
                HouseholdId = lease.HouseholdId,
                From = lease.From.AddDays(-2),
                Until = lease.From
            },
            new HouseholdMember
            {
                PersonId = outside.Id,
                HouseholdId = lease.HouseholdId,
                From = lease.Until
            });
        await db.SaveChangesAsync();
        foreach (var oid in new[] { ApiFactory.ManagerOid, ApiFactory.AdminOid })
        {
            using var reader = factory.Client(oid);
            var result = await reader.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/leases");
            var row = Assert.Single(result.GetProperty("items").EnumerateArray(),
                l => l.GetProperty("id").GetGuid() == lease.Id);
            var names = row.GetProperty("residentNames").EnumerateArray().Select(n => n.GetString()).ToArray();
            Assert.Equal(new[] { companion.DisplayName, residentName }.Order(), names.Order());
        }
    }

    [Theory]
    [InlineData(Role.Administrator)]
    [InlineData(Role.BuildingManager)]
    [InlineData(Role.Resident)]
    [InlineData(Role.Technician)]
    public async Task RoleMatrixEnforcesReadAndConfigurationBoundaries(Role role)
    {
        var oid = role switch
        {
            Role.Administrator => ApiFactory.AdminOid,
            Role.BuildingManager => ApiFactory.ManagerOid,
            Role.Resident => ApiFactory.ResidentOid,
            _ => ApiFactory.TechnicianOid
        };
        using var client = factory.Client(oid);
        var staff = role is Role.Administrator or Role.BuildingManager;
        foreach (var path in new[] { "/settings/sla", "/settings/catalog", $"/audit?buildingId={factory.BuildingId}",
            $"/tariffs?buildingId={factory.BuildingId}" })
            Assert.Equal(staff ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
                (await client.GetAsync("/api/v1" + path)).StatusCode);
        Assert.Equal(role == Role.Administrator ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/v1/accounts")).StatusCode);
        Assert.Equal(role == Role.Administrator ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            (await client.PutAsJsonAsync("/api/v1/settings/sla/Normal", new { hours = 72, autoCloseHours = 72 })).StatusCode);
        Assert.Equal(role == Role.Administrator ? HttpStatusCode.Created : HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/v1/settings/catalog", new { kind = "Category", name = "plumbing" })).StatusCode);
        Assert.Equal(staff ? HttpStatusCode.OK : role == Role.Resident ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/work-orders/{factory.WorkOrderId}/internal-notes")).StatusCode);
        Assert.Equal(role == Role.BuildingManager ? HttpStatusCode.Created :
            role == Role.Technician ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync($"/api/v1/work-orders/{factory.WorkOrderId}/internal-notes", new { text = "Synthetic note" })).StatusCode);
        Assert.Equal(role is Role.Resident or Role.BuildingManager ? HttpStatusCode.Created :
            role == Role.Technician ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync($"/api/v1/work-orders/{factory.WorkOrderId}/comments", new { text = "Synthetic comment" })).StatusCode);
    }

    [Fact]
    public async Task ResidentPropertyManagementIsDeniedWhileMapAndRepairUnitsRemainAvailable()
    {
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var path = $"/api/v1/buildings/{factory.BuildingId}";
        foreach (var resource in new[] { path, path + "/units" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(resource)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(resource)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(resource)).StatusCode);
        }
        var floorPath = $"{path}/floors/{factory.FloorId}";
        var unitPath = $"{path}/units/{factory.UnitId}";
        var floor = new { name = "Forbidden floor", number = 4 };
        var unit = new { floorId = factory.FloorId, number = "Forbidden unit", area = 70, x = 0, y = 0, width = 90, height = 90 };
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PostAsJsonAsync(path + "/floors", floor)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PostAsJsonAsync(path + "/units", unit)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(path, new { name = "Forbidden", address = "Example" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(floorPath, floor)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(unitPath, unit)).StatusCode);
        foreach (var resource in new[] { path, floorPath, unitPath })
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, resource)
            { Content = JsonContent.Create(new { version = new byte[8] }) };
            Assert.Equal(HttpStatusCode.Forbidden, (await resident.SendAsync(request)).StatusCode);
        }
        var map = await resident.GetFromJsonAsync<JsonElement>(path + "/map");
        Assert.NotEmpty(map.GetProperty("floors").EnumerateArray());
        Assert.NotEmpty(map.GetProperty("units").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, map.GetProperty("occupiedUnitIds").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound,
            (await resident.GetAsync($"/api/v1/buildings/{factory.OtherBuildingId}/map")).StatusCode);
        var choices = await resident.GetFromJsonAsync<JsonElement>(path + "/maintenance-units");
        Assert.Equal(factory.UnitId, Assert.Single(choices.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var repair = await resident.PostAsJsonAsync("/api/v1/work-orders", new
        { unitId = factory.UnitId, title = "Resident repair", description = "Still permitted without property management." });
        Assert.Equal(HttpStatusCode.Created, repair.StatusCode);
    }

    [Fact]
    public async Task AdministratorReadsOccupancyAndBillingButCannotWriteThem()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        foreach (var path in new[] { $"/buildings/{factory.BuildingId}/residents",
            $"/units/{factory.UnitId}/leases", $"/units/{factory.UnitId}/owners",
            $"/units/{factory.UnitId}/occupancy", $"/meters?buildingId={factory.BuildingId}" })
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1" + path)).StatusCode);
        var date = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/v1/meters",
            new
            {
                buildingId = factory.BuildingId,
                unitId = factory.UnitId,
                serialNumber = "denied",
                utility = "water",
                unitOfMeasure = "m3",
                installedOn = date
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/v1/tariffs",
            new { buildingId = factory.BuildingId, utility = "water", effectiveFrom = date, rate = 1m })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/owners",
            new { personId = Guid.NewGuid(), from = date })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/v1/billing-runs",
            new
            {
                buildingId = factory.BuildingId,
                from = date.AddMonths(-1),
                until = date,
                dueDate = date.AddDays(10),
                sharedCost = 0,
                allocation = "Equal"
            })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}",
            new { name = "Updated synthetic property", address = "Example" })).StatusCode);
    }

    [Fact]
    public async Task TechnicianMapsAndExecutionRequireAssignedWorkAndResidentOwnsConfirmation()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        Assert.Equal(HttpStatusCode.NotFound, (await technician.GetAsync($"/api/v1/buildings/{factory.BuildingId}/map")).StatusCode);
        var buildings = await technician.GetFromJsonAsync<JsonElement>("/api/v1/buildings");
        Assert.Empty(buildings.GetProperty("items").EnumerateArray());
        var detail = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders/{factory.WorkOrderId}");
        var work = detail.GetProperty("workOrder").Deserialize<WorkOrder>(Json)!;
        work = await Move(admin, work, "Triaged");
        var assigned = await manager.PutAsJsonAsync($"/api/v1/work-orders/{work.Id}/assignment",
            new { technicianId = factory.TechnicianId, version = work.Version });
        assigned.EnsureSuccessStatusCode();
        work = (await assigned.Content.ReadFromJsonAsync<WorkOrder>(Json))!;
        Assert.Equal(WorkStatus.Assigned, work.Status);
        Assert.Equal(HttpStatusCode.OK, (await technician.GetAsync($"/api/v1/buildings/{factory.BuildingId}/map")).StatusCode);
        foreach (var forbidden in new[] { admin, resident })
            Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions",
                new { status = "InProgress", version = work.Version })).StatusCode);
        work = await Move(technician, work, "InProgress");
        work = await Move(technician, work, "OnHold");
        work = await Move(technician, work, "InProgress");
        work = await Move(technician, work, "Resolved");
        Assert.Equal(TimeSpan.FromDays(7), work.AutoCloseAt - work.ResolvedAt);
        detail = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders/{work.Id}");
        Assert.True(detail.GetProperty("canReopen").GetBoolean());
        Assert.Equal(work.ResolvedAt!.Value.AddDays(7), detail.GetProperty("reopenUntil").GetDateTimeOffset());
        foreach (var forbidden in new[] { admin, technician })
        {
            detail = await forbidden.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders/{work.Id}");
            Assert.False(detail.GetProperty("canReopen").GetBoolean());
            foreach (var status in new[] { "Closed", "InProgress" })
                Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions",
                    new { status, version = work.Version })).StatusCode);
        }
        work = await Move(resident, work, "InProgress");
        Assert.Null(work.AutoCloseAt);
        Assert.Null(work.ResolvedAt);
        work = await Move(technician, work, "Resolved");
        work = await Move(resident, work, "Closed");
        Assert.Equal(WorkStatus.Closed, work.Status);
        Assert.NotNull(work.ResolvedAt);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions",
            new { status = "InProgress", version = work.Version })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == work.Id && a.Action == "work_order.reopened"));
        Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == work.Id && a.Action == "work_order.closed"));
    }

    [Fact]
    public async Task ResidentReadingsAreLimitedToTheirCurrentUnitAndAdminIsReadOnly()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        var ownResponse = await manager.PostAsJsonAsync("/api/v1/meters", new
        {
            buildingId = factory.BuildingId,
            unitId = factory.UnitId,
            serialNumber = "own",
            utility = "water",
            unitOfMeasure = "m3",
            installedOn = new DateOnly(2020, 1, 1)
        });
        ownResponse.EnsureSuccessStatusCode();
        var own = (await ownResponse.Content.ReadFromJsonAsync<Meter>(Json))!;
        var sharedResponse = await manager.PostAsJsonAsync("/api/v1/meters", new
        {
            buildingId = factory.BuildingId,
            serialNumber = "shared",
            utility = "water",
            unitOfMeasure = "m3",
            installedOn = new DateOnly(2020, 1, 1)
        });
        sharedResponse.EnsureSuccessStatusCode();
        var shared = (await sharedResponse.Content.ReadFromJsonAsync<Meter>(Json))!;
        var meters = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/meters?buildingId={factory.BuildingId}");
        Assert.Equal(own.Id, Assert.Single(meters.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var reading = ReadingInput(DateOnly.FromDateTime(DateTime.UtcNow), 12m);
        Assert.Equal(HttpStatusCode.Created, (await resident.PostAsJsonAsync($"/api/v1/meters/{own.Id}/readings", reading)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await resident.GetAsync($"/api/v1/meters/{own.Id}/readings")).StatusCode);
        foreach (var denied in new[] { admin, technician })
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PostAsJsonAsync($"/api/v1/meters/{own.Id}/readings", reading)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync($"/api/v1/meters/{shared.Id}/readings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PostAsJsonAsync($"/api/v1/meters/{shared.Id}/readings", reading)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/v1/meters/{shared.Id}/readings")).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        (await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId)).Cancelled = true;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync($"/api/v1/meters/{own.Id}/readings")).StatusCode);
    }

    [Fact]
    public async Task ManagerCanReportOnBehalfOfResidentButCannotInviteOrReportOutsideBuilding()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var response = await manager.PostAsJsonAsync("/api/v1/work-orders", new
        { unitId = factory.UnitId, reportedBy = factory.ResidentId, title = "On behalf", description = "Synthetic request" });
        response.EnsureSuccessStatusCode();
        var work = (await response.Content.ReadFromJsonAsync<WorkOrder>(Json))!;
        Assert.Equal(factory.ResidentId, work.ReportedBy);
        Assert.Equal(HttpStatusCode.OK, (await resident.GetAsync($"/api/v1/work-orders/{work.Id}")).StatusCode);
        var residents = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/residents");
        var person = residents.GetProperty("items").EnumerateArray().Single(p =>
            p.GetProperty("accountId").ValueKind == JsonValueKind.String && p.GetProperty("accountId").GetGuid() == factory.ResidentId);
        var invitation = new { personId = person.GetProperty("id").GetGuid(), objectId = ApiFactory.ResidentOid };
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(
            $"/api/v1/buildings/{factory.BuildingId}/resident-invitations", invitation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PostAsJsonAsync(
            $"/api/v1/buildings/{factory.BuildingId}/resident-invitations", invitation)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsJsonAsync(
            $"/api/v1/buildings/{factory.BuildingId}/resident-invitations",
            new { personId = Guid.NewGuid(), objectId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync(
            $"/api/v1/buildings/{factory.BuildingId}/resident-invitations", invitation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync("/api/v1/work-orders", new
        { unitId = factory.UnitId, reportedBy = factory.ResidentId, title = "Denied", description = "Denied" })).StatusCode);
    }

    [Fact]
    public async Task BuildingPeopleAndHouseholdsCannotBeUsedToCrossBuildingBoundaries()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var personResponse = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/people",
            new { displayName = "Synthetic new owner", email = "owner@example.invalid", phone = SyntheticContacts.Phone });
        Assert.Equal(HttpStatusCode.Created, personResponse.StatusCode);
        var person = await personResponse.Content.ReadFromJsonAsync<JsonElement>();
        var personId = person.GetProperty("id").GetGuid();
        var householdResponse = await manager.PostAsJsonAsync("/api/v1/households",
            new { buildingId = factory.BuildingId, name = "Synthetic household" });
        householdResponse.EnsureSuccessStatusCode();
        var household = await householdResponse.Content.ReadFromJsonAsync<JsonElement>();
        var householdId = household.GetProperty("id").GetGuid();
        var member = new { personId, from = DateOnly.FromDateTime(DateTime.UtcNow) };
        using var membership = await manager.PostAsJsonAsync($"/api/v1/households/{householdId}/members", member);
        await ReadCreatedAsync(membership, $"/api/v1/households/{householdId}/members");
        using var ownership = await manager.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/owners", member);
        await ReadCreatedAsync(ownership, $"/api/v1/units/{factory.UnitId}/owners");
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync($"/api/v1/households/{householdId}/members", member)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"/api/v1/households/{householdId}/members", member)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PutAsJsonAsync(
            $"/api/v1/buildings/{factory.OtherBuildingId}/people/{personId}",
            new
            {
                displayName = "Denied",
                email = "denied@example.invalid",
                phone = SyntheticContacts.Phone,
                version = Convert.ToBase64String(new byte[8])
            })).StatusCode);
        var from = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(2);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"/api/v1/units/{factory.UnitId}/leases", new
        { householdId = await OtherHouseholdAsync(), from, until = from.AddMonths(3), monthlyRent = 100m })).StatusCode);

        async Task<Guid> OtherHouseholdAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            return await db.Leases.Where(l => db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == factory.OtherBuildingId))
                .Select(l => l.HouseholdId).FirstAsync();
        }
    }

    [Fact]
    public async Task AdministratorPaymentIsDeniedUnlessSeparatelyAssignedManagerRoleForThatBuilding()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        (await manager.PostAsJsonAsync("/api/v1/billing-runs", new
        { buildingId = factory.BuildingId, from = until.AddMonths(-1), until, sharedCost = 0, allocation = "Equal", dueDate = until.AddDays(14) }))
            .EnsureSuccessStatusCode();
        var statements = await admin.GetFromJsonAsync<JsonElement>("/api/v1/statements");
        var statementId = statements.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"/api/v1/statements/{statementId}/simulated-payments",
            new { amount = 1m, idempotencyKey = Guid.NewGuid() })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var adminId = await db.Accounts.Where(a => a.ObjectId == ApiFactory.AdminOid).Select(a => a.Id).SingleAsync();
        db.Roles.Add(new RoleAssignment { UserAccountId = adminId, Role = Role.BuildingManager, BuildingId = factory.OtherBuildingId });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"/api/v1/statements/{statementId}/simulated-payments",
            new { amount = 1m, idempotencyKey = Guid.NewGuid() })).StatusCode);
        db.Roles.Add(new RoleAssignment { UserAccountId = adminId, Role = Role.BuildingManager, BuildingId = factory.BuildingId });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync($"/api/v1/statements/{statementId}/simulated-payments",
            new
            {
                amount = 1m,
                idempotencyKey = Guid.NewGuid(),
                paymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
                method = "Cash",
                reference = "Synthetic admin-manager receipt"
            })).StatusCode);
    }

    [Fact]
    public async Task FloorTargetedAnnouncementsFollowTechnicianAssignmentsAndNotificationsStayPrivate()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        (await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId)).TechnicianId = factory.TechnicianId;
        await db.SaveChangesAsync();
        var response = await manager.PostAsJsonAsync("/api/v1/announcements", new
        {
            buildingId = factory.BuildingId,
            floorId = factory.FloorId,
            targetRole = "Technician",
            title = "Assigned floor inspection",
            body = "Synthetic notice",
            publishAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            expiresAt = DateTimeOffset.UtcNow.AddDays(1)
        });
        response.EnsureSuccessStatusCode();
        await scope.ServiceProvider.GetRequiredService<ScheduledOperations>().RunAsync(default);
        var announcements = await technician.GetFromJsonAsync<JsonElement>("/api/v1/announcements");
        Assert.Single(announcements.GetProperty("items").EnumerateArray());
        var residentAnnouncements = await resident.GetFromJsonAsync<JsonElement>("/api/v1/announcements");
        Assert.Empty(residentAnnouncements.GetProperty("items").EnumerateArray());
        var notifications = await technician.GetFromJsonAsync<JsonElement>("/api/v1/notifications");
        var notification = Assert.Single(notifications.GetProperty("items").EnumerateArray());
        var notificationId = notification.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await resident.PostAsync($"/api/v1/notifications/{notificationId}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await technician.PostAsync($"/api/v1/notifications/{notificationId}/read", null)).StatusCode);
        (await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId)).TechnicianId = null;
        await db.SaveChangesAsync();
        var after = await technician.GetFromJsonAsync<JsonElement>("/api/v1/announcements");
        Assert.Empty(after.GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData(Role.Administrator)]
    [InlineData(Role.BuildingManager)]
    [InlineData(Role.Resident)]
    [InlineData(Role.Technician)]
    public async Task PropertyLayoutEditingRequiresAdministratorOrScopedManager(Role role)
    {
        using var client = factory.Client(role switch
        {
            Role.Administrator => ApiFactory.AdminOid,
            Role.BuildingManager => ApiFactory.ManagerOid,
            Role.Resident => ApiFactory.ResidentOid,
            _ => ApiFactory.TechnicianOid
        });
        var editor = role is Role.Administrator or Role.BuildingManager;
        var floor = new { name = "Updated synthetic floor", number = 4 };
        var layout = new
        {
            floorId = factory.FloorId,
            number = "Updated unit",
            area = 70m,
            x = 5m,
            y = 30m,
            width = 90m,
            height = 80m,
            isCommonSpace = false
        };
        Assert.Equal(editor ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            (await client.PutAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/floors/{factory.FloorId}", floor)).StatusCode);
        Assert.Equal(editor ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            (await client.PutAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/units/{factory.UnitId}", layout)).StatusCode);
        if (!editor) return;
        var map = await client.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/map");
        Assert.Equal(5m, map.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetGuid() == factory.UnitId)
            .GetProperty("x").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PutAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/units/{factory.UnitId}",
                new { layout.floorId, layout.number, layout.area, layout.x, layout.y, layout.width, layout.height, isCommonSpace = true })).StatusCode);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.PutAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/floors/{factory.FloorId}", floor)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.PutAsJsonAsync($"/api/v1/buildings/{factory.OtherBuildingId}/units/{factory.UnitId}", layout)).StatusCode);
    }

    [Fact]
    public async Task BuildingPoliciesUseStoredRolesAndRequireTheTargetBuilding()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var target = new BuildingAccessResource(factory.BuildingId, default);
        var other = new BuildingAccessResource(factory.OtherBuildingId, default);
        var manager = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", ApiFactory.ManagerOid.ToString())], "Test"));
        var admin = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", ApiFactory.AdminOid.ToString())], "Test"));
        var resident = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("oid", ApiFactory.ResidentOid.ToString()),
            new Claim(ClaimTypes.Role, nameof(Role.Administrator))
        ], "Test"));

        Assert.True((await authorization.AuthorizeAsync(manager, target, BuildingPolicies.Manager)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(manager, other, BuildingPolicies.Manager)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(manager, other, BuildingPolicies.PropertyEditor)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(manager, null, BuildingPolicies.Manager)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(admin, target, BuildingPolicies.Manager)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(admin, other, BuildingPolicies.PropertyEditor)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(resident, target, BuildingPolicies.PropertyEditor)).Succeeded);
    }

    [Fact]
    public async Task BuildingPoliciesDenyAnonymousAndDisabledAccounts()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var target = new BuildingAccessResource(factory.BuildingId, default);
        var claim = new Claim("oid", ApiFactory.ManagerOid.ToString());
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([claim]));
        Assert.False((await authorization.AuthorizeAsync(anonymous, target, BuildingPolicies.PropertyEditor)).Succeeded);

        (await db.Accounts.SingleAsync(a => a.ObjectId == ApiFactory.ManagerOid)).Enabled = false;
        await db.SaveChangesAsync();
        var disabledManager = new ClaimsPrincipal(new ClaimsIdentity([claim], "Test"));
        Assert.False((await authorization.AuthorizeAsync(disabledManager, target, BuildingPolicies.Manager)).Succeeded);
    }

    [Fact]
    public async Task ManagerInvitationProvisionsOnlyScopedResidentAccessAndCannotRebindOrReactivateIt()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var unitResponse = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/units", new
        { floorId = factory.FloorId, number = "New resident unit", area = 70m, x = 1000, y = 0, width = 90, height = 90 });
        unitResponse.EnsureSuccessStatusCode();
        var unit = await unitResponse.Content.ReadFromJsonAsync<JsonElement>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var move = await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/residents", new
        {
            unitId = unit.GetProperty("id").GetGuid(),
            displayName = "Synthetic invited resident",
            email = "invited@example.invalid",
            phone = SyntheticContacts.Phone,
            householdName = "Synthetic invited household",
            from = today,
            until = today.AddMonths(3),
            monthlyRent = 100m
        });
        move.EnsureSuccessStatusCode();
        var resident = await move.Content.ReadFromJsonAsync<JsonElement>();
        var personId = resident.GetProperty("personId").GetGuid();
        var objectId = Guid.NewGuid();
        var invite = new { personId, objectId };
        var invitationPath = $"/api/v1/buildings/{factory.BuildingId}/resident-invitations";
        using var response = await manager.PostAsJsonAsync(invitationPath, invite);
        var invitation = await ReadCreatedAsync(response, invitationPath);
        var accountId = invitation.GetProperty("id").GetGuid();
        Assert.False(invitation.GetProperty("emailSent").GetBoolean());
        using var invited = factory.Client(objectId);
        var me = await invited.GetFromJsonAsync<JsonElement>("/api/v1/me");
        var role = Assert.Single(me.GetProperty("roles").EnumerateArray());
        Assert.Equal("Resident", role.GetProperty("role").GetString());
        Assert.Equal(factory.BuildingId, role.GetProperty("buildingId").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await invited.GetAsync("/api/v1/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await invited.GetAsync($"/api/v1/buildings/{factory.OtherBuildingId}/map")).StatusCode);
        using var replayed = await manager.PostAsJsonAsync(invitationPath, invite);
        Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
        Assert.Null(replayed.Headers.Location);
        Assert.Equal(accountId, (await replayed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict,
            (await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/resident-invitations",
                new { personId, objectId = Guid.NewGuid() })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var account = await db.Accounts.SingleAsync(a => a.ObjectId == objectId);
        Assert.Single(await db.Roles.Where(r => r.UserAccountId == account.Id).ToListAsync());
        Assert.Single(await db.Outbox.Where(o => o.RecipientId == account.Id && o.Kind == "resident.invited").ToListAsync());
        account.Enabled = false;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict,
            (await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/resident-invitations", invite)).StatusCode);
    }

    [Fact]
    public async Task DisabledCatalogEntriesCannotBeSelectedForNewWorkOrMetersButHistoricalReadingsRemainVisible()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var catalog = await admin.GetFromJsonAsync<JsonElement>("/api/v1/settings/catalog");
        var water = catalog.EnumerateArray().Single(c => c.GetProperty("name").GetString() == "water");
        var general = catalog.EnumerateArray().Single(c => c.GetProperty("name").GetString() == "general");
        var meterResponse = await manager.PostAsJsonAsync("/api/v1/meters", new
        {
            buildingId = factory.BuildingId,
            unitId = factory.UnitId,
            serialNumber = "Historical utility",
            utility = "water",
            unitOfMeasure = "m3",
            installedOn = new DateOnly(2020, 1, 1)
        });
        meterResponse.EnsureSuccessStatusCode();
        var meter = await meterResponse.Content.ReadFromJsonAsync<JsonElement>();
        foreach (var entry in new[] { water, general })
            (await admin.PutAsJsonAsync($"/api/v1/settings/catalog/{entry.GetProperty("id").GetGuid()}", new
            { kind = entry.GetProperty("kind").GetString(), name = entry.GetProperty("name").GetString(), enabled = false }))
                .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/v1/meters", new
        {
            buildingId = factory.BuildingId,
            serialNumber = "Disabled utility",
            utility = "water",
            unitOfMeasure = "m3",
            installedOn = new DateOnly(2020, 1, 1)
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/v1/work-orders", new
        { unitId = factory.UnitId, title = "Disabled category", description = "Synthetic", categoryId = general.GetProperty("id").GetGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/v1/meters/{meter.GetProperty("id").GetGuid()}/readings")).StatusCode);
    }
}
