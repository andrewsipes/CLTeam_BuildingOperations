using System.ComponentModel.DataAnnotations;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Properties;

[ApiController, Route("api/v1/buildings/{id:guid}/floors/{floorId:guid}/layout")]
public sealed class FloorLayoutController(OperationsDbContext db, Access access, Changes changes, TimeProvider time) : ControllerBase
{
    [HttpPut]
    [ProducesResponseType<FloorLayoutResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Save(Guid id, Guid floorId, FloorLayoutRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockBuildingAsync(db, id, ct);
        if (!await db.Floors.AnyAsync(f => f.Id == floorId && f.BuildingId == id, ct))
            throw DomainException.NotFound();
        var newUnitIds = request.NewUnits.Select(u => u.Id).ToList();
        var newFeatureIds = request.NewFeatures.Select(f => f.Id).ToList();
        if (await db.Units.AnyAsync(u => newUnitIds.Contains(u.Id), ct) ||
            await db.LayoutFeatures.AnyAsync(f => newFeatureIds.Contains(f.Id), ct))
            throw DomainException.Conflict("layout_changed", "Reload the floor before adding these objects.");
        var units = await db.Units.Where(u => u.DeletedAt == null && u.BuildingId == id && u.FloorId == floorId).ToListAsync(ct);
        var features = await db.LayoutFeatures.Where(f => f.BuildingId == id && f.FloorId == floorId).ToListAsync(ct);
        var changedUnits = new List<Unit>();
        var changedFeatures = new List<LayoutFeature>();
        foreach (var removal in request.RemovedUnits.OrderBy(u => u.Id))
        {
            var unit = units.SingleOrDefault(u => u.Id == removal.Id) ?? throw DomainException.NotFound();
            await LeaseRules.LockUnitAsync(db, unit.Id, ct);
            await UnitLifecycle.RequireArchivableAsync(db, unit.Id, access.Today, ct);
            db.Entry(unit).Property(u => u.Version).OriginalValue = removal.Version;
            unit.DeletedAt = time.GetUtcNow();
            units.Remove(unit);
            await changes.RecordAsync("unit.deleted", unit.Id, id, ct);
        }
        foreach (var move in request.Units)
        {
            var unit = units.SingleOrDefault(u => u.Id == move.Id) ?? throw DomainException.NotFound();
            LayoutRules.RequireSize(LayoutRules.HasFixedSize(unit.IsCommonSpace, unit.Number), move.Layout.Width, move.Layout.Height);
            db.Entry(unit).Property(u => u.Version).OriginalValue = move.Layout.Version;
            LayoutBounds.From(move.Layout.X, move.Layout.Y, move.Layout.Width, move.Layout.Height).Apply(unit);
            db.Entry(unit).Property(u => u.X).IsModified = true;
            changedUnits.Add(unit);
            await changes.RecordAsync("unit.layout_updated", unit.Id, id, ct);
        }
        foreach (var restoration in request.RestoredUnits.OrderBy(u => u.Id))
        {
            await LeaseRules.LockUnitAsync(db, restoration.Id, ct, allowArchived: true);
            var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == restoration.Id && u.BuildingId == id, ct)
                ?? throw DomainException.NotFound();
            if (unit.DeletedAt is null)
                throw DomainException.Conflict("unit_not_archived", "This unit is already active. Reload the floor before restoring it.");
            var layout = restoration.Layout;
            LayoutRules.RequireSize(LayoutRules.HasFixedSize(unit.IsCommonSpace, unit.Number), layout.Width, layout.Height);
            db.Entry(unit).Property(u => u.Version).OriginalValue = layout.Version;
            unit.DeletedAt = null;
            unit.FloorId = floorId;
            LayoutBounds.From(layout.X, layout.Y, layout.Width, layout.Height).Apply(unit);
            units.Add(unit);
            changedUnits.Add(unit);
            await changes.RecordAsync("unit.restored", unit.Id, id, ct);
        }
        foreach (var move in request.Features)
        {
            var feature = features.SingleOrDefault(f => f.Id == move.Id) ?? throw DomainException.NotFound();
            if (move.Layout.FloorId != floorId) throw DomainException.NotFound();
            db.Entry(feature).Property(f => f.Version).OriginalValue = move.Layout.Version;
            Apply(feature, move.Layout);
            db.Entry(feature).Property(f => f.X).IsModified = true;
            changedFeatures.Add(feature);
            await changes.RecordAsync("layout_feature.updated", feature.Id, id, ct);
        }
        foreach (var removal in request.RemovedFeatures)
        {
            var feature = features.SingleOrDefault(f => f.Id == removal.Id) ?? throw DomainException.NotFound();
            db.Entry(feature).Property(f => f.Version).OriginalValue = removal.Version;
            db.LayoutFeatures.Remove(feature);
            features.Remove(feature);
            await changes.RecordAsync("layout_feature.deleted", feature.Id, id, ct);
        }
        foreach (var addition in request.NewUnits)
        {
            var value = addition.Unit;
            if (value.FloorId != floorId) throw DomainException.NotFound();
            LayoutRules.RequireSize(LayoutRules.HasFixedSize(value.IsCommonSpace, value.Number), value.Width, value.Height);
            var unit = new Unit
            {
                Id = addition.Id,
                BuildingId = id,
                FloorId = floorId,
                Number = value.Number.Trim(),
                Area = value.Area,
                IsCommonSpace = value.IsCommonSpace,
                Type = value.IsCommonSpace ? null : value.Type ?? UnitType.Apartment,
                Rooms = value.IsCommonSpace ? null : value.Rooms ?? 0
            };
            LayoutBounds.From(value.X, value.Y, value.Width, value.Height).Apply(unit);
            db.Units.Add(unit);
            units.Add(unit);
            changedUnits.Add(unit);
            await changes.RecordAsync("unit.created", unit.Id, id, ct);
        }
        foreach (var addition in request.NewFeatures)
        {
            if (addition.Feature.FloorId != floorId) throw DomainException.NotFound();
            var feature = new LayoutFeature { Id = addition.Id, BuildingId = id };
            Apply(feature, addition.Feature);
            db.LayoutFeatures.Add(feature);
            features.Add(feature);
            changedFeatures.Add(feature);
            await changes.RecordAsync("layout_feature.created", feature.Id, id, ct);
        }
        // Validate the final arrangement, not the intermediate positions of a swap.
        var rectangles = units.Select(u => (Key: $"unit:{u.Id}", Bounds: LayoutBounds.From(u.X, u.Y, u.Width, u.Height)))
            .Concat(features.Select(f => (Key: $"feature:{f.Id}", Bounds: LayoutBounds.From(f.X, f.Y, f.Width, f.Height))))
            .ToList();
        var changedKeys = changedUnits.Select(u => $"unit:{u.Id}")
            .Concat(changedFeatures.Select(f => $"feature:{f.Id}")).ToHashSet();
        foreach (var rectangle in rectangles.Where(r => changedKeys.Contains(r.Key)))
            if (rectangles.Any(other => other.Key != rectangle.Key && rectangle.Bounds.Overlaps(other.Bounds)))
                throw DomainException.Conflict("layout_overlap", LayoutRules.OverlapMessage);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(new FloorLayoutResult(changedUnits.Select(u => new Unit
        {
            Id = u.Id,
            Version = u.Version,
            BuildingId = u.BuildingId,
            FloorId = u.FloorId,
            Number = u.Number,
            Area = u.Area,
            IsCommonSpace = u.IsCommonSpace,
            Type = u.Type,
            Rooms = u.Rooms,
            X = u.X,
            Y = u.Y,
            Width = u.Width,
            Height = u.Height
        }).ToList(), changedFeatures));
    }

    private static void Apply(LayoutFeature feature, LayoutFeatureRequest request)
    {
        LayoutRules.RequireSize(LayoutRules.HasFixedSize(request.Kind), request.Width, request.Height);
        feature.FloorId = request.FloorId; feature.Kind = request.Kind;
        feature.Label = request.Label.Trim(); feature.QuarterTurns = request.QuarterTurns;
        LayoutBounds.From(request.X, request.Y, request.Width, request.Height).Apply(feature);
    }
}

public sealed record FloorUnitMove(Guid Id, [Required] UnitLayoutRequest Layout);
public sealed record FloorFeatureMove(Guid Id, [Required] LayoutFeatureUpdate Layout);
public sealed record FloorNewUnit(Guid Id, [Required] UnitRequest Unit);
public sealed record FloorNewFeature(Guid Id, [Required] LayoutFeatureRequest Feature);
public sealed record FloorFeatureRemoval(Guid Id, [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record FloorUnitRemoval(Guid Id, [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record FloorLayoutResult(IReadOnlyList<Unit> Units, IReadOnlyList<LayoutFeature> Features);
public sealed class FloorLayoutRequest : IValidatableObject
{
    [Required, MaxLength(500)] public List<FloorUnitMove> Units { get; init; } = [];
    [Required, MaxLength(500)] public List<FloorFeatureMove> Features { get; init; } = [];
    [Required, MaxLength(500)] public List<FloorNewUnit> NewUnits { get; init; } = [];
    [Required, MaxLength(500)] public List<FloorNewFeature> NewFeatures { get; init; } = [];
    [Required, MaxLength(500)] public List<FloorFeatureRemoval> RemovedFeatures { get; init; } = [];
    [MaxLength(500)] public List<FloorUnitRemoval> RemovedUnits { get; init; } = [];
    [MaxLength(500)] public List<FloorUnitMove> RestoredUnits { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Units is null || Features is null || NewUnits is null || NewFeatures is null || RemovedFeatures is null || RemovedUnits is null || RestoredUnits is null ||
            Units.Any(u => u is null) || Features.Any(f => f is null) || NewUnits.Any(u => u is null) ||
            NewFeatures.Any(f => f is null) || RemovedFeatures.Any(f => f is null) || RemovedUnits.Any(u => u is null) || RestoredUnits.Any(u => u is null))
        {
            yield return new ValidationResult("Change collections and entries must not be null.");
            yield break;
        }
        var unitIds = Units.Select(u => u.Id).Concat(NewUnits.Select(u => u.Id)).Concat(RemovedUnits.Select(u => u.Id))
            .Concat(RestoredUnits.Select(u => u.Id)).ToList();
        var featureIds = Features.Select(f => f.Id).Concat(NewFeatures.Select(f => f.Id))
            .Concat(RemovedFeatures.Select(f => f.Id)).ToList();
        if (unitIds.Count + featureIds.Count is < 1 or > 500 ||
            unitIds.Contains(Guid.Empty) || featureIds.Contains(Guid.Empty) ||
            unitIds.Distinct().Count() != unitIds.Count || featureIds.Distinct().Count() != featureIds.Count)
            yield return new ValidationResult("Provide 1 to 500 changes with unique nonempty object IDs.");
    }
}
