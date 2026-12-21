using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Occupancy;

[ApiController, Route("api/v1")]
public sealed class OccupancyController(OperationsDbContext db, Access access, Changes changes) : ControllerBase
{
    [HttpGet("buildings/{buildingId:guid}/households")]
    public async Task<IActionResult> Households(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireBuildingReaderAsync(buildingId, ct);
        return Ok(await db.Households.AsNoTracking().Where(h =>
            (h.BuildingId == buildingId || h.BuildingId == null && db.Leases.Any(l => l.HouseholdId == h.Id &&
                db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == buildingId))) &&
            !db.Leases.Any(l => l.HouseholdId == h.Id && db.Units.Any(u => u.Id == l.UnitId && u.BuildingId != buildingId)))
            .OrderBy(h => h.Name).ThenBy(h => h.Id).Select(h => new { h.Id, h.Name, h.Version }).PageAsync(page, pageSize, ct));
    }

    [HttpGet("buildings/{buildingId:guid}/leases")]
    public async Task<ActionResult<Page<BuildingLeaseTermsResponse>>> BuildingLeases(Guid buildingId, CancellationToken ct,
        int page = 1, int pageSize = 25)
    {
        await access.RequireBuildingReaderAsync(buildingId, ct);
        var manager = await access.IsManagerAsync(buildingId, ct);
        return Ok(await db.Leases.AsNoTracking().Where(l => db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == buildingId))
            .OrderByDescending(l => l.From).ThenBy(l => l.Id).Select(l => new BuildingLeaseTermsResponse(
                l.Id, l.UnitId, l.HouseholdId, l.From, l.Until, l.MonthlyRent, l.Cancelled, l.Version,
                db.Units.Where(u => u.Id == l.UnitId).Select(u => u.Number).First(),
                db.Households.Where(h => h.Id == l.HouseholdId).Select(h => h.Name).First(),
                db.People.Where(p => db.Members.Any(m => m.PersonId == p.Id &&
                    m.HouseholdId == l.HouseholdId && m.From < l.Until &&
                    (m.Until == null || m.Until > l.From)))
                    .OrderBy(p => p.DisplayName).ThenBy(p => p.Id).Select(p => p.DisplayName).ToList(),
                l.Currency, l.Deposit, manager ? l.Notes : null, l.PreviousLeaseId,
                l.OriginalUntil, manager ? l.TerminationReason : null, l.EndedAt)).PageAsync(page, pageSize, ct));
    }

    [HttpPost("households")]
    [ProducesResponseType<Household>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateHousehold(HouseholdRequest request, CancellationToken ct)
    {
        if (request.BuildingId is not { } building) throw new DomainException(400, "building_required", "Choose a managed building.");
        await access.RequireManagerAsync(building, ct);
        var household = new Household { Name = request.Name.Trim(), BuildingId = building };
        db.Households.Add(household);
        await changes.RecordAsync("household.created", household.Id, building, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/households/{household.Id}", household);
    }

    [HttpPost("households/{id:guid}/members")]
    [ProducesResponseType<HouseholdMember>(StatusCodes.Status201Created)]
    public async Task<IActionResult> AddMember(Guid id, MemberRequest request, CancellationToken ct)
    {
        var building = await access.HouseholdBuildingAsync(id, ct);
        await access.RequireManagerAsync(building, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, building, ct);
        if (!await access.BuildingPeople(building).AnyAsync(p => p.Id == request.PersonId, ct))
            throw DomainException.Forbidden();
        if (request.Until is { } end && end <= request.From)
            throw DomainException.Unprocessable("invalid_dates", "Until must be after From; periods use an exclusive end.");
        if (!await db.Households.AnyAsync(h => h.Id == id, ct) || !await db.People.AnyAsync(p => p.Id == request.PersonId, ct))
            throw DomainException.NotFound();
        var member = new HouseholdMember { HouseholdId = id, PersonId = request.PersonId, From = request.From, Until = request.Until };
        db.Members.Add(member);
        await changes.RecordAsync("household.member_added", member.Id, building, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/households/{id}/members/{member.Id}", member);
    }

    [HttpPut("households/{id:guid}")]
    public async Task<IActionResult> UpdateHousehold(Guid id, HouseholdUpdateRequest request, CancellationToken ct)
    {
        var building = await access.HouseholdBuildingAsync(id, ct);
        await access.RequireManagerAsync(building, ct);
        var household = await db.Households.SingleAsync(h => h.Id == id, ct);
        db.Entry(household).Property(h => h.Version).OriginalValue = request.Version;
        household.Name = request.Name.Trim();
        db.Entry(household).Property(h => h.Name).IsModified = true;
        await changes.RecordAsync("household.updated", id, building, ct);
        await changes.SaveAsync(ct);
        return Ok(household);
    }

    [HttpPost("units/{id:guid}/owners")]
    [ProducesResponseType<UnitOwnership>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Owner(Guid id, OwnershipRequest request, CancellationToken ct)
    {
        var unit = await db.Units.FindAsync([id], ct) ?? throw DomainException.NotFound();
        await access.RequireManagerAsync(unit.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, id, ct);
        RequireOwnershipDates(request.From, request.Until);
        if (!await db.People.AnyAsync(p => p.Id == request.PersonId, ct)) throw DomainException.NotFound();
        if (!await access.BuildingPeople(unit.BuildingId).AnyAsync(p => p.Id == request.PersonId, ct))
            throw DomainException.Forbidden();
        var owner = new UnitOwnership { UnitId = id, PersonId = request.PersonId, From = request.From, Until = request.Until };
        db.Ownerships.Add(owner);
        await changes.RecordAsync("ownership.recorded", owner.Id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/units/{id}/owners/{owner.Id}", owner);
    }

    [HttpPost("units/{id:guid}/leases")]
    [AuditOperation("lease.created", nameof(Unit))]
    [ProducesResponseType<Lease>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateLease(Guid id, LeaseRequest request, CancellationToken ct)
    {
        var buildingId = await db.Units.Where(u => u.Id == id).Select(u => (Guid?)u.BuildingId).SingleOrDefaultAsync(ct)
            ?? throw DomainException.NotFound();
        await access.RequireManagerAsync(buildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, id, ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == id && u.BuildingId == buildingId, ct)
            ?? throw DomainException.NotFound();
        LeaseRules.RequireValidRequest(unit, request.From, request.Until);
        await LeaseRules.RequireHouseholdInBuildingAsync(db, request.HouseholdId, buildingId, ct);
        await LeaseRules.RequireNoOverlapUnderUnitLockAsync(db, id, request.From, request.Until, ct);
        var lease = new Lease
        {
            UnitId = id,
            HouseholdId = request.HouseholdId,
            From = request.From,
            Until = request.Until,
            MonthlyRent = request.MonthlyRent,
            Currency = request.Terms?.CurrencyCode,
            Deposit = request.Terms?.StoredDeposit,
            Notes = request.Terms?.StoredNotes
        };
        db.Leases.Add(lease);
        await changes.RecordAsync("lease.created", lease.Id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/leases/{lease.Id}", lease);
    }

    [HttpGet("units/{id:guid}/owners")]
    [ProducesResponseType<Page<OwnershipResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Owners(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var query = await ReadableOwnershipsAsync(id, ct);
        return Ok(await OwnershipViews(query.OrderByDescending(o => o.From).ThenBy(o => o.Id))
            .PageAsync(page, pageSize, ct));
    }

    [HttpGet("units/{unitId:guid}/owners/{id:guid}")]
    [ProducesResponseType<OwnershipResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOwner(Guid unitId, Guid id, CancellationToken ct)
    {
        var query = await ReadableOwnershipsAsync(unitId, ct);
        return Ok(await OwnershipViews(query.Where(o => o.Id == id)).SingleOrDefaultAsync(ct)
            ?? throw DomainException.NotFound());
    }

    private async Task<IQueryable<UnitOwnership>> ReadableOwnershipsAsync(Guid id, CancellationToken ct)
    {
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == id, ct) ?? throw DomainException.NotFound();
        var query = db.Ownerships.AsNoTracking().Where(o => o.UnitId == id);
        if (!await access.IsPropertyEditorAsync(unit.BuildingId, ct))
        {
            var user = await access.AccountAsync(ct);
            query = query.Where(o => o.PersonId == user.PersonId && db.Roles.Any(r => r.UserAccountId == user.Id &&
                r.Role == Role.Resident && r.BuildingId == unit.BuildingId));
        }
        return query;
    }

    private IQueryable<OwnershipResponse> OwnershipViews(IQueryable<UnitOwnership> query) =>
        query.Select(o => new OwnershipResponse(o.Id, o.UnitId, o.PersonId, o.From, o.Until, o.Version,
            db.People.Where(p => p.Id == o.PersonId).Select(p => p.DisplayName).First()));

    private static void RequireOwnershipDates(DateOnly from, DateOnly? until)
    {
        if (from == DateOnly.MinValue || until is { } end && end <= from)
            throw DomainException.Unprocessable("invalid_dates", "Provide a start date and an optional exclusive end after it.");
    }

    [HttpGet("units/{id:guid}/leases")]
    public async Task<ActionResult<Page<UnitLeaseTermsResponse>>> Leases(Guid id, CancellationToken ct,
        int page = 1, int pageSize = 25)
    {
        var unit = await db.Units.FindAsync([id], ct) ?? throw DomainException.NotFound();
        var manager = await access.IsManagerAsync(unit.BuildingId, ct);
        var query = await ReadableUnitLeasesAsync(unit, ct);
        return Ok(await query.OrderByDescending(l => l.From).ThenBy(l => l.Id).Select(l => new UnitLeaseTermsResponse(
            l.Id, l.UnitId, l.HouseholdId, l.From, l.Until, l.MonthlyRent, l.Cancelled, l.Version,
            db.Households.Where(h => h.Id == l.HouseholdId).Select(h => h.Name).First(),
            l.Currency, l.Deposit, l.OriginalUntil, manager ? l.TerminationReason : null, l.EndedAt)).PageAsync(page, pageSize, ct));
    }

    [HttpGet("leases/{id:guid}")]
    [ProducesResponseType<LeaseReminderTarget>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<LeaseReminderTarget>> GetLease(Guid id, CancellationToken ct)
    {
        var unit = await db.Units.AsNoTracking().SingleOrDefaultAsync(u =>
            db.Leases.Any(l => l.Id == id && l.UnitId == u.Id), ct) ?? throw DomainException.NotFound();
        var query = await ReadableUnitLeasesAsync(unit, ct);
        return Ok(await query.Where(l => l.Id == id)
            .Select(l => new LeaseReminderTarget(l.Id, unit.BuildingId, unit.Number, l.From, l.Until))
            .SingleOrDefaultAsync(ct) ?? throw DomainException.NotFound());
    }

    private async Task<IQueryable<Lease>> ReadableUnitLeasesAsync(Unit unit, CancellationToken ct)
    {
        var query = db.Leases.AsNoTracking().Where(l => l.UnitId == unit.Id);
        if (await access.IsPropertyEditorAsync(unit.BuildingId, ct)) return query;
        var user = await access.AccountAsync(ct);
        return query.Where(l => db.Members.Any(m => m.HouseholdId == l.HouseholdId && m.PersonId == user.PersonId &&
            m.From < l.Until && (m.Until == null || m.Until > l.From)) &&
            db.Roles.Any(r => r.UserAccountId == user.Id && r.Role == Role.Resident && r.BuildingId == unit.BuildingId));
    }

    [HttpPost("leases/{id:guid}/occupancy")]
    [ProducesResponseType<Shared.Occupancy>(StatusCodes.Status201Created)]
    public async Task<IActionResult> RecordOccupancy(Guid id, OccupancyRequest request, CancellationToken ct)
    {
        var lease = await db.Leases.FindAsync([id], ct) ?? throw DomainException.NotFound();
        var unit = await db.Units.SingleAsync(u => u.Id == lease.UnitId, ct);
        await access.RequireManagerAsync(unit.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, unit.Id, ct);
        await db.Entry(lease).ReloadAsync(ct);
        ValidateOccupancy(lease, request.From, request.Until);
        var occupancy = new Shared.Occupancy { LeaseId = id, From = request.From, Until = request.Until };
        db.Occupancies.Add(occupancy);
        await changes.RecordAsync("occupancy.recorded", occupancy.Id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/leases/{id}/occupancy/{occupancy.Id}", occupancy);
    }

    [HttpPut("leases/{leaseId:guid}/occupancy/{id:guid}")]
    public async Task<IActionResult> UpdateOccupancy(Guid leaseId, Guid id, PeriodUpdateRequest request, CancellationToken ct)
    {
        var lease = await db.Leases.SingleOrDefaultAsync(l => l.Id == leaseId, ct) ?? throw DomainException.NotFound();
        var unit = await db.Units.SingleAsync(u => u.Id == lease.UnitId, ct);
        await access.RequireManagerAsync(unit.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, unit.Id, ct);
        await db.Entry(lease).ReloadAsync(ct);
        ValidateOccupancy(lease, request.From, request.Until);
        var occupancy = await db.Occupancies.SingleOrDefaultAsync(o => o.Id == id && o.LeaseId == leaseId, ct) ?? throw DomainException.NotFound();
        db.Entry(occupancy).Property(o => o.Version).OriginalValue = request.Version;
        occupancy.From = request.From;
        occupancy.Until = request.Until;
        db.Entry(occupancy).Property(o => o.From).IsModified = true;
        await changes.RecordAsync("occupancy.updated", id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(occupancy);
    }

    private static void ValidateOccupancy(Lease lease, DateOnly from, DateOnly? until)
    {
        if (until is { } end && end <= from)
            throw DomainException.Unprocessable("invalid_occupancy", "Use an end date after the start.");
        if (lease.Cancelled)
            throw DomainException.Conflict("invalid_occupancy", "Occupancy cannot be recorded on a cancelled lease.");
        if (lease.OriginalUntil is not null && until is null)
            throw DomainException.Conflict("invalid_occupancy", "Occupancy on a terminated lease requires an end date.");
        if (from < lease.From || from >= lease.Until || until > lease.Until)
            throw DomainException.Conflict("invalid_occupancy", "Occupancy must be within the lease period.");
    }

    [HttpGet("units/{id:guid}/occupancy")]
    public async Task<IActionResult> OccupancyHistory(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var unit = await db.Units.FindAsync([id], ct) ?? throw DomainException.NotFound();
        await access.RequireBuildingReaderAsync(unit.BuildingId, ct);
        return Ok(await db.Occupancies.AsNoTracking().Where(o => db.Leases.Any(l => l.Id == o.LeaseId && l.UnitId == id))
            .OrderByDescending(o => o.From).ThenBy(o => o.Id).Select(o => new
            {
                o.Id,
                o.LeaseId,
                o.From,
                o.Until,
                o.Version,
                HouseholdName = (from l in db.Leases
                                 join h in db.Households on l.HouseholdId equals h.Id
                                 where l.Id == o.LeaseId
                                 select h.Name).First()
            }).PageAsync(page, pageSize, ct));
    }

    [HttpPut("leases/{id:guid}")]
    [AuditOperation("lease.updated", nameof(Lease))]
    [ProducesResponseType<Lease>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> UpdateLease(Guid id, LeaseUpdateRequest request, CancellationToken ct)
    {
        var lease = await db.Leases.SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw DomainException.NotFound();
        var unit = await db.Units.SingleAsync(u => u.Id == lease.UnitId, ct);
        await access.RequireManagerAsync(unit.BuildingId, ct);
        if (request.Until <= request.From)
            throw DomainException.Unprocessable("invalid_lease", "The lease end must be after its start.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockLeaseChangesAsync(unit, lease, ct);
        if (lease.EndedAt is not null)
            throw DomainException.Conflict("lease_ended", "An ended lease cannot be amended. Create a linked renewal for a new term.");
        if (lease.OriginalUntil is not null)
            throw DomainException.Conflict("lease_terminated", "A terminated lease cannot be amended.");
        var billedUntil = await LastBilledBoundaryAsync(lease, ct);
        if (billedUntil is { } billed && (request.Cancelled || request.From != lease.From ||
            request.MonthlyRent != lease.MonthlyRent || request.Until < billed))
            throw DomainException.Conflict("issued_period", "Issued lease periods and rent are immutable. You may end or extend the lease after its last billed boundary.");
        if (!request.Cancelled)
            await LeaseRules.RequireNoOverlapUnderUnitLockAsync(db, unit.Id, request.From, request.Until, ct, id);
        var occupancy = await db.Occupancies.SingleOrDefaultAsync(o => o.LeaseId == id, ct);
        if (occupancy is not null && !request.Cancelled)
        {
            var from = occupancy.From == lease.From ? request.From : occupancy.From;
            var until = occupancy.Until == lease.Until || occupancy.Until == null || occupancy.Until > request.Until
                ? request.Until : occupancy.Until;
            if (from < request.From || from >= request.Until || until <= from)
                throw DomainException.Conflict("occupancy_outside_lease", "Update the occupancy dates before changing these lease boundaries.");
            occupancy.From = from;
            occupancy.Until = until;
        }
        db.Entry(lease).Property(l => l.Version).OriginalValue = request.Version;
        lease.From = request.From;
        lease.Until = request.Until;
        lease.MonthlyRent = request.MonthlyRent;
        lease.Cancelled = request.Cancelled;
        db.Entry(lease).Property(l => l.Cancelled).IsModified = true;
        await changes.RecordAsync(request.Cancelled ? "lease.cancelled" : "lease.updated", lease.Id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(lease);
    }

    [HttpPost("leases/{id:guid}/terminate")]
    [AuditOperation("lease.terminated", nameof(Lease))]
    [ProducesResponseType<LeaseTerminationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> TerminateLease(Guid id, LeaseTerminationRequest request, CancellationToken ct)
    {
        var lease = await db.Leases.SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw DomainException.NotFound();
        var unit = await db.Units.SingleAsync(u => u.Id == lease.UnitId, ct);
        await access.RequireManagerAsync(unit.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockLeaseChangesAsync(unit, lease, ct);

        var today = access.Today;
        if (lease.Cancelled || lease.OriginalUntil is not null || today < lease.From || today >= lease.Until)
            throw DomainException.Conflict("lease_not_active", "Only an active lease without a recorded termination can be terminated.");
        if (request.EffectiveOn < today || request.EffectiveOn <= lease.From || request.EffectiveOn >= lease.Until)
            throw DomainException.Unprocessable("invalid_termination_date",
                "Use today or a future date after the lease start and before its current end.");
        if (await LastBilledBoundaryAsync(lease, ct) is { } billed && request.EffectiveOn < billed)
            throw DomainException.Conflict("issued_period", "Termination cannot shorten an issued billing period.");

        var occupancy = await db.Occupancies.SingleOrDefaultAsync(o => o.LeaseId == id, ct);
        if (occupancy is not null)
        {
            if (occupancy.From >= request.EffectiveOn)
                throw DomainException.Conflict("occupancy_outside_lease", "Update the occupancy dates before terminating this lease.");
            if (occupancy.Until is null || occupancy.Until > request.EffectiveOn)
            {
                occupancy.Until = request.EffectiveOn;
                await changes.RecordAsync("occupancy.updated", occupancy.Id, unit.BuildingId, ct);
            }
        }

        db.Entry(lease).Property(l => l.Version).OriginalValue = request.Version;
        var originalUntil = lease.Until;
        var reason = request.Reason.Trim();
        lease.OriginalUntil = originalUntil;
        lease.Until = request.EffectiveOn;
        lease.TerminationReason = reason;
        await changes.RecordAsync("lease.terminated", id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(new LeaseTerminationResponse(lease.Id, lease.Until, originalUntil, reason, lease.Version));
    }

    private async Task LockLeaseChangesAsync(Unit unit, Lease lease, CancellationToken ct)
    {
        await LeaseRules.LockBuildingAsync(db, unit.BuildingId, ct);
        await LeaseRules.LockUnitAsync(db, unit.Id, ct);
        await db.Entry(lease).ReloadAsync(ct);
    }

    private Task<DateOnly?> LastBilledBoundaryAsync(Lease lease, CancellationToken ct) =>
        (from s in db.Statements
         join r in db.BillingRuns on s.BillingRunId equals r.Id
         where s.UnitId == lease.UnitId && s.HouseholdId == lease.HouseholdId &&
             r.From < lease.Until && r.Until > lease.From
         select (DateOnly?)r.Until).MaxAsync(ct);

    [HttpPut("units/{unitId:guid}/owners/{id:guid}")]
    [ProducesResponseType<UnitOwnership>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateOwner(Guid unitId, Guid id, OwnershipUpdateRequest request, CancellationToken ct)
    {
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == unitId, ct) ?? throw DomainException.NotFound();
        await access.RequireManagerAsync(unit.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, unitId, ct);
        var owner = await db.Ownerships.SingleOrDefaultAsync(o => o.Id == id && o.UnitId == unitId, ct) ?? throw DomainException.NotFound();
        RequireOwnershipDates(request.From, request.Until);
        db.Entry(owner).Property(o => o.Version).OriginalValue = request.Version;
        owner.From = request.From;
        owner.Until = request.Until;
        db.Entry(owner).Property(o => o.From).IsModified = true;
        await changes.RecordAsync("ownership.updated", id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(owner);
    }

    [HttpGet("households/{id:guid}/members")]
    public async Task<IActionResult> Members(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var building = await access.HouseholdBuildingAsync(id, ct);
        await access.RequireBuildingReaderAsync(building, ct);
        return Ok(await db.Members.AsNoTracking().Where(m => m.HouseholdId == id).OrderBy(m => m.From).ThenBy(m => m.Id)
            .Select(m => new
            {
                m.Id,
                m.From,
                m.Until,
                m.Version,
                PersonName = db.People.Where(p => p.Id == m.PersonId).Select(p => p.DisplayName).First()
            })
            .PageAsync(page, pageSize, ct));
    }

    [HttpPut("households/{householdId:guid}/members/{id:guid}")]
    public async Task<IActionResult> UpdateMember(Guid householdId, Guid id, PeriodUpdateRequest request, CancellationToken ct)
    {
        var building = await access.HouseholdBuildingAsync(householdId, ct);
        await access.RequireManagerAsync(building, ct);
        var member = await db.Members.SingleOrDefaultAsync(m => m.Id == id && m.HouseholdId == householdId, ct) ?? throw DomainException.NotFound();
        if (request.Until <= request.From)
            throw DomainException.Unprocessable("invalid_dates", "Until must be after From.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, building, ct);
        if (await (from s in db.Statements
                   join r in db.BillingRuns on s.BillingRunId equals r.Id
                   where s.HouseholdId == householdId && member.From <= r.From &&
                       (member.Until == null || member.Until >= r.Until) &&
                       (request.From > r.From || request.Until != null && request.Until < r.Until)
                   select s.Id).AnyAsync(ct))
            throw DomainException.Conflict("issued_period", "Membership changes cannot remove access to the person's issued financial history.");
        db.Entry(member).Property(m => m.Version).OriginalValue = request.Version;
        member.From = request.From;
        member.Until = request.Until;
        db.Entry(member).Property(m => m.From).IsModified = true;
        await changes.RecordAsync("household.member_updated", id, building, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(member);
    }
}

public sealed record LeaseReminderTarget(Guid Id, Guid BuildingId, string UnitNumber, DateOnly From, DateOnly Until);
public sealed record HouseholdRequest([Required, StringLength(120)] string Name, Guid? BuildingId = null);
public sealed record HouseholdUpdateRequest([Required, StringLength(120)] string Name,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record MemberRequest(Guid PersonId, DateOnly From, DateOnly? Until);
public sealed record OwnershipRequest([property: JsonRequired] Guid PersonId,
    [property: JsonRequired] DateOnly From, DateOnly? Until);
public sealed record OwnershipUpdateRequest([property: JsonRequired] DateOnly From, DateOnly? Until,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record OwnershipResponse(Guid Id, Guid UnitId, Guid PersonId, DateOnly From, DateOnly? Until,
    byte[] Version, string PersonName);
public sealed record LeaseRequest(Guid HouseholdId, DateOnly From, DateOnly Until,
    [Range(typeof(decimal), "0", "100000000")] decimal MonthlyRent, LeaseTermsRequest? Terms = null);
public sealed record LeaseTerminationRequest([property: JsonRequired] DateOnly EffectiveOn,
    [Required, StringLength(LeaseTerminationRequest.ReasonLimit)] string Reason,
    [Required, MinLength(8), MaxLength(8)] byte[] Version)
{
    internal const int ReasonLimit = 400;
}
public sealed record LeaseTerminationResponse(Guid Id, DateOnly EffectiveOn, DateOnly OriginalUntil, string Reason, byte[] Version);
public sealed record BuildingLeaseTermsResponse(Guid Id, Guid UnitId, Guid HouseholdId, DateOnly From, DateOnly Until,
    decimal MonthlyRent, bool Cancelled, byte[] Version, string UnitNumber, string HouseholdName,
    List<string> ResidentNames, string? Currency, decimal? Deposit, string? Notes, Guid? PreviousLeaseId,
    DateOnly? OriginalUntil, string? TerminationReason, DateTimeOffset? EndedAt);
public sealed record UnitLeaseTermsResponse(Guid Id, Guid UnitId, Guid HouseholdId, DateOnly From, DateOnly Until,
    decimal MonthlyRent, bool Cancelled, byte[] Version, string HouseholdName, string? Currency, decimal? Deposit,
    DateOnly? OriginalUntil, string? TerminationReason, DateTimeOffset? EndedAt);
public sealed record OccupancyRequest(DateOnly From, DateOnly? Until);
public sealed record LeaseUpdateRequest(DateOnly From, DateOnly Until,
    [Range(typeof(decimal), "0", "100000000")] decimal MonthlyRent, bool Cancelled,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record PeriodUpdateRequest(DateOnly From, DateOnly? Until,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
