using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Properties;

[ApiController, Route("api/v1/buildings")]
public sealed class PropertiesController(OperationsDbContext db, Access access, Changes changes, ReadCache cache)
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
        var building = new Building { Name = request.Name.Trim(), Address = request.Address.Trim() };
        db.Buildings.Add(building);
        await changes.RecordAsync("building.created", building.Id, building.Id, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/buildings/{building.Id}", building);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => Ok(await (await access.BuildingsAsync(ct)).SingleOrDefaultAsync(b => b.Id == id, ct)
            ?? throw DomainException.NotFound());

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, BuildingRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(id, ct);
        var building = await db.Buildings.FindAsync([id], ct) ?? throw DomainException.NotFound();
        building.Name = request.Name.Trim();
        building.Address = request.Address.Trim();
        await changes.RecordAsync("building.updated", id, id, ct);
        await changes.SaveAsync(ct);
        return Ok(building);
    }

    [HttpPost("{id:guid}/floors")]
    public async Task<IActionResult> AddFloor(Guid id, FloorRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(id, ct);
        if (!await db.Buildings.AnyAsync(b => b.Id == id, ct)) throw DomainException.NotFound();
        var floor = new Floor { BuildingId = id, Name = request.Name.Trim(), Number = request.Number };
        db.Floors.Add(floor);
        await changes.RecordAsync("floor.created", floor.Id, id, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/buildings/{id}/map", floor);
    }

    [HttpPost("{id:guid}/units")]
    public async Task<IActionResult> AddUnit(Guid id, UnitRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(id, ct);
        if (!await db.Floors.AnyAsync(f => f.Id == request.FloorId && f.BuildingId == id, ct))
            throw DomainException.NotFound();
        var unit = new Unit
        {
            BuildingId = id,
            FloorId = request.FloorId,
            Number = request.Number.Trim(),
            Area = request.Area,
            X = request.X,
            Y = request.Y,
            Width = request.Width,
            Height = request.Height,
            IsCommonSpace = request.IsCommonSpace
        };
        db.Units.Add(unit);
        await changes.RecordAsync("unit.created", unit.Id, id, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/buildings/{id}/map", unit);
    }

    [HttpGet("{id:guid}/map")]
    public async Task<IActionResult> Map(Guid id, CancellationToken ct)
    {
        if (!await (await access.BuildingsAsync(ct)).AnyAsync(b => b.Id == id, ct))
            throw DomainException.NotFound();
        var staff = await access.IsManagerAsync(id, ct);
        var visibleWork = await access.WorkOrdersAsync(ct);
        // Geometry is shared; live statuses are scoped to this caller and never contain personal data.
        var geometry = await cache.GetAsync($"map:{id}", async () => new
        {
            Floors = await db.Floors.AsNoTracking().Where(f => f.BuildingId == id)
                .OrderBy(f => f.Number).Select(f => new { f.Id, f.Number, f.Name }).ToListAsync(ct),
            Units = await db.Units.AsNoTracking().Where(u => u.BuildingId == id)
                .OrderBy(u => u.Number).Select(u => new
                { u.Id, u.FloorId, u.Number, u.Area, u.X, u.Y, u.Width, u.Height, u.IsCommonSpace }).ToListAsync(ct)
        });
        var unitIds = await db.Units.Where(u => u.BuildingId == id).Select(u => u.Id).ToListAsync(ct);
        var today = access.Today;
        var occupied = staff ? await db.Leases.Where(l => !l.Cancelled && unitIds.Contains(l.UnitId) &&
            l.From <= today && l.Until > today).Select(l => l.UnitId).Distinct().ToListAsync(ct) : [];
        return Ok(new
        {
            geometry.Floors,
            geometry.Units,
            OccupiedUnitIds = staff ? occupied : null,
            OpenWorkOrderUnitIds = await visibleWork.Where(w => w.BuildingId == id && w.Status != WorkStatus.Closed &&
                w.Status != WorkStatus.Cancelled).Select(w => w.UnitId).Distinct().ToListAsync(ct)
        });
    }

    [HttpGet("{id:guid}/units")]
    public async Task<IActionResult> Units(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        if (!await (await access.BuildingsAsync(ct)).AnyAsync(b => b.Id == id, ct)) throw DomainException.NotFound();
        return Ok(await db.Units.AsNoTracking().Where(u => u.BuildingId == id).OrderBy(u => u.Number)
            .ThenBy(u => u.Id).PageAsync(page, pageSize, ct));
    }
}

public sealed record BuildingRequest([Required, StringLength(120, MinimumLength = 1)] string Name,
    [Required, StringLength(300, MinimumLength = 1)] string Address);
public sealed record FloorRequest(int Number, [Required, StringLength(100)] string Name);
public sealed record UnitRequest(Guid FloorId, [Required, StringLength(30)] string Number,
    [Range(typeof(decimal), "0.0001", "1000000")] decimal Area,
    [Range(typeof(decimal), "0", "1000000")] decimal X, [Range(typeof(decimal), "0", "1000000")] decimal Y,
    [Range(typeof(decimal), "0.0001", "1000000")] decimal Width,
    [Range(typeof(decimal), "0.0001", "1000000")] decimal Height, bool IsCommonSpace = false);
