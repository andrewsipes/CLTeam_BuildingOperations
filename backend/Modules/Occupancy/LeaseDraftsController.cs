using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BuildingOperations.Modules.Occupancy;

[ApiController, Route("api/v1/buildings/{buildingId:guid}/lease-drafts")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class LeaseDraftsController(OperationsDbContext db, Access access, Changes changes, TimeProvider time) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<Page<LeaseDraftResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<Page<LeaseDraftResponse>>> List(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireManagerAsync(buildingId, ct);
        return Ok(await DraftViews(buildingId).PageAsync(page, pageSize, ct));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<LeaseDraftResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<LeaseDraftResponse>> Get(Guid buildingId, Guid id, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        return Ok(await DraftViews(buildingId, id).SingleOrDefaultAsync(ct) ?? throw DomainException.NotFound());
    }

    [HttpPost]
    [AuditOperation("lease.draft_created", nameof(LeaseDraft))]
    [ProducesResponseType<LeaseDraftResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> Create(Guid buildingId, LeaseDraftRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        if (!await db.Units.AnyAsync(u => u.Id == request.UnitId && u.BuildingId == buildingId, ct))
            throw DomainException.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, request.UnitId, ct);
        var unit = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == request.UnitId && u.BuildingId == buildingId, ct)
            ?? throw DomainException.NotFound();
        LeaseRules.RequireValidRequest(unit, request.From, request.Until);
        var household = await LeaseRules.RequireHouseholdInBuildingAsync(db, request.HouseholdId, buildingId, ct);
        return await SaveDraftAsync(unit, household, request.From, request.Until, request.MonthlyRent, request.Terms, null, false, tx, ct);
    }

    [HttpPost("/api/v1/buildings/{buildingId:guid}/leases/{id:guid}/renewal-drafts")]
    [AuditOperation("lease.renewal_drafted", nameof(Lease))]
    [ProducesResponseType<LeaseDraftResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> Renew(Guid buildingId, Guid id, LeaseRenewalRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        var unitId = await (from lease in db.Leases
                            join propertyUnit in db.Units on lease.UnitId equals propertyUnit.Id
                            where lease.Id == id && propertyUnit.BuildingId == buildingId
                            select (Guid?)propertyUnit.Id).SingleOrDefaultAsync(ct) ?? throw DomainException.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, unitId, ct);
        var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == unitId && u.BuildingId == buildingId, ct);
        var previous = await db.Leases.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id && l.UnitId == unitId, ct)
            ?? throw DomainException.NotFound();
        LeaseRules.RequireValidRequest(unit, request.From, request.Until);
        if (previous.Cancelled)
            throw DomainException.Conflict("renewal_source_cancelled", "A cancelled lease cannot be renewed.");
        if (request.From < previous.Until)
            throw DomainException.Unprocessable("invalid_renewal_start", "Start the renewal on or after the previous lease's exclusive end.");
        var household = await LeaseRules.RequireHouseholdInBuildingAsync(db, previous.HouseholdId, buildingId, ct);
        return await SaveDraftAsync(unit, household, request.From, request.Until, request.MonthlyRent,
            request.Terms, id, request.ContinueMemberships, tx, ct);
    }

    private async Task<IActionResult> SaveDraftAsync(Unit unit, Household household, DateOnly from, DateOnly until,
        decimal monthlyRent, LeaseTermsRequest? terms, Guid? previousLeaseId, bool continueMemberships,
        IDbContextTransaction tx, CancellationToken ct)
    {
        var draft = new LeaseDraft
        {
            UnitId = unit.Id,
            HouseholdId = household.Id,
            From = from,
            Until = until,
            MonthlyRent = decimal.Round(monthlyRent, 4, MidpointRounding.AwayFromZero),
            Currency = terms?.CurrencyCode,
            Deposit = terms?.StoredDeposit,
            Notes = terms?.StoredNotes,
            PreviousLeaseId = previousLeaseId,
            ContinueMemberships = continueMemberships
        };
        db.LeaseDrafts.Add(draft);
        await changes.RecordAsync(previousLeaseId.HasValue ? "lease.renewal_drafted" : "lease.draft_created",
            draft.Id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/buildings/{unit.BuildingId}/lease-drafts/{draft.Id}",
            new LeaseDraftResponse(draft.Id, unit.Id, household.Id, draft.From, draft.Until, draft.MonthlyRent,
                unit.Number, household.Name, draft.Currency, draft.Deposit, draft.Notes, draft.CancelledAt, previousLeaseId,
                draft.ContinueMemberships));
    }

    [HttpPost("{id:guid}/activate")]
    [AuditOperation("lease.activated", nameof(LeaseDraft))]
    [ProducesResponseType<Lease>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Activate(Guid buildingId, Guid id, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        var candidate = await DraftViews(buildingId, id).SingleOrDefaultAsync(ct) ?? throw DomainException.NotFound();
        var unitId = candidate.UnitId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (candidate.ContinueMemberships)
            await LeaseRules.LockBuildingAsync(db, buildingId, ct);
        await LeaseRules.LockUnitAsync(db, unitId, ct);
        var unit = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == unitId && u.BuildingId == buildingId, ct)
            ?? throw DomainException.NotFound();
        var draft = await db.LeaseDrafts.SingleOrDefaultAsync(d => d.Id == id && d.UnitId == unitId, ct)
            ?? throw DomainException.NotFound();
        RequireUncancelled(draft);
        LeaseRules.RequireValidRequest(unit, draft.From, draft.Until);
        await LeaseRules.RequireHouseholdInBuildingAsync(db, draft.HouseholdId, buildingId, ct);
        Lease? previous = null;
        if (draft.PreviousLeaseId is { } previousId)
            previous = await db.Leases.AsNoTracking().SingleOrDefaultAsync(l => l.Id == previousId &&
                l.UnitId == draft.UnitId && l.HouseholdId == draft.HouseholdId && !l.Cancelled && l.Until <= draft.From, ct)
                ?? throw DomainException.Conflict("renewal_source_changed",
                    "The previous lease is cancelled or now ends after this renewal starts. Review its terms and create a new draft.");
        await LeaseRules.RequireNoOverlapUnderUnitLockAsync(db, unitId, draft.From, draft.Until, ct);
        if (draft.ContinueMemberships && previous is not null)
            await ContinueMembershipsAsync(draft, previous.Until, buildingId, ct);
        var lease = new Lease
        {
            Id = draft.Id,
            UnitId = unitId,
            HouseholdId = draft.HouseholdId,
            From = draft.From,
            Until = draft.Until,
            MonthlyRent = draft.MonthlyRent,
            Currency = draft.Currency,
            Deposit = draft.Deposit,
            Notes = draft.Notes,
            PreviousLeaseId = draft.PreviousLeaseId
        };
        db.Leases.Add(lease);
        db.LeaseDrafts.Remove(draft);
        await changes.RecordAsync("lease.activated", lease.Id, buildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/leases/{lease.Id}", lease);
    }

    private async Task ContinueMembershipsAsync(LeaseDraft draft, DateOnly previousEnd, Guid buildingId, CancellationToken ct)
    {
        var people = await db.Members
            .Where(m => m.HouseholdId == draft.HouseholdId && m.Until == previousEnd && m.From < previousEnd &&
                db.People.Any(p => p.Id == m.PersonId && p.DeletedAt == null) &&
                !db.Members.Any(next => next.HouseholdId == m.HouseholdId && next.PersonId == m.PersonId &&
                    next.From < draft.Until && (next.Until == null || next.Until > draft.From)))
            .Select(m => m.PersonId).Distinct().OrderBy(id => id).ToListAsync(ct);
        foreach (var personId in people)
        {
            if (await access.TryLockActivePersonAsync(personId, ct) is null) continue;
            var membership = new HouseholdMember
            {
                HouseholdId = draft.HouseholdId,
                PersonId = personId,
                From = draft.From,
                Until = draft.Until
            };
            db.Members.Add(membership);
            await changes.RecordAsync("household.member_added", membership.Id, buildingId, ct);
        }
    }

    [HttpPost("{id:guid}/cancel")]
    [AuditOperation("lease.draft_cancelled", nameof(LeaseDraft))]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Cancel(Guid buildingId, Guid id, CancellationToken ct)
    {
        await access.RequireManagerAsync(buildingId, ct);
        var candidate = await DraftViews(buildingId, id).SingleOrDefaultAsync(ct) ?? throw DomainException.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, candidate.UnitId, ct);
        var draft = await db.LeaseDrafts.SingleOrDefaultAsync(d => d.Id == id && d.UnitId == candidate.UnitId, ct)
            ?? throw DomainException.NotFound();
        RequireUncancelled(draft);
        draft.CancelledAt = time.GetUtcNow();
        await changes.RecordAsync("lease.draft_cancelled", draft.Id, buildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return NoContent();
    }

    private static void RequireUncancelled(LeaseDraft draft)
    {
        if (draft.CancelledAt is not null)
            throw DomainException.Conflict("lease_draft_cancelled", "The lease draft is already cancelled.");
    }

    private IQueryable<LeaseDraftResponse> DraftViews(Guid buildingId, Guid? id = null) =>
        from draft in db.LeaseDrafts.AsNoTracking()
        join unit in db.Units on draft.UnitId equals unit.Id
        join household in db.Households on draft.HouseholdId equals household.Id
        where unit.BuildingId == buildingId && (id == null || draft.Id == id)
        orderby draft.CancelledAt != null, unit.Number, draft.From, draft.Id
        select new LeaseDraftResponse(draft.Id, draft.UnitId, draft.HouseholdId, draft.From, draft.Until,
            draft.MonthlyRent, unit.Number, household.Name, draft.Currency, draft.Deposit, draft.Notes,
            draft.CancelledAt, draft.PreviousLeaseId, draft.ContinueMemberships);
}

public sealed record LeaseDraftRequest([property: JsonRequired] Guid UnitId, [property: JsonRequired] Guid HouseholdId,
    [property: JsonRequired] DateOnly From, [property: JsonRequired] DateOnly Until,
    [property: JsonRequired][Range(typeof(decimal), "0", "100000000")] decimal MonthlyRent,
    LeaseTermsRequest? Terms = null);
public sealed record LeaseDraftResponse(Guid Id, Guid UnitId, Guid HouseholdId, DateOnly From, DateOnly Until,
    decimal MonthlyRent, string UnitNumber, string HouseholdName, string? Currency, decimal? Deposit, string? Notes,
    DateTimeOffset? CancelledAt, Guid? PreviousLeaseId, bool ContinueMemberships);
public sealed record LeaseRenewalRequest([property: JsonRequired] DateOnly From, [property: JsonRequired] DateOnly Until,
    [property: JsonRequired] [Range(typeof(decimal), LeaseRenewalRequest.MinimumRent, LeaseRenewalRequest.MaximumRent)]
    decimal MonthlyRent, LeaseTermsRequest? Terms = null)
{
    internal const string MinimumRent = "0";
    internal const string MaximumRent = "100000000";
    public bool ContinueMemberships { get; init; }
}
