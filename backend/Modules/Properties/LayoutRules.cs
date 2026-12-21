using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Properties;

internal readonly record struct LayoutBounds(decimal X, decimal Y, decimal Width, decimal Height)
{
    public bool Overlaps(LayoutBounds other) =>
        X < other.X + other.Width && X + Width > other.X &&
        Y < other.Y + other.Height && Y + Height > other.Y;

    public static LayoutBounds From(decimal x, decimal y, decimal width, decimal height) =>
        new(Math.Round(x, 4, MidpointRounding.AwayFromZero), Math.Round(y, 4, MidpointRounding.AwayFromZero),
            Math.Round(width, 4, MidpointRounding.AwayFromZero), Math.Round(height, 4, MidpointRounding.AwayFromZero));

    public void Apply(Unit unit)
    {
        unit.X = X; unit.Y = Y; unit.Width = Width; unit.Height = Height;
    }

    public void Apply(LayoutFeature feature)
    {
        feature.X = X; feature.Y = Y; feature.Width = Width; feature.Height = Height;
    }
}

internal static class LayoutRules
{
    public static bool HasFixedSize(LayoutFeatureKind kind) =>
        kind is LayoutFeatureKind.Stairwell or LayoutFeatureKind.Elevator;

    public static bool HasFixedSize(bool common, string number) => common &&
        number.Trim().ToLowerInvariant() is "stairs" or "stairwell" or "stairs / stairwell" or "elevator";

    public static void RequireSize(bool fixedSize, decimal width, decimal height)
    {
        if (fixedSize && (width != 90 || height != 80))
            throw DomainException.Unprocessable("layout_fixed_size", "Stairs and elevators have a fixed layout size of 90 by 80. They can be moved and rotated, but not resized.");
    }

    public const string OverlapMessage =
        "Layout overlaps another object on this floor. Move or resize it before saving. Edges may touch.";
    public static async Task RequireNoOverlapAsync(OperationsDbContext db, Guid buildingId, Guid floorId,
        LayoutBounds bounds, CancellationToken ct, Guid? excludingUnit = null, Guid? excludingFeature = null)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Layout validation requires a transaction held through the write and commit.");
        var right = bounds.X + bounds.Width;
        var bottom = bounds.Y + bounds.Height;
        if (await db.Units.AnyAsync(u => u.DeletedAt == null && u.BuildingId == buildingId && u.FloorId == floorId &&
                (excludingUnit == null || u.Id != excludingUnit) &&
                u.X < right && u.X + u.Width > bounds.X && u.Y < bottom && u.Y + u.Height > bounds.Y, ct) ||
            await db.LayoutFeatures.AnyAsync(f => f.BuildingId == buildingId && f.FloorId == floorId &&
                (excludingFeature == null || f.Id != excludingFeature) &&
                f.X < right && f.X + f.Width > bounds.X && f.Y < bottom && f.Y + f.Height > bounds.Y, ct))
            throw DomainException.Conflict("layout_overlap", OverlapMessage);
    }
}
