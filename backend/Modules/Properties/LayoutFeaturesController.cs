using System.ComponentModel.DataAnnotations;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Properties;

[ApiController, Route("api/v1/buildings/{id:guid}")]
public sealed class LayoutFeaturesController(OperationsDbContext db, Access access, Changes changes) : ControllerBase
{
    [HttpPost("layout-features")]
    [ProducesResponseType<LayoutFeature>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(Guid id, LayoutFeatureRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, id, ct);
        await RequireFloor(id, request.FloorId, ct);
        LayoutRules.RequireSize(LayoutRules.HasFixedSize(request.Kind), request.Width, request.Height);
        await LayoutRules.RequireNoOverlapAsync(db, id, request.FloorId,
            LayoutBounds.From(request.X, request.Y, request.Width, request.Height), ct);
        var feature = new LayoutFeature { BuildingId = id };
        Apply(feature, request);
        db.LayoutFeatures.Add(feature);
        await changes.RecordAsync("layout_feature.created", feature.Id, id, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/buildings/{id}/layout-features/{feature.Id}", feature);
    }

    [HttpGet("layout-features/{featureId:guid}")]
    [ProducesResponseType<LayoutFeature>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, Guid featureId, CancellationToken ct)
    {
        if (!await (await access.BuildingsAsync(ct)).AnyAsync(b => b.Id == id, ct))
            throw DomainException.NotFound();
        return Ok(await db.LayoutFeatures.AsNoTracking()
            .SingleOrDefaultAsync(f => f.BuildingId == id && f.Id == featureId, ct) ?? throw DomainException.NotFound());
    }

    [HttpPut("layout-features/{featureId:guid}")]
    [ProducesResponseType<LayoutFeature>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, Guid featureId, LayoutFeatureUpdate request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, id, ct);
        var feature = await db.LayoutFeatures.SingleOrDefaultAsync(f => f.BuildingId == id && f.Id == featureId, ct)
            ?? throw DomainException.NotFound();
        await RequireFloor(id, request.FloorId, ct);
        LayoutRules.RequireSize(LayoutRules.HasFixedSize(request.Kind), request.Width, request.Height);
        await LayoutRules.RequireNoOverlapAsync(db, id, request.FloorId,
            LayoutBounds.From(request.X, request.Y, request.Width, request.Height), ct, excludingFeature: featureId);
        db.Entry(feature).Property(f => f.Version).OriginalValue = request.Version;
        Apply(feature, request);
        db.Entry(feature).Property(f => f.X).IsModified = true;
        await changes.RecordAsync("layout_feature.updated", feature.Id, id, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(feature);
    }

    [HttpDelete("layout-features/{featureId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, Guid featureId, VersionRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        var feature = await db.LayoutFeatures.SingleOrDefaultAsync(f => f.BuildingId == id && f.Id == featureId, ct)
            ?? throw DomainException.NotFound();
        db.Entry(feature).Property(f => f.Version).OriginalValue = request.Version;
        db.LayoutFeatures.Remove(feature);
        await changes.RecordAsync("layout_feature.deleted", feature.Id, id, ct);
        await changes.SaveAsync(ct);
        return NoContent();
    }

    [HttpPut("units/{unitId:guid}/layout")]
    [ProducesResponseType<Unit>(StatusCodes.Status200OK)]
    public async Task<IActionResult> MoveUnit(Guid id, Guid unitId, UnitLayoutRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, id, ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == unitId && u.BuildingId == id, ct)
            ?? throw DomainException.NotFound();
        UnitLifecycle.RequireActive(unit);
        LayoutRules.RequireSize(LayoutRules.HasFixedSize(unit.IsCommonSpace, unit.Number), request.Width, request.Height);
        db.Entry(unit).Property(u => u.Version).OriginalValue = request.Version;
        var bounds = LayoutBounds.From(request.X, request.Y, request.Width, request.Height);
        await LayoutRules.RequireNoOverlapAsync(db, id, unit.FloorId, bounds, ct, excludingUnit: unitId);
        bounds.Apply(unit);
        db.Entry(unit).Property(u => u.X).IsModified = true;
        await changes.RecordAsync("unit.layout_updated", unit.Id, id, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(unit);
    }

    private async Task RequireFloor(Guid buildingId, Guid floorId, CancellationToken ct)
    {
        if (!await db.Floors.AnyAsync(f => f.Id == floorId && f.BuildingId == buildingId, ct))
            throw DomainException.NotFound();
    }

    private static void Apply(LayoutFeature feature, LayoutFeatureRequest request)
    {
        feature.FloorId = request.FloorId; feature.Kind = request.Kind;
        feature.Label = request.Label.Trim(); feature.QuarterTurns = request.QuarterTurns;
        LayoutBounds.From(request.X, request.Y, request.Width, request.Height).Apply(feature);
    }
}

public class LayoutFeatureRequest
{
    public Guid FloorId { get; init; }
    [EnumDataType(typeof(LayoutFeatureKind))]
    [System.Text.Json.Serialization.JsonRequired]
    public LayoutFeatureKind Kind { get; init; }
    [Required, StringLength(100)] public string Label { get; init; } = "";
    [Range(typeof(decimal), "0", "1000000")] public decimal X { get; init; }
    [Range(typeof(decimal), "0", "1000000")] public decimal Y { get; init; }
    [Range(typeof(decimal), "0.0001", "1000000")] public decimal Width { get; init; }
    [Range(typeof(decimal), "0.0001", "1000000")] public decimal Height { get; init; }
    [Range(0, 3)] public int QuarterTurns { get; init; }
}
public sealed class LayoutFeatureUpdate : LayoutFeatureRequest
{
    [Required, MinLength(8), MaxLength(8)] public byte[] Version { get; init; } = [];
}
public sealed record UnitLayoutRequest(
    [Range(typeof(decimal), "0", "1000000")] decimal X, [Range(typeof(decimal), "0", "1000000")] decimal Y,
    [Range(typeof(decimal), "0.0001", "1000000")] decimal Width,
    [Range(typeof(decimal), "0.0001", "1000000")] decimal Height,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
