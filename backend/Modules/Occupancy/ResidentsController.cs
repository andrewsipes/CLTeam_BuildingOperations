using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Occupancy;

[ApiController, Route("api/v1/buildings/{buildingId:guid}/residents")]
public sealed class ResidentsController(OperationsDbContext db, Access access, Changes changes) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireManagerAsync(buildingId, ct);
        var query =
            from person in db.People.AsNoTracking()
            where db.Members.Any(m => m.PersonId == person.Id &&
                db.Leases.Any(l => l.HouseholdId == m.HouseholdId &&
                    db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == buildingId)))
            orderby person.DisplayName, person.Id
            select new { person.Id, person.DisplayName };
        return Ok(await query.PageAsync(page, pageSize, ct));
    }

    [HttpPost]
    public async Task<IActionResult> MoveIn(Guid buildingId, MoveInRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == request.UnitId && u.BuildingId == buildingId, ct)
            ?? throw DomainException.NotFound();
        if (unit.IsCommonSpace || request.Until <= request.From)
            throw new DomainException(400, "invalid_lease", "Use a residential unit and an end date after the start.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.RequireAvailableAsync(db, unit.Id, request.From, request.Until, ct);
        var person = new Person { DisplayName = request.DisplayName.Trim() };
        var household = new Household { Name = request.HouseholdName.Trim() };
        var lease = new Lease
        {
            UnitId = unit.Id,
            HouseholdId = household.Id,
            From = request.From,
            Until = request.Until,
            MonthlyRent = request.MonthlyRent
        };
        db.People.Add(person);
        db.Households.Add(household);
        db.Members.Add(new HouseholdMember { PersonId = person.Id, HouseholdId = household.Id, From = request.From, Until = request.Until });
        db.Leases.Add(lease);
        db.Occupancies.Add(new Shared.Occupancy { LeaseId = lease.Id, From = request.From, Until = request.Until });
        await changes.RecordAsync("resident.move_in_recorded", person.Id, buildingId, ct);
        await changes.SaveAsync(ct);
        await tx.CommitAsync(ct);
        return Created($"/api/v1/buildings/{buildingId}/residents", new { PersonId = person.Id, HouseholdId = household.Id, LeaseId = lease.Id });
    }
}

public sealed record MoveInRequest(Guid UnitId, [Required, StringLength(120)] string DisplayName,
    [Required, StringLength(120)] string HouseholdName, DateOnly From, DateOnly Until,
    [Range(typeof(decimal), "0", "100000000")] decimal MonthlyRent);
