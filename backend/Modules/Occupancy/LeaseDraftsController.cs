using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Occupancy;

[ApiController, Route("api/v1/buildings/{buildingId:guid}/lease-drafts")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class LeaseDraftsController(OperationsDbContext db, Access access, Changes changes) : ControllerBase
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
        var draft = new LeaseDraft
        {
            UnitId = unit.Id, HouseholdId = household.Id, From = request.From, Until = request.Until,
            MonthlyRent = decimal.Round(request.MonthlyRent, 4, MidpointRounding.AwayFromZero)
        };
        db.LeaseDrafts.Add(draft);
        await changes.RecordAsync("lease.draft_created", draft.Id, buildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/buildings/{buildingId}/lease-drafts/{draft.Id}",
            new LeaseDraftResponse(draft.Id, unit.Id, household.Id, draft.From, draft.Until, draft.MonthlyRent, unit.Number, household.Name));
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
        await LeaseRules.LockUnitAsync(db, unitId, ct);
        var unit = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == unitId && u.BuildingId == buildingId, ct)
            ?? throw DomainException.NotFound();
        var draft = await db.LeaseDrafts.SingleOrDefaultAsync(d => d.Id == id && d.UnitId == unitId, ct)
            ?? throw DomainException.NotFound();
        LeaseRules.RequireValidRequest(unit, draft.From, draft.Until);
        await LeaseRules.RequireHouseholdInBuildingAsync(db, draft.HouseholdId, buildingId, ct);
        await LeaseRules.RequireNoOverlapUnderUnitLockAsync(db, unitId, draft.From, draft.Until, ct);
        var lease = new Lease
        {
            Id = draft.Id, UnitId = unitId, HouseholdId = draft.HouseholdId, From = draft.From,
            Until = draft.Until, MonthlyRent = draft.MonthlyRent
        };
        db.Leases.Add(lease);
        db.LeaseDrafts.Remove(draft);
        await changes.RecordAsync("lease.activated", lease.Id, buildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/leases/{lease.Id}", lease);
    }

    private IQueryable<LeaseDraftResponse> DraftViews(Guid buildingId, Guid? id = null) =>
        from draft in db.LeaseDrafts.AsNoTracking()
        join unit in db.Units on draft.UnitId equals unit.Id
        join household in db.Households on draft.HouseholdId equals household.Id
        where unit.BuildingId == buildingId && (id == null || draft.Id == id)
        orderby unit.Number, draft.From, draft.Id
        select new LeaseDraftResponse(draft.Id, draft.UnitId, draft.HouseholdId, draft.From, draft.Until,
            draft.MonthlyRent, unit.Number, household.Name);
}

public sealed record LeaseDraftRequest([property: JsonRequired] Guid UnitId, [property: JsonRequired] Guid HouseholdId,
    [property: JsonRequired] DateOnly From, [property: JsonRequired] DateOnly Until,
    [property: JsonRequired] [Range(typeof(decimal), "0", "100000000")] decimal MonthlyRent);
public sealed record LeaseDraftResponse(Guid Id, Guid UnitId, Guid HouseholdId, DateOnly From, DateOnly Until,
    decimal MonthlyRent, string UnitNumber, string HouseholdName);
