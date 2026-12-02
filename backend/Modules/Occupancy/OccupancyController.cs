using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Occupancy;

[ApiController, Route("api/v1")]
public sealed class OccupancyController(OperationsDbContext db, Access access, Changes changes) : ControllerBase
{
    [HttpPost("households")]
    public async Task<IActionResult> CreateHousehold(HouseholdRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        var household = new Household { Name = request.Name.Trim() };
        db.Households.Add(household);
        await changes.RecordAsync("household.created", household.Id, null, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/households/{household.Id}", household);
    }

    [HttpPost("households/{id:guid}/members")]
    public async Task<IActionResult> AddMember(Guid id, MemberRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        if (request.Until is { } end && end <= request.From)
            throw DomainException.Unprocessable("invalid_dates", "Until must be after From; periods use an exclusive end.");
        if (!await db.Households.AnyAsync(h => h.Id == id, ct) || !await db.People.AnyAsync(p => p.Id == request.PersonId, ct))
            throw DomainException.NotFound();
        var member = new HouseholdMember { HouseholdId = id, PersonId = request.PersonId, From = request.From, Until = request.Until };
        db.Members.Add(member);
        await changes.RecordAsync("household.member_added", member.Id, null, ct);
        await changes.SaveAsync(ct);
        return Ok(member);
    }

    [HttpPost("units/{id:guid}/owners")]
    public async Task<IActionResult> Owner(Guid id, MemberRequest request, CancellationToken ct)
    {
        var unit = await db.Units.FindAsync([id], ct) ?? throw DomainException.NotFound();
        await access.RequireManagerAsync(unit.BuildingId, ct);
        if (request.Until is { } end && end <= request.From)
            throw DomainException.Unprocessable("invalid_dates", "Until must be after From.");
        if (!await db.People.AnyAsync(p => p.Id == request.PersonId, ct)) throw DomainException.NotFound();
        var owner = new UnitOwnership { UnitId = id, PersonId = request.PersonId, From = request.From, Until = request.Until };
        db.Ownerships.Add(owner);
        await changes.RecordAsync("ownership.recorded", owner.Id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(owner);
    }

    [HttpPost("units/{id:guid}/leases")]
    public async Task<IActionResult> CreateLease(Guid id, LeaseRequest request, CancellationToken ct)
    {
        var unit = await db.Units.FindAsync([id], ct) ?? throw DomainException.NotFound();
        await access.RequireManagerAsync(unit.BuildingId, ct);
        LeaseRules.RequireValidRequest(unit, request.From, request.Until);
        if (!await db.Households.AnyAsync(h => h.Id == request.HouseholdId, ct)) throw DomainException.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.RequireAvailableAsync(db, id, request.From, request.Until, ct);
        var lease = new Lease
        {
            UnitId = id,
            HouseholdId = request.HouseholdId,
            From = request.From,
            Until = request.Until,
            MonthlyRent = request.MonthlyRent
        };
        db.Leases.Add(lease);
        await changes.RecordAsync("lease.created", lease.Id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await tx.CommitAsync(ct);
        return Created($"/api/v1/units/{id}/leases", lease);
    }

    [HttpGet("units/{id:guid}/leases")]
    public async Task<IActionResult> Leases(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var unit = await db.Units.FindAsync([id], ct) ?? throw DomainException.NotFound();
        var query = db.Leases.AsNoTracking().Where(l => l.UnitId == id);
        if (!await access.IsManagerAsync(unit.BuildingId, ct))
        {
            var user = await access.AccountAsync(ct);
            query = query.Where(l => db.Members.Any(m => m.HouseholdId == l.HouseholdId && m.PersonId == user.PersonId &&
                m.From < l.Until && (m.Until == null || m.Until > l.From)) &&
                db.Roles.Any(r => r.UserAccountId == user.Id && r.Role == Role.Resident && r.BuildingId == unit.BuildingId));
        }
        return Ok(await query.OrderByDescending(l => l.From).ThenBy(l => l.Id).PageAsync(page, pageSize, ct));
    }

    [HttpPost("leases/{id:guid}/occupancy")]
    public async Task<IActionResult> RecordOccupancy(Guid id, OccupancyRequest request, CancellationToken ct)
    {
        var lease = await db.Leases.FindAsync([id], ct) ?? throw DomainException.NotFound();
        var unit = await db.Units.SingleAsync(u => u.Id == lease.UnitId, ct);
        await access.RequireManagerAsync(unit.BuildingId, ct);
        if (request.Until is { } end && end <= request.From)
            throw DomainException.Unprocessable("invalid_occupancy", "Use an end date after the start.");
        if (lease.Cancelled)
            throw DomainException.Conflict("invalid_occupancy", "Occupancy cannot be recorded on a cancelled lease.");
        if (request.From < lease.From || request.From >= lease.Until || request.Until > lease.Until)
            throw DomainException.Conflict("invalid_occupancy", "Occupancy must be within the lease period.");
        var occupancy = new Shared.Occupancy { LeaseId = id, From = request.From, Until = request.Until };
        db.Occupancies.Add(occupancy);
        await changes.RecordAsync("occupancy.recorded", occupancy.Id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(occupancy);
    }

    [HttpGet("units/{id:guid}/occupancy")]
    public async Task<IActionResult> OccupancyHistory(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var unit = await db.Units.FindAsync([id], ct) ?? throw DomainException.NotFound();
        await access.RequireManagerAsync(unit.BuildingId, ct);
        return Ok(await db.Occupancies.AsNoTracking().Where(o => db.Leases.Any(l => l.Id == o.LeaseId && l.UnitId == id))
            .OrderByDescending(o => o.From).ThenBy(o => o.Id).PageAsync(page, pageSize, ct));
    }
}

public sealed record HouseholdRequest([Required, StringLength(120)] string Name);
public sealed record MemberRequest(Guid PersonId, DateOnly From, DateOnly? Until);
public sealed record LeaseRequest(Guid HouseholdId, DateOnly From, DateOnly Until,
    [Range(typeof(decimal), "0", "100000000")] decimal MonthlyRent);
public sealed record OccupancyRequest(DateOnly From, DateOnly? Until);
