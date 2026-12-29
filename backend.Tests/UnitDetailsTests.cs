using System.Net;
using System.Net.Http.Json;
using BuildingOperations.Modules.Properties;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    private string UnitDetailsUrl => $"/api/v1/buildings/{factory.BuildingId}/units/{factory.UnitId}";

    [Fact]
    public async Task UnitDetailsAreScopedAndPrivateSectionsCannotBeReadByTechnicians()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.TechnicianId = factory.TechnicianId;
        await db.SaveChangesAsync();
        using var tech = factory.Client(ApiFactory.TechnicianOid);
        var detail = await tech.GetFromJsonAsync<UnitDetailResponse>(UnitDetailsUrl, Json);
        Assert.NotNull(detail);
        Assert.Null(detail.CurrentLease);
        Assert.Null(detail.Occupancy);
        Assert.False(detail.Permissions.Lease);
        Assert.False(detail.Permissions.Meters);
        Assert.False(detail.Permissions.Statements);
        Assert.False(detail.Permissions.History);
        var workPage = await tech.GetFromJsonAsync<Page<UnitWorkOrder>>($"{UnitDetailsUrl}/work-orders", Json);
        Assert.Equal(factory.WorkOrderId, Assert.Single(workPage!.Items).Id);
        foreach (var section in new[] { "meters", "statements", "history" })
        {
            using var denied = await tech.GetAsync($"{UnitDetailsUrl}/{section}");
            var problem = await ReadProblemAsync(denied, HttpStatusCode.Forbidden);
            Assert.Equal("urn:building-operations:problem:forbidden", problem.GetProperty("type").GetString());
        }
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        foreach (var section in new[] { "", "/meters", "/statements", "/history", "/work-orders" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(UnitDetailsUrl + section)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(
                $"/api/v1/buildings/{factory.OtherBuildingId}/units/{factory.UnitId}{section}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(
                $"/api/v1/buildings/{factory.BuildingId}/units/{Guid.NewGuid()}{section}")).StatusCode);
        }
    }

    [Fact]
    public async Task UnitDetailsKeepNeighborsPrivateAndHonorAdditiveRoles()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var neighbor = await db.Units.FirstAsync(u => u.BuildingId == factory.BuildingId && u.Id != factory.UnitId && !u.IsCommonSpace);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var own = await resident.GetFromJsonAsync<UnitDetailResponse>(UnitDetailsUrl, Json);
        Assert.NotNull(own!.CurrentLease);
        Assert.True(own.Permissions.Lease);
        Assert.True(own.Permissions.Meters);
        Assert.True(own.Permissions.Statements);
        Assert.Empty((await resident.GetFromJsonAsync<Page<UnitStatement>>($"{UnitDetailsUrl}/statements", Json))!.Items);
        var url = $"/api/v1/buildings/{factory.BuildingId}/units/{neighbor.Id}";
        var other = await resident.GetFromJsonAsync<UnitDetailResponse>(url, Json);
        Assert.Null(other!.CurrentLease);
        Assert.Null(other.Occupancy);
        Assert.False(other.Permissions.Lease);
        Assert.False(other.Permissions.Meters);
        foreach (var section in new[] { "meters", "statements", "history" })
            Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync($"{url}/{section}")).StatusCode);
        db.Roles.Add(new RoleAssignment { UserAccountId = factory.ResidentId, BuildingId = factory.BuildingId, Role = Role.BuildingManager });
        await db.SaveChangesAsync();
        var promoted = await resident.GetFromJsonAsync<UnitDetailResponse>(url, Json);
        Assert.True(promoted!.Permissions.Lease);
        Assert.True(promoted.Permissions.Meters);
        Assert.True(promoted.Permissions.Statements);
        Assert.Equal(HttpStatusCode.OK, (await resident.GetAsync($"{url}/history")).StatusCode);
    }

    [Fact]
    public async Task UnitDetailsUseActualOccupancyAndExclusiveLeaseEnd()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        var occupancy = new Occupancy { LeaseId = lease.Id, From = lease.From, Until = DateOnly.FromDateTime(DateTime.UtcNow) };
        db.Occupancies.Add(occupancy);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        occupancy.Until = today;
        var unit = await db.Units.SingleAsync(u => u.Id == factory.UnitId);
        unit.Rooms = 0;
        await db.SaveChangesAsync();
        var detail = await manager.GetFromJsonAsync<UnitDetailResponse>(UnitDetailsUrl, Json);
        Assert.Equal(UnitOccupancy.Vacant, detail!.Occupancy);
        Assert.NotNull(detail.CurrentLease);
        Assert.Equal(0, detail.Rooms);
        lease.Until = today;
        await db.SaveChangesAsync();
        detail = await manager.GetFromJsonAsync<UnitDetailResponse>(UnitDetailsUrl, Json);
        Assert.Null(detail!.CurrentLease);
        Assert.Equal(UnitOccupancy.Vacant, detail.Occupancy);
        lease.Until = today.AddDays(1);
        lease.Cancelled = true;
        await db.SaveChangesAsync();
        Assert.Null((await manager.GetFromJsonAsync<UnitDetailResponse>(UnitDetailsUrl, Json))!.CurrentLease);
    }

    [Fact]
    public async Task UnitDetailsSeparateOpenAndPastWorkAndPreserveArchivedHistory()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        foreach (var status in Enum.GetValues<WorkStatus>())
            db.WorkOrders.Add(new WorkOrder
            {
                BuildingId = factory.BuildingId,
                UnitId = factory.UnitId,
                ReportedBy = factory.ResidentId,
                Title = status.ToString(),
                Description = "Synthetic history",
                Status = status,
                CreatedAt = now,
                DueAt = now.AddDays(1)
            });
        await db.SaveChangesAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var open = await manager.GetFromJsonAsync<Page<UnitWorkOrder>>($"{UnitDetailsUrl}/work-orders?pageSize=100", Json);
        var past = await manager.GetFromJsonAsync<Page<UnitWorkOrder>>($"{UnitDetailsUrl}/work-orders?past=true&pageSize=100", Json);
        Assert.All(open!.Items, w => Assert.DoesNotContain(w.Status, new[] { WorkStatus.Resolved, WorkStatus.Closed, WorkStatus.Cancelled }));
        Assert.Equal(3, past!.Total);
        Assert.Equal(UnitOperation.UnderMaintenance, (await manager.GetFromJsonAsync<UnitDetailResponse>(UnitDetailsUrl, Json))!.OperationalState);
        var first = await manager.GetFromJsonAsync<Page<UnitWorkOrder>>($"{UnitDetailsUrl}/work-orders?pageSize=1", Json);
        var second = await manager.GetFromJsonAsync<Page<UnitWorkOrder>>($"{UnitDetailsUrl}/work-orders?pageSize=1&page=2", Json);
        Assert.NotEqual(Assert.Single(first!.Items).Id, Assert.Single(second!.Items).Id);
        (await db.Units.SingleAsync(u => u.Id == factory.UnitId)).DeletedAt = now;
        await db.SaveChangesAsync();
        Assert.True((await manager.GetFromJsonAsync<UnitDetailResponse>(UnitDetailsUrl, Json))!.Archived);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        Assert.True((await resident.GetFromJsonAsync<UnitDetailResponse>(UnitDetailsUrl, Json))!.Archived);
        var history = await resident.GetFromJsonAsync<Page<UnitHistoryRecord>>($"{UnitDetailsUrl}/history", Json);
        Assert.Contains(history!.Items, h => h.Kind == "Lease");
        Assert.DoesNotContain(history.Items, h => h.Kind == "Occupancy");
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync($"{UnitDetailsUrl}/meters")).StatusCode);
    }

    [Fact]
    public async Task UnitDetailsOccupancyHistoryDistinguishesHouseholdOccupantsFromOwnersOnTheSelectedDate()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var on = new DateOnly(2035, 3, 1);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        lease.From = on.AddDays(-10);
        lease.Until = on.AddDays(5);
        var occupancy = new Occupancy { LeaseId = lease.Id, From = on };
        db.Occupancies.Add(occupancy);
        var ownerOnly = AddPerson("Synthetic owner");
        var former = AddPerson("Synthetic former member");
        var archived = AddPerson("Synthetic hidden name");
        archived.DeletedAt = DateTimeOffset.UtcNow;
        var occupant = await db.Members.SingleAsync(m => m.HouseholdId == lease.HouseholdId);
        occupant.From = on;
        occupant.Until = on.AddDays(2);
        db.AddRange(
            new HouseholdMember { PersonId = occupant.PersonId, HouseholdId = lease.HouseholdId, From = on, Until = occupant.Until },
            new HouseholdMember { PersonId = former.Id, HouseholdId = lease.HouseholdId, From = lease.From, Until = on },
            new HouseholdMember { PersonId = archived.Id, HouseholdId = lease.HouseholdId, From = on },
            new UnitOwnership { PersonId = ownerOnly.Id, UnitId = lease.UnitId, From = on.AddDays(-2) },
            new UnitOwnership { PersonId = occupant.PersonId, UnitId = lease.UnitId, From = on, Until = on.AddDays(2) },
            new UnitOwnership { PersonId = former.Id, UnitId = lease.UnitId, From = lease.From, Until = on });
        var unit = await db.Units.SingleAsync(u => u.Id == lease.UnitId);
        unit.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);

        var people = await Read(on);
        Assert.Equal(3, people.Total);
        Assert.Contains(people.Items, p => p.Id == ownerOnly.Id && !p.IsOccupant && p.IsOwner);
        Assert.Contains(people.Items, p => p.Id == occupant.PersonId && p.IsOccupant && p.IsOwner);
        Assert.Contains(people.Items, p => p.Id == archived.Id && p is { DisplayName: "Archived person", IsOccupant: true, IsOwner: false });
        Assert.DoesNotContain(people.Items, p => p.Id == former.Id);
        Assert.DoesNotContain((await Read(on.AddDays(-1))).Items, p => p.IsOccupant);
        Assert.DoesNotContain((await Read(occupant.Until!.Value)).Items, p => p.Id == occupant.PersonId);
        Assert.DoesNotContain((await Read(lease.Until)).Items, p => p.IsOccupant);
        var paged = await Read(on, "&page=2&pageSize=1");
        Assert.Equal(3, paged.Total);
        Assert.Equal(people.Items[1], Assert.Single(paged.Items));

        lease.EndedAt = new DateTimeOffset(lease.Until.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        occupancy.Until = on.AddDays(1);
        await db.SaveChangesAsync();
        Assert.Equal(people.Items, (await Read(on)).Items);
        Assert.DoesNotContain((await Read(occupancy.Until.Value)).Items, p => p.IsOccupant);
        lease.EndedAt = null;
        lease.Cancelled = true;
        await db.SaveChangesAsync();
        Assert.DoesNotContain((await Read(on)).Items, p => p.IsOccupant);

        Person AddPerson(string name)
        {
            var person = new Person { DisplayName = name, Phone = SyntheticContacts.Phone };
            person.Email = SyntheticContacts.Email(person.Id);
            db.People.Add(person);
            return person;
        }

        async Task<Page<UnitOccupancyPerson>> Read(DateOnly date, string paging = "") =>
            (await manager.GetFromJsonAsync<Page<UnitOccupancyPerson>>(
                $"{UnitDetailsUrl}/occupancy-history?on={date:yyyy-MM-dd}{paging}", Json))!;
    }

    [Fact]
    public async Task UnitDetailsOccupancyHistoryRequiresBuildingStaffAndAnIsoCalendarDate()
    {
        const string on = "?on=2035-03-01";
        var path = $"{UnitDetailsUrl}/occupancy-history";
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var tech = factory.Client(ApiFactory.TechnicianOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        using var invalid = await manager.GetAsync(path + "?on=2035-02-30");
        var problem = await ReadProblemAsync(invalid, HttpStatusCode.BadRequest);
        Assert.Equal("urn:building-operations:problem:invalid_date", problem.GetProperty("type").GetString());
        using var missing = await manager.GetAsync(path);
        await ReadProblemAsync(missing, HttpStatusCode.BadRequest);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        (await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId)).TechnicianId = factory.TechnicianId;
        await db.SaveChangesAsync();

        using var residentDenied = await resident.GetAsync(path + on);
        await ReadProblemAsync(residentDenied, HttpStatusCode.Forbidden);
        using var techDenied = await tech.GetAsync(path + on);
        await ReadProblemAsync(techDenied, HttpStatusCode.Forbidden);
        using var outsiderDenied = await outsider.GetAsync(path + on);
        await ReadProblemAsync(outsiderDenied, HttpStatusCode.NotFound);
        using var mismatch = await admin.GetAsync(
            $"/api/v1/buildings/{factory.OtherBuildingId}/units/{factory.UnitId}/occupancy-history{on}");
        await ReadProblemAsync(mismatch, HttpStatusCode.NotFound);
        using var allowed = await admin.GetAsync(path + on);
        Assert.True(allowed.Headers.CacheControl?.NoStore);
        Assert.Empty((await allowed.Content.ReadFromJsonAsync<Page<UnitOccupancyPerson>>(Json))!.Items);
    }

    [Fact]
    public async Task UnitDetailsReturnBoundedCorrectedReadingsAndRetiredMeters()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var meter = new Meter
        {
            BuildingId = factory.BuildingId,
            UnitId = factory.UnitId,
            SerialNumber = "DETAIL-TEST",
            Utility = "Water",
            RetiredOn = today
        };
        db.Meters.Add(meter);
        for (var i = 0; i < 7; i++)
            db.Readings.Add(new MeterReading { MeterId = meter.Id, Date = today.AddDays(-i), Value = 100 - i });
        await db.SaveChangesAsync();
        var latest = await db.Readings.SingleAsync(r => r.MeterId == meter.Id && r.Date == today);
        db.ReadingCorrections.Add(new MeterReadingCorrection
        {
            ReadingId = latest.Id,
            Sequence = 1,
            PreviousValue = 100,
            Value = 120,
            Reason = "Synthetic correction",
            At = DateTimeOffset.UtcNow
        });
        db.ReadingCorrections.Add(new MeterReadingCorrection
        {
            ReadingId = latest.Id,
            Sequence = 2,
            PreviousValue = 120,
            Value = 121,
            Reason = "Synthetic final correction",
            At = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var result = await resident.GetFromJsonAsync<Page<UnitMeter>>($"{UnitDetailsUrl}/meters?pageSize=100", Json);
        var actual = Assert.Single(result!.Items, m => m.Id == meter.Id);
        Assert.Equal(today, actual.RetiredOn);
        Assert.Equal(5, actual.RecentReadings.Count);
        Assert.Equal(121, actual.RecentReadings[0].Value);
        Assert.True(actual.RecentReadings[0].Corrected);
        Assert.Equal(latest.Id, actual.RecentReadings[0].Id);
    }

    [Fact]
    public async Task UnitDetailsHistoryUsesAuthorizedPeriodsAndStablePagination()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var resident = await db.Accounts.SingleAsync(a => a.Id == factory.ResidentId);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        db.Ownerships.Add(new UnitOwnership { UnitId = factory.UnitId, PersonId = resident.PersonId, From = today.AddYears(-2), Until = today.AddYears(-1) });
        var lease = await db.Leases.SingleAsync(l => l.UnitId == factory.UnitId);
        db.Occupancies.Add(new Occupancy { LeaseId = lease.Id, From = lease.From });
        await db.SaveChangesAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var all = await manager.GetFromJsonAsync<Page<UnitHistoryRecord>>($"{UnitDetailsUrl}/history?pageSize=100", Json);
        Assert.Contains(all!.Items, h => h.Kind == "Lease");
        Assert.Contains(all.Items, h => h.Kind == "Occupancy");
        Assert.Contains(all.Items, h => h.Kind == "Ownership");
        var first = await manager.GetFromJsonAsync<Page<UnitHistoryRecord>>($"{UnitDetailsUrl}/history?pageSize=1", Json);
        var second = await manager.GetFromJsonAsync<Page<UnitHistoryRecord>>($"{UnitDetailsUrl}/history?pageSize=1&page=2", Json);
        Assert.Equal(all.Total, first!.Total);
        Assert.NotEqual(Assert.Single(first.Items).Id, Assert.Single(second!.Items).Id);
        foreach (var section in new[] { "work-orders", "meters", "statements", "history" })
        {
            var defaultPage = await manager.GetFromJsonAsync<Page<System.Text.Json.JsonElement>>($"{UnitDetailsUrl}/{section}", Json);
            Assert.Equal(25, defaultPage!.PageSize);
            foreach (var invalid in new[] { "page=0", "pageSize=0", "pageSize=101", "page=2147483647&pageSize=100" })
            {
                using var rejected = await manager.GetAsync($"{UnitDetailsUrl}/{section}?{invalid}");
                var problem = await ReadProblemAsync(rejected, HttpStatusCode.BadRequest);
                Assert.Equal("urn:building-operations:problem:invalid_pagination", problem.GetProperty("type").GetString());
            }
        }
    }

    [Fact]
    public async Task UnitDetailsStatementsUseIssueTimeAndBilledMembershipNotCurrentTenancy()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var member = await db.Members.SingleAsync(m => m.HouseholdId == factory.HouseholdId);
        var from = today.AddMonths(-6);
        member.From = from;
        var other = new Household { BuildingId = factory.BuildingId, Name = "Synthetic unrelated household" };
        db.Households.Add(other);
        var ids = new List<Guid>();
        Statement? hidden = null;
        for (var i = 0; i < 6; i++)
        {
            var run = new BillingRun
            {
                BuildingId = factory.BuildingId,
                From = from.AddMonths(i),
                Until = from.AddMonths(i + 1),
                DueDate = today.AddDays(i),
                IssuedAt = DateTimeOffset.UtcNow.AddMinutes(i)
            };
            db.BillingRuns.Add(run);
            var statement = new Statement
            {
                BillingRunId = run.Id,
                UnitId = factory.UnitId,
                HouseholdId = factory.HouseholdId,
                Total = i == 0 ? 0 : 10
            };
            db.Statements.Add(statement);
            ids.Add(statement.Id);
            if (i == 5)
            {
                var hiddenRun = new BillingRun
                {
                    BuildingId = factory.BuildingId,
                    From = from.AddDays(1),
                    Until = from.AddDays(2),
                    DueDate = today,
                    IssuedAt = DateTimeOffset.UtcNow.AddDays(1)
                };
                db.BillingRuns.Add(hiddenRun);
                hidden = new Statement { BillingRunId = hiddenRun.Id, UnitId = factory.UnitId, HouseholdId = other.Id, Total = 9999 };
                db.Statements.Add(hidden);
            }
        }
        await db.SaveChangesAsync();
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var page = await resident.GetFromJsonAsync<Page<UnitStatement>>($"{UnitDetailsUrl}/statements?pageSize=5", Json);
        Assert.Equal(6, page!.Total);
        Assert.Equal(ids.AsEnumerable().Reverse().Take(5), page.Items.Select(s => s.Id));
        Assert.DoesNotContain(page.Items, s => s.Id == hidden!.Id || s.Total == 9999);
        var older = await resident.GetFromJsonAsync<Page<UnitStatement>>($"{UnitDetailsUrl}/statements?page=2&pageSize=5", Json);
        Assert.Equal(0m, Assert.Single(older!.Items).Total);
        var staff = await manager.GetFromJsonAsync<Page<UnitStatement>>($"{UnitDetailsUrl}/statements?pageSize=100", Json);
        Assert.Contains(staff!.Items, s => s.Id == hidden!.Id);
        member.Until = from.AddMonths(1);
        await db.SaveChangesAsync();
        var retained = await resident.GetFromJsonAsync<Page<UnitStatement>>($"{UnitDetailsUrl}/statements", Json);
        Assert.Equal(ids[0], Assert.Single(retained!.Items).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync($"{UnitDetailsUrl}/meters")).StatusCode);
    }

    [Fact]
    public async Task UnitDetailsCommonAreasAndOwnersDoNotImplyLeaseOrFinanceAccess()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var common = new Unit
        {
            BuildingId = factory.BuildingId,
            FloorId = factory.FloorId,
            Number = "DETAIL-COMMON",
            IsCommonSpace = true,
            Area = 5,
            X = 0,
            Y = 0,
            Width = 90,
            Height = 80
        };
        db.Units.Add(common);
        var person = await db.Accounts.Where(a => a.Id == factory.ResidentId).Select(a => a.PersonId).SingleAsync();
        db.Ownerships.Add(new UnitOwnership { UnitId = common.Id, PersonId = person, From = DateOnly.FromDateTime(DateTime.UtcNow) });
        await db.SaveChangesAsync();
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var url = $"/api/v1/buildings/{factory.BuildingId}/units/{common.Id}";
        var detail = await resident.GetFromJsonAsync<UnitDetailResponse>(url, Json);
        Assert.True(detail!.IsCommonSpace);
        Assert.Null(detail.CurrentLease);
        Assert.Null(detail.Occupancy);
        Assert.False(detail.Permissions.Lease);
        Assert.False(detail.Permissions.Statements);
        Assert.True(detail.Permissions.Meters);
        Assert.True(detail.Permissions.History);
        var history = await resident.GetFromJsonAsync<Page<UnitHistoryRecord>>($"{url}/history", Json);
        Assert.Equal("Ownership", Assert.Single(history!.Items).Kind);
    }
}
