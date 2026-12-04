using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Occupancy;

public static class LeaseRules
{
    public static void RequireValidRequest(Unit unit, DateOnly from, DateOnly until)
    {
        if (unit.IsCommonSpace)
            throw DomainException.Conflict("invalid_lease", "Use a residential unit.");
        if (until <= from)
            throw DomainException.Unprocessable("invalid_lease", "Use an end date after the start.");
    }

    public static async Task RequireAvailableAsync(OperationsDbContext db, Guid unitId,
        DateOnly from, DateOnly until, CancellationToken ct, Guid? excludingLeaseId = null)
    {
        // Caller owns the transaction; this lock also serializes empty lease ranges.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Units] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {unitId}", ct);
        if (await db.Leases.AnyAsync(l => l.UnitId == unitId && l.Id != excludingLeaseId &&
            !l.Cancelled && l.From < until && l.Until > from, ct))
            throw DomainException.Conflict("lease_overlap", "The requested lease overlaps an existing lease.");
    }
}
