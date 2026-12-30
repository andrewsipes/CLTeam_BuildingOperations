using System.ComponentModel.DataAnnotations;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Properties;

[ApiController, Route("api/v1/buildings")]
public sealed class PropertiesController(OperationsDbContext db, Access access, Changes changes, ReadCache cache, TimeProvider time)
    : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<Page<Building>>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> List(CancellationToken ct, int page = 1, int pageSize = 25, string? search = null)
    {
        var query = await access.BuildingsAsync(ct);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(b => b.Name.Contains(search));
        return Ok(await query.OrderBy(b => b.Name).ThenBy(b => b.Id).PageAsync(page, pageSize, ct));
    }

    [HttpPost]
    [ProducesResponseType<Building>(StatusCodes.Status201Created, "application/json")]
    public async Task<IActionResult> Create(BuildingRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        var building = new Building
        {
            Name = request.Name.Trim(),
            Address = request.Address.Trim(),
            Contact = request.Contact?.Trim() ?? "",
            Status = request.Status ?? BuildingStatus.Active
        };
        db.Buildings.Add(building);
        await changes.RecordAsync("building.created", building.Id, building.Id, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/buildings/{building.Id}", building);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<Building>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var building = await (await access.BuildingsAsync(ct)).SingleOrDefaultAsync(b => b.Id == id, ct)
            ?? throw DomainException.NotFound();
        await access.RequireBuildingReaderAsync(id, ct);
        return Ok(building);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType<Building>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, BuildingRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        var building = await db.Buildings.FindAsync([id], ct) ?? throw DomainException.NotFound();
        building.Name = request.Name.Trim();
        building.Address = request.Address.Trim();
        if (request.Contact is not null) building.Contact = request.Contact.Trim();
        if (request.Status is { } status) building.Status = status;
        await changes.RecordAsync("building.updated", id, id, ct);
        await changes.SaveAsync(ct);
        return Ok(building);
    }

    [HttpPost("{id:guid}/floors")]
    [ProducesResponseType<Floor>(StatusCodes.Status201Created)]
    public async Task<IActionResult> AddFloor(Guid id, FloorRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        if (!await db.Buildings.AnyAsync(b => b.Id == id, ct)) throw DomainException.NotFound();
        var floor = new Floor { BuildingId = id, Name = request.Name.Trim(), Number = request.Number };
        db.Floors.Add(floor);
        await changes.RecordAsync("floor.created", floor.Id, id, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/buildings/{id}/floors/{floor.Id}", floor);
    }

    [HttpPost("{id:guid}/units")]
    [ProducesResponseType<Unit>(StatusCodes.Status201Created)]
    public async Task<IActionResult> AddUnit(Guid id, UnitRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, id, ct);
        if (!await db.Floors.AnyAsync(f => f.Id == request.FloorId && f.BuildingId == id, ct))
            throw DomainException.NotFound();
        LayoutRules.RequireSize(LayoutRules.HasFixedSize(request.IsCommonSpace, request.Number), request.Width, request.Height);
        var bounds = LayoutBounds.From(request.X, request.Y, request.Width, request.Height);
        await LayoutRules.RequireNoOverlapAsync(db, id, request.FloorId, bounds, ct);
        var unit = new Unit
        {
            BuildingId = id,
            FloorId = request.FloorId,
            Number = request.Number.Trim(),
            Area = request.Area,
            Type = request.IsCommonSpace ? null : request.Type ?? UnitType.Apartment,
            Rooms = request.IsCommonSpace ? null : request.Rooms ?? 0,
            X = request.X,
            Y = request.Y,
            Width = request.Width,
            Height = request.Height,
            IsCommonSpace = request.IsCommonSpace
        };
        bounds.Apply(unit);
        db.Units.Add(unit);
        await changes.RecordAsync("unit.created", unit.Id, id, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/buildings/{id}/units/{unit.Id}", unit);
    }

    [HttpGet("{id:guid}/map")]
    [ProducesResponseType<PropertyMap>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Map(Guid id, CancellationToken ct)
    {
        if (!await (await access.BuildingsAsync(ct)).AnyAsync(b => b.Id == id, ct))
            throw DomainException.NotFound();
        var staff = await access.IsPropertyEditorAsync(id, ct);
        var visibleWork = await access.WorkOrdersAsync(ct);
        // Geometry is shared; live statuses are scoped to this caller and never contain personal data.
        var geometry = await cache.GetAsync(ReadCacheTarget.MapGeometry, id.ToString(), async () => new
        {
            Floors = await db.Floors.AsNoTracking().Where(f => f.BuildingId == id)
                .OrderBy(f => f.Number).ToListAsync(ct),
            Units = await db.Units.AsNoTracking().Where(u => u.BuildingId == id && u.DeletedAt == null)
                .OrderBy(u => u.Number).Select(u => new Unit
                {
                    Id = u.Id,
                    Version = u.Version,
                    BuildingId = u.BuildingId,
                    FloorId = u.FloorId,
                    Number = u.Number,
                    Area = u.Area,
                    Type = u.Type,
                    Rooms = u.Rooms,
                    X = u.X,
                    Y = u.Y,
                    Width = u.Width,
                    Height = u.Height,
                    IsCommonSpace = u.IsCommonSpace
                }).ToListAsync(ct),
            Features = await db.LayoutFeatures.AsNoTracking().Where(f => f.BuildingId == id)
                .OrderBy(f => f.Id).ToListAsync(ct)
        });
        var units = await db.Units.AsNoTracking().Where(u => u.BuildingId == id && u.DeletedAt == null)
            .Select(u => new { u.Id, u.IsCommonSpace, Unavailable = u.UnavailableReason != null }).ToListAsync(ct);
        var today = access.Today;
        var occupied = staff ? await (from o in db.Occupancies
                                      join l in db.Leases on o.LeaseId equals l.Id
                                      join u in db.Units on l.UnitId equals u.Id
                                      where u.BuildingId == id && u.DeletedAt == null && !u.IsCommonSpace && !l.Cancelled &&
                                          l.From <= today && l.Until > today && o.From <= today &&
                                          (o.Until == null || o.Until > today)
                                      select u.Id).Distinct().ToListAsync(ct) : [];
        var work = await visibleWork.Where(w => w.BuildingId == id && db.Units.Any(u => u.Id == w.UnitId && u.DeletedAt == null) && w.Status != WorkStatus.Resolved &&
            w.Status != WorkStatus.Closed && w.Status != WorkStatus.Cancelled)
            .Select(w => new { w.UnitId, w.Status }).Distinct().ToListAsync(ct);
        var open = work.Select(w => w.UnitId).ToHashSet();
        var maintenance = work.Where(w => w.Status == WorkStatus.InProgress).Select(w => w.UnitId).ToHashSet();
        var occupiedIds = occupied.ToHashSet();
        var statuses = units.Select(u => new UnitStatus(u.Id,
            staff && !u.IsCommonSpace ? occupiedIds.Contains(u.Id) ? UnitOccupancy.Occupied : UnitOccupancy.Vacant : null,
            u.Unavailable ? UnitOperation.Unavailable : maintenance.Contains(u.Id) ? UnitOperation.UnderMaintenance :
                open.Contains(u.Id) ? UnitOperation.OpenIssue : UnitOperation.Normal)).ToList();
        return Ok(new PropertyMap(geometry.Floors, geometry.Units, staff ? occupied : null, open.ToList(), statuses, geometry.Features));
    }

    [HttpGet("{id:guid}/units/{unitId:guid}/availability")]
    [ProducesResponseType<UnitAvailability>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Availability(Guid id, Guid unitId, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        var unit = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == unitId && u.BuildingId == id && u.DeletedAt == null, ct)
            ?? throw DomainException.NotFound();
        return Ok(new UnitAvailability(unit.Id, unit.UnavailableReason != null, unit.UnavailableReason, unit.Version));
    }

    [HttpPut("{id:guid}/units/{unitId:guid}/availability")]
    [ProducesResponseType<UnitAvailability>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAvailability(Guid id, Guid unitId, UnitAvailabilityRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(id, ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == unitId && u.BuildingId == id, ct)
            ?? throw DomainException.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, id, ct);
        await LeaseRules.LockUnitAsync(db, unitId, ct);
        await db.Entry(unit).ReloadAsync(ct);
        UnitLifecycle.RequireActive(unit);
        if (request.IsUnavailable == true && string.IsNullOrWhiteSpace(request.Reason) ||
            request.IsUnavailable == false && !string.IsNullOrEmpty(request.Reason))
            throw DomainException.Unprocessable("invalid_availability", "Provide a reason when unavailable; clear the reason when restoring availability.");
        db.Entry(unit).Property(u => u.Version).OriginalValue = request.Version;
        unit.UnavailableReason = request.IsUnavailable == true ? request.Reason!.Trim() : null;
        db.Entry(unit).Property(u => u.UnavailableReason).IsModified = true;
        await changes.RecordAsync("unit.availability_updated", unit.Id, id, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(new UnitAvailability(unit.Id, unit.UnavailableReason != null, unit.UnavailableReason, unit.Version));
    }

    [HttpPut("{id:guid}/floors/{floorId:guid}")]
    [ProducesResponseType<Floor>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateFloor(Guid id, Guid floorId, FloorRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        var floor = await db.Floors.SingleOrDefaultAsync(f => f.Id == floorId && f.BuildingId == id, ct) ?? throw DomainException.NotFound();
        floor.Number = request.Number;
        floor.Name = request.Name.Trim();
        await changes.RecordAsync("floor.updated", floor.Id, id, ct);
        await changes.SaveAsync(ct);
        return Ok(floor);
    }

    [HttpPut("{id:guid}/units/{unitId:guid}")]
    [ProducesResponseType<Unit>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateUnit(Guid id, Guid unitId, UnitRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        if (!await db.Units.AnyAsync(u => u.Id == unitId && u.BuildingId == id, ct))
            throw DomainException.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, id, ct);
        await LeaseRules.LockUnitAsync(db, unitId, ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == unitId && u.BuildingId == id, ct) ?? throw DomainException.NotFound();
        UnitLifecycle.RequireActive(unit);
        LayoutRules.RequireSize(LayoutRules.HasFixedSize(request.IsCommonSpace, request.Number), request.Width, request.Height);
        if (!await db.Floors.AnyAsync(f => f.Id == request.FloorId && f.BuildingId == id, ct)) throw DomainException.NotFound();
        if (unit.IsCommonSpace != request.IsCommonSpace &&
            (await db.Leases.AnyAsync(l => l.UnitId == unitId, ct) || await db.LeaseDrafts.AnyAsync(l => l.UnitId == unitId, ct) ||
             await db.Meters.AnyAsync(m => m.UnitId == unitId, ct) ||
             await db.WorkOrders.AnyAsync(w => w.UnitId == unitId, ct) || await db.Ownerships.AnyAsync(o => o.UnitId == unitId, ct) ||
             await db.Statements.AnyAsync(s => s.UnitId == unitId, ct)))
            throw DomainException.Conflict("unit_in_use", "Cannot change unit/common-area classification after draft, ownership, lease, meter, repair, or billing history references the unit.");
        var bounds = LayoutBounds.From(request.X, request.Y, request.Width, request.Height);
        if (unit.FloorId != request.FloorId || bounds != new LayoutBounds(unit.X, unit.Y, unit.Width, unit.Height))
            await LayoutRules.RequireNoOverlapAsync(db, id, request.FloorId, bounds, ct, excludingUnit: unitId);
        unit.FloorId = request.FloorId;
        unit.Number = request.Number.Trim();
        unit.Area = request.Area;
        unit.Type = request.IsCommonSpace ? null : request.Type ?? unit.Type;
        unit.Rooms = request.IsCommonSpace ? null : request.Rooms ?? unit.Rooms;
        bounds.Apply(unit);
        unit.IsCommonSpace = request.IsCommonSpace;
        await changes.RecordAsync("unit.updated", unit.Id, id, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(unit);
    }

    [HttpGet("{id:guid}/units")]
    [ProducesResponseType<Page<Unit>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Units(Guid id, CancellationToken ct, int page = 1, int pageSize = 25, bool includeArchived = false,
        [StringLength(200)] string? search = null, Guid? floorId = null, bool? isCommonSpace = null,
        [RegularExpression("^(number|number-desc|area|area-desc)$")] string sort = "number")
    {
        if (!await (await access.BuildingsAsync(ct)).AnyAsync(b => b.Id == id, ct)) throw DomainException.NotFound();
        await access.RequireBuildingReaderAsync(id, ct);
        var units = db.Units.AsNoTracking().Where(u => u.BuildingId == id && (includeArchived || u.DeletedAt == null));
        if (floorId is { } floor) units = units.Where(u => u.FloorId == floor);
        if (isCommonSpace is { } common) units = units.Where(u => u.IsCommonSpace == common);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var value = search.Trim();
            var type = Enum.TryParse<UnitType>(value, true, out var parsed) ? parsed : (UnitType?)null;
            units = units.Where(u => u.Number.Contains(value) || (type != null && u.Type == type));
        }
        var ordered = sort switch
        {
            "number-desc" => units.OrderByDescending(u => u.Number).ThenBy(u => u.Id),
            "area" => units.OrderBy(u => u.Area).ThenBy(u => u.Id),
            "area-desc" => units.OrderByDescending(u => u.Area).ThenBy(u => u.Id),
            _ => units.OrderBy(u => u.Number).ThenBy(u => u.Id)
        };
        return Ok(await ordered.PageAsync(page, pageSize, ct));
    }

    [HttpGet("{id:guid}/maintenance-units")]
    public async Task<IActionResult> MaintenanceUnits(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var units = db.Units.AsNoTracking().Where(u => u.BuildingId == id && u.DeletedAt == null);
        if (!await access.IsPropertyEditorAsync(id, ct))
        {
            var own = (await access.ResidentUnitsAsync(ct)).Where(u => u.BuildingId == id);
            units = units.Where(u => own.Any() && (u.IsCommonSpace || own.Any(o => o.Id == u.Id)));
        }
        return Ok(await units.OrderBy(u => u.Number).ThenBy(u => u.Id).PageAsync(page, pageSize, ct));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, VersionRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        var building = await db.Buildings.FindAsync([id], ct) ?? throw DomainException.NotFound();
        if (await db.Floors.AnyAsync(f => f.BuildingId == id, ct) || await db.Roles.AnyAsync(r => r.BuildingId == id, ct) ||
            await db.People.AnyAsync(p => p.BuildingId == id, ct) || await db.Households.AnyAsync(h => h.BuildingId == id, ct) ||
            await db.Meters.AnyAsync(m => m.BuildingId == id, ct) || await db.Tariffs.AnyAsync(t => t.BuildingId == id, ct) ||
            await db.BillingRuns.AnyAsync(r => r.BuildingId == id, ct) || await db.Announcements.AnyAsync(a => a.BuildingId == id, ct))
            throw DomainException.Conflict("building_in_use", "Only an unused building can be deleted. Existing roles and operational history are retained.");
        db.Entry(building).Property(b => b.Version).OriginalValue = request.Version;
        db.Buildings.Remove(building);
        await changes.RecordAsync("building.deleted", id, id, ct);
        await changes.SaveAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}/floors/{floorId:guid}")]
    public async Task<IActionResult> DeleteFloor(Guid id, Guid floorId, VersionRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        var floor = await db.Floors.SingleOrDefaultAsync(f => f.Id == floorId && f.BuildingId == id, ct) ?? throw DomainException.NotFound();
        if (await db.Units.AnyAsync(u => u.FloorId == floorId, ct) || await db.Announcements.AnyAsync(a => a.FloorId == floorId, ct) ||
            await db.LayoutFeatures.AnyAsync(f => f.FloorId == floorId, ct))
            throw DomainException.Conflict("floor_in_use", "Only a floor without units, layout features or announcement history can be deleted.");
        db.Entry(floor).Property(f => f.Version).OriginalValue = request.Version;
        db.Floors.Remove(floor);
        await changes.RecordAsync("floor.deleted", floorId, id, ct);
        await changes.SaveAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}/units/{unitId:guid}")]
    public async Task<IActionResult> DeleteUnit(Guid id, Guid unitId, VersionRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, id, ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == unitId && u.BuildingId == id, ct) ?? throw DomainException.NotFound();
        await LeaseRules.LockUnitAsync(db, unitId, ct);
        await db.Entry(unit).ReloadAsync(ct);
        UnitLifecycle.RequireActive(unit);
        await UnitLifecycle.RequireArchivableAsync(db, unitId, access.Today, ct);
        db.Entry(unit).Property(u => u.Version).OriginalValue = request.Version;
        unit.DeletedAt = time.GetUtcNow();
        await changes.RecordAsync("unit.deleted", unitId, id, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return NoContent();
    }
}

public sealed record PropertyMap(IReadOnlyList<Floor> Floors, IReadOnlyList<Unit> Units,
    IReadOnlyList<Guid>? OccupiedUnitIds, IReadOnlyList<Guid> OpenWorkOrderUnitIds,
    IReadOnlyList<UnitStatus> UnitStatuses, IReadOnlyList<LayoutFeature> Features);
public enum UnitOccupancy { Occupied, Vacant }
public enum UnitOperation { Normal, OpenIssue, UnderMaintenance, Unavailable }
public sealed record UnitStatus(Guid UnitId, UnitOccupancy? Occupancy, UnitOperation OperationalState);
public sealed record UnitAvailability(Guid UnitId, bool IsUnavailable, string? Reason, byte[] Version);
public sealed record UnitAvailabilityRequest([Required] bool? IsUnavailable, [StringLength(500)] string? Reason,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record BuildingRequest([Required, StringLength(120, MinimumLength = 1)] string Name,
    [Required, StringLength(300, MinimumLength = 1)] string Address,
    [StringLength(200)] string? Contact = null, [EnumDataType(typeof(BuildingStatus))] BuildingStatus? Status = null);
public sealed record FloorRequest(int Number, [Required, StringLength(100)] string Name);
public sealed record UnitRequest(Guid FloorId, [Required, StringLength(30)] string Number,
    [Range(typeof(decimal), "0.0001", "1000000")] decimal Area,
    [Range(typeof(decimal), "0", "1000000")] decimal X, [Range(typeof(decimal), "0", "1000000")] decimal Y,
    [Range(typeof(decimal), "0.0001", "1000000")] decimal Width,
    [Range(typeof(decimal), "0.0001", "1000000")] decimal Height, bool IsCommonSpace = false,
    [EnumDataType(typeof(UnitType))] UnitType? Type = null, [Range(0, 1000)] int? Rooms = null);
