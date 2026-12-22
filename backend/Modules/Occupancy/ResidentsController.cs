using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Occupancy;

[ApiController, Route("api/v1/buildings/{buildingId:guid}/residents")]
public sealed class ResidentsController(OperationsDbContext db, Access access, Changes changes) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25,
        bool current = false, Guid? unitId = null)
    {
        var user = await access.AccountAsync(ct);
        var reader = await access.IsPropertyEditorAsync(buildingId, ct);
        var query =
            from person in db.People.AsNoTracking()
            where person.DeletedAt == null && (reader || person.Id == user.PersonId && db.Roles.Any(r => r.UserAccountId == user.Id &&
                r.Role == Role.Resident && r.BuildingId == buildingId)) && db.Members.Any(m => m.PersonId == person.Id &&
                db.Leases.Any(l => l.HouseholdId == m.HouseholdId &&
                    db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == buildingId)))
            orderby person.DisplayName, person.Id
            select new
            {
                person.Id,
                person.DisplayName,
                AccountId = db.Accounts.Where(a => a.PersonId == person.Id && a.Enabled &&
                    db.Roles.Any(r => r.UserAccountId == a.Id && r.Role == Role.Resident && r.BuildingId == buildingId))
                    .Select(a => (Guid?)a.Id).FirstOrDefault()
            };
        if (current)
        {
            if (!reader) throw DomainException.Forbidden();
            var shared = false;
            if (unitId is { } unit)
            {
                var target = await db.Units.SingleOrDefaultAsync(u => u.Id == unit && u.BuildingId == buildingId, ct)
                    ?? throw DomainException.NotFound();
                shared = target.IsCommonSpace;
            }
            query = query.Where(p => db.Members.Any(m => m.PersonId == p.Id && m.From <= access.Today &&
                (m.Until == null || m.Until > access.Today) && db.Leases.Any(l => l.HouseholdId == m.HouseholdId &&
                    !l.Cancelled && l.From <= access.Today && l.Until > access.Today &&
                    (unitId == null || shared || l.UnitId == unitId) &&
                    db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == buildingId))));
        }
        return Ok(await query.PageAsync(page, pageSize, ct));
    }

    [HttpPost]
    [ProducesResponseType<MoveInResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> MoveIn(Guid buildingId, MoveInRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        if (!await db.Units.AnyAsync(u => u.Id == request.UnitId && u.BuildingId == buildingId, ct))
            throw DomainException.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, request.UnitId, ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == request.UnitId && u.BuildingId == buildingId, ct)
            ?? throw DomainException.NotFound();
        LeaseRules.RequireValidRequest(unit, request.From, request.Until);
        await LeaseRules.RequireNoOverlapUnderUnitLockAsync(db, unit.Id, request.From, request.Until, ct);
        var person = new Person
        {
            DisplayName = request.DisplayName.Trim(),
            BuildingId = buildingId,
            Email = request.Email.Trim(),
            Phone = request.Phone.Trim()
        };
        var household = new Household { Name = request.HouseholdName.Trim(), BuildingId = buildingId };
        var lease = new Lease
        {
            UnitId = unit.Id,
            HouseholdId = household.Id,
            From = request.From,
            Until = request.Until,
            MonthlyRent = request.MonthlyRent,
            Currency = request.Terms?.CurrencyCode,
            Deposit = request.Terms?.StoredDeposit,
            Notes = request.Terms?.StoredNotes
        };
        db.People.Add(person);
        db.Households.Add(household);
        db.Members.Add(new HouseholdMember { PersonId = person.Id, HouseholdId = household.Id, From = request.From, Until = request.Until });
        db.Leases.Add(lease);
        db.Occupancies.Add(new Shared.Occupancy { LeaseId = lease.Id, From = request.From, Until = request.Until });
        await changes.RecordAsync("resident.move_in_recorded", person.Id, buildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/leases/{lease.Id}", new MoveInResponse(person.Id, household.Id, lease.Id));
    }

}

public sealed record MoveInResponse(Guid PersonId, Guid HouseholdId, Guid LeaseId);
public sealed record MoveInRequest(Guid UnitId, [Required, StringLength(120)] string DisplayName,
    [Required, StringLength(120)] string HouseholdName, DateOnly From, DateOnly Until,
    [Range(typeof(decimal), "0", "100000000")] decimal MonthlyRent,
    [Required, StringLength(254), EmailAddress] string Email,
    [Required, StringLength(50), Phone] string Phone, LeaseTermsRequest? Terms = null);
