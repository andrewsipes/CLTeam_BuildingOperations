using System.Data;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public static class DemoLayoutFeatures
{
    public static async Task<bool> SeedAsync(OperationsDbContext db, IConfiguration config,
        IHostEnvironment environment, TimeProvider time)
    {
        if (!environment.IsDevelopment() || config["Auth:Mode"] != "Local")
            throw new InvalidOperationException("Layout examples require Development and Local authentication.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if (!await db.Audit.AnyAsync(a => a.ResourceId == DemoSeedData.AuroraId && a.Action == "demo.seeded"))
            throw new InvalidOperationException("Create the synthetic demo fixture before adding layout examples.");
        if (await db.Audit.AnyAsync(a => a.ResourceId == DemoSeedData.AuroraId && a.Action == "demo.layout_seeded"))
        {
            await tx.CommitAsync();
            return false;
        }
        var buildingIds = new[] { DemoSeedData.AuroraId, DemoSeedData.Id(2) };
        if (await db.LayoutFeatures.AnyAsync(f => buildingIds.Contains(f.BuildingId)))
            throw new InvalidOperationException("Layout features already exist. Examples will not replace or merge edited layouts.");
        var floors = await db.Floors.Where(f => buildingIds.Contains(f.BuildingId)).OrderBy(f => f.Id).ToListAsync();
        var units = await db.Units.Where(u => buildingIds.Contains(u.BuildingId)).ToListAsync();
        foreach (var floor in floors)
        {
            var onFloor = units.Where(u => u.FloorId == floor.Id).ToList();
            var residences = onFloor.Where(u => !u.IsCommonSpace).ToList();
            if (residences.Count == 0) continue;
            void Add(LayoutFeatureKind kind, string label, decimal x, decimal y, decimal width, decimal height)
                => db.LayoutFeatures.Add(new LayoutFeature
                {
                    BuildingId = floor.BuildingId,
                    FloorId = floor.Id,
                    Kind = kind,
                    Label = label,
                    X = x,
                    Y = y,
                    Width = width,
                    Height = height
                });
            foreach (var row in residences.GroupBy(u => u.Y))
            {
                var bottom = row.Max(u => u.Y + u.Height);
                var next = onFloor.Where(u => u.Y >= bottom).Select(u => u.Y).DefaultIfEmpty(bottom + 24).Min();
                var gap = Math.Min(24, next - bottom);
                if (gap > 0) Add(LayoutFeatureKind.Corridor, "Corridor", row.Min(u => u.X), bottom,
                    row.Max(u => u.X + u.Width) - row.Min(u => u.X), gap);
            }
            var right = onFloor.Max(u => u.X + u.Width) + 12;
            if (right > 1000000)
                throw new InvalidOperationException("Edited demo geometry has no room for safe example placement.");
            if (!onFloor.Any(u => u.IsCommonSpace && u.Number is "Stairwell" or "Stairs"))
                Add(LayoutFeatureKind.Stairwell, "Stairs", right, 0, 90, 80);
            if (!onFloor.Any(u => u.IsCommonSpace && u.Number == "Elevator"))
                Add(LayoutFeatureKind.Elevator, "Elevator", right, 100, 90, 80);
        }
        db.Audit.Add(new AuditEntry
        {
            ActorType = "System",
            ResourceId = DemoSeedData.AuroraId,
            Action = "demo.layout_seeded",
            EntityType = nameof(LayoutFeature),
            At = time.GetUtcNow(),
            CorrelationId = "demo-layout-v1",
            ChangesJson = "{\"version\":1,\"operation\":\"add-synthetic-layout-features\"}"
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }
}
