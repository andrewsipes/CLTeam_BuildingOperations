using System.ComponentModel.DataAnnotations;
using System.Globalization;
using BuildingOperations.Modules.Billing;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Properties;

[ApiController, Route("api/v1/buildings/{buildingId:guid}/units/{unitId:guid}")]
public sealed class UnitDetailsController(OperationsDbContext db, Access access) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<UnitDetailResponse>> Get(Guid buildingId, Guid unitId, CancellationToken ct)
    {
        var unit = await VisibleUnitAsync(buildingId, unitId, ct);
        var staff = await access.IsPropertyEditorAsync(buildingId, ct);
        var own = await (await access.ResidentUnitsAsync(ct)).AnyAsync(u => u.Id == unitId, ct);
        var leases = await access.ReadableLeasesAsync(unit, ct);
        var canReadLease = staff || await leases.AnyAsync(ct);
        var canReadStatements = await CanReadStatementsAsync(unit, ct);
        var canReadHistory = canReadLease || await (await OwnershipsAsync(unit, ct)).AnyAsync(ct);
        var today = access.Today;
        var lease = unit.IsCommonSpace ? null : await leases.Where(l => !l.Cancelled && l.From <= today && l.Until > today)
            .OrderByDescending(l => l.From).ThenBy(l => l.Id)
            .Select(l => new UnitCurrentLease(l.Id, l.From, l.Until, l.MonthlyRent, l.Currency, l.Deposit))
            .FirstOrDefaultAsync(ct);
        UnitOccupancy? occupancy = null;
        if (!unit.IsCommonSpace && (staff || own))
            occupancy = await db.Occupancies.AnyAsync(o => o.From <= today && (o.Until == null || o.Until > today) &&
                db.Leases.Any(l => l.Id == o.LeaseId && l.UnitId == unitId && !l.Cancelled &&
                    l.From <= today && l.Until > today), ct) ? UnitOccupancy.Occupied : UnitOccupancy.Vacant;
        var work = (await access.WorkOrdersAsync(ct)).Where(w => w.UnitId == unitId);
        var operation = unit.UnavailableReason != null ? UnitOperation.Unavailable :
            await work.AnyAsync(w => w.Status == WorkStatus.InProgress, ct) ? UnitOperation.UnderMaintenance :
            await work.AnyAsync(w => w.Status != WorkStatus.Resolved && w.Status != WorkStatus.Closed &&
                w.Status != WorkStatus.Cancelled, ct) ? UnitOperation.OpenIssue : UnitOperation.Normal;
        return Ok(new UnitDetailResponse(unit.Id, unit.Number, unit.Type, unit.Area, unit.Rooms, unit.IsCommonSpace,
            await db.Buildings.Where(b => b.Id == buildingId).Select(b => b.Name).SingleAsync(ct),
            await db.Floors.Where(f => f.Id == unit.FloorId).Select(f => f.Name).SingleAsync(ct),
            unit.DeletedAt != null, occupancy, operation, lease,
            new UnitDetailPermissions(canReadLease, staff || own, canReadStatements, canReadHistory)));
    }

    [HttpGet("work-orders")]
    public async Task<ActionResult<Page<UnitWorkOrder>>> WorkOrders(Guid buildingId, Guid unitId, CancellationToken ct,
        bool past = false, int page = 1, int pageSize = 25)
    {
        await VisibleUnitAsync(buildingId, unitId, ct);
        var query = (await access.WorkOrdersAsync(ct)).AsNoTracking().Where(w => w.UnitId == unitId &&
            (w.Status == WorkStatus.Resolved || w.Status == WorkStatus.Closed || w.Status == WorkStatus.Cancelled) == past);
        return Ok(await query.OrderByDescending(w => w.CreatedAt).ThenBy(w => w.Id)
            .Select(w => new UnitWorkOrder(w.Id, w.Title, w.Status, w.Priority, w.CreatedAt, w.DueAt))
            .PageAsync(page, pageSize, ct));
    }

    [HttpGet("meters")]
    public async Task<ActionResult<Page<UnitMeter>>> Meters(Guid buildingId, Guid unitId, CancellationToken ct,
        int page = 1, int pageSize = 25)
    {
        var unit = await VisibleUnitAsync(buildingId, unitId, ct);
        if (!await access.IsPropertyEditorAsync(buildingId, ct) &&
            !await (await access.ResidentUnitsAsync(ct)).AnyAsync(u => u.Id == unitId, ct))
            throw DomainException.Forbidden();
        var readings = MeterReadQueries.EffectiveReadings(db);
        return Ok(await db.Meters.AsNoTracking().Where(m => m.BuildingId == unit.BuildingId && m.UnitId == unitId)
            .OrderBy(m => m.SerialNumber).ThenBy(m => m.Id).Select(m => new UnitMeter(m.Id, m.SerialNumber, m.Utility,
                m.RetiredOn, readings.Where(r => r.MeterId == m.Id).OrderByDescending(r => r.Date).ThenBy(r => r.Id)
                    .Take(5).Select(r => new UnitRecentReading(r.Id, r.Date, r.Value, r.CorrectionSequence > 0)).ToList()))
            .PageAsync(page, pageSize, ct));
    }

    [HttpGet("statements")]
    public async Task<ActionResult<Page<UnitStatement>>> Statements(Guid buildingId, Guid unitId, CancellationToken ct,
        int page = 1, int pageSize = 25)
    {
        var unit = await VisibleUnitAsync(buildingId, unitId, ct);
        var query = (await access.StatementsAsync(ct)).AsNoTracking().Where(s => s.UnitId == unitId);
        if (!await CanReadStatementsAsync(unit, ct)) throw DomainException.Forbidden();
        var summaries = from statement in query
                        join run in db.BillingRuns on statement.BillingRunId equals run.Id
                        orderby run.IssuedAt descending, statement.Id
                        select new UnitStatement(statement.Id, run.From, run.Until, run.IssuedAt, run.DueDate,
                            statement.Total + (db.StatementAdjustments.Where(a => a.StatementId == statement.Id)
                                .Sum(a => (decimal?)a.Amount) ?? 0m), db.Payments.Where(p => p.StatementId == statement.Id)
                                .Sum(p => (decimal?)p.Amount) ?? 0m, statement.Overdue);
        return Ok(await summaries.PageAsync(page, pageSize, ct));
    }

    [HttpGet("history")]
    public async Task<ActionResult<Page<UnitHistoryRecord>>> History(Guid buildingId, Guid unitId, CancellationToken ct,
        int page = 1, int pageSize = 25)
    {
        var unit = await VisibleUnitAsync(buildingId, unitId, ct);
        var staff = await access.IsPropertyEditorAsync(buildingId, ct);
        var leases = await access.ReadableLeasesAsync(unit, ct);
        var owners = await OwnershipsAsync(unit, ct);
        if (!staff && !await leases.AnyAsync(ct) && !await owners.AnyAsync(ct)) throw DomainException.Forbidden();
        var history = leases.Select(l => new { l.Id, Kind = "Lease", l.From, Until = (DateOnly?)l.Until, l.Cancelled })
            .Concat(owners.Select(o => new { o.Id, Kind = "Ownership", o.From, o.Until, Cancelled = false }))
            .Concat(db.Occupancies.AsNoTracking().Where(o => staff &&
                db.Leases.Any(l => l.Id == o.LeaseId && l.UnitId == unitId))
                .Select(o => new { o.Id, Kind = "Occupancy", o.From, o.Until, Cancelled = false }));
        return Ok(await history.OrderByDescending(h => h.From).ThenBy(h => h.Kind).ThenBy(h => h.Id)
            .Select(h => new UnitHistoryRecord(h.Id, h.Kind, h.From, h.Until, h.Cancelled))
            .PageAsync(page, pageSize, ct));
    }

    [HttpGet("occupancy-history")]
    [ProducesResponseType<Page<UnitOccupancyPerson>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<Page<UnitOccupancyPerson>>> OccupancyHistory(Guid buildingId, Guid unitId,
        [FromQuery, Required] string on, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var unit = await VisibleUnitAsync(buildingId, unitId, ct);
        await access.RequireBuildingReaderAsync(buildingId, ct);
        if (!DateOnly.TryParseExact(on, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var selectedDate))
            throw new DomainException(400, "invalid_date", "Use a calendar date in yyyy-MM-dd format.");

        var occupants = from lease in db.Leases
                        join occupancy in db.Occupancies on lease.Id equals occupancy.LeaseId
                        join member in db.Members on lease.HouseholdId equals member.HouseholdId
                        where !unit.IsCommonSpace && lease.UnitId == unitId && !lease.Cancelled &&
                              lease.From <= selectedDate && selectedDate < lease.Until &&
                              occupancy.From <= selectedDate && (occupancy.Until == null || selectedDate < occupancy.Until) &&
                              member.From <= selectedDate && (member.Until == null || selectedDate < member.Until)
                        select member.PersonId;
        var owners = db.Ownerships.Where(o => o.UnitId == unitId && o.From <= selectedDate &&
            (o.Until == null || selectedDate < o.Until)).Select(o => o.PersonId);
        var people = db.People.AsNoTracking().Select(p => new
        {
            p.Id,
            DisplayName = p.DeletedAt == null ? p.DisplayName : "Archived person",
            IsOccupant = occupants.Contains(p.Id),
            IsOwner = owners.Contains(p.Id)
        });
        return Ok(await people.Where(p => p.IsOccupant || p.IsOwner).OrderBy(p => p.DisplayName).ThenBy(p => p.Id)
            .Select(p => new UnitOccupancyPerson(p.Id, p.DisplayName, p.IsOccupant, p.IsOwner))
            .PageAsync(page, pageSize, ct));
    }

    private async Task<Unit> VisibleUnitAsync(Guid buildingId, Guid unitId, CancellationToken ct)
    {
        if (!await (await access.BuildingsAsync(ct)).AnyAsync(b => b.Id == buildingId, ct))
            throw DomainException.NotFound();
        var unit = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == unitId && u.BuildingId == buildingId, ct)
            ?? throw DomainException.NotFound();
        if (unit.DeletedAt != null && !await access.IsPropertyEditorAsync(buildingId, ct) &&
            !await (await access.ReadableLeasesAsync(unit, ct)).AnyAsync(ct) &&
            !await (await OwnershipsAsync(unit, ct)).AnyAsync(ct) &&
            !await (await access.WorkOrdersAsync(ct)).AnyAsync(w => w.UnitId == unitId, ct) &&
            !await (await access.StatementsAsync(ct)).AnyAsync(s => s.UnitId == unitId, ct))
            throw DomainException.NotFound();
        return unit;
    }

    private async Task<IQueryable<UnitOwnership>> OwnershipsAsync(Unit unit, CancellationToken ct)
    {
        var query = db.Ownerships.AsNoTracking().Where(o => o.UnitId == unit.Id);
        if (await access.IsPropertyEditorAsync(unit.BuildingId, ct)) return query;
        var user = await access.AccountAsync(ct);
        return query.Where(o => o.PersonId == user.PersonId && db.Roles.Any(r => r.UserAccountId == user.Id &&
            r.Role == Role.Resident && r.BuildingId == unit.BuildingId));
    }

    private async Task<bool> CanReadStatementsAsync(Unit unit, CancellationToken ct)
    {
        if (await access.IsPropertyEditorAsync(unit.BuildingId, ct) ||
            await (await access.StatementsAsync(ct)).AnyAsync(s => s.UnitId == unit.Id, ct)) return true;
        if (!await (await access.ResidentUnitsAsync(ct)).AnyAsync(u => u.Id == unit.Id, ct)) return false;
        var today = access.Today;
        return await (await access.ReadableLeasesAsync(unit, ct))
            .AnyAsync(l => !l.Cancelled && l.From <= today && l.Until > today, ct);
    }
}

public sealed record UnitDetailPermissions(bool Lease, bool Meters, bool Statements, bool History);
public sealed record UnitCurrentLease(Guid Id, DateOnly From, DateOnly Until, decimal MonthlyRent, string? Currency, decimal? Deposit);
public sealed record UnitDetailResponse(Guid Id, string Number, UnitType? Type, decimal Area, int? Rooms, bool IsCommonSpace,
    string BuildingName, string FloorName, bool Archived, UnitOccupancy? Occupancy, UnitOperation OperationalState,
    UnitCurrentLease? CurrentLease, UnitDetailPermissions Permissions);
public sealed record UnitWorkOrder(Guid Id, string Title, WorkStatus Status, Priority Priority, DateTimeOffset CreatedAt, DateTimeOffset DueAt);
public sealed record UnitRecentReading(Guid Id, DateOnly Date, decimal Value, bool Corrected);
public sealed record UnitMeter(Guid Id, string SerialNumber, string Utility, DateOnly? RetiredOn, List<UnitRecentReading> RecentReadings);
public sealed record UnitStatement(Guid Id, DateOnly From, DateOnly Until, DateTimeOffset IssuedAt, DateOnly DueDate,
    decimal Total, decimal Paid, bool Overdue);
public sealed record UnitHistoryRecord(Guid Id, string Kind, DateOnly From, DateOnly? Until, bool Cancelled);
public sealed record UnitOccupancyPerson(Guid Id, string DisplayName, bool IsOccupant, bool IsOwner);
