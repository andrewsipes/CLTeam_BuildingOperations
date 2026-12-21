using System.Data;
using System.Linq.Expressions;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BuildingOperations.Modules.Occupancy;

public static class LeaseRules
{
    public static void RequireValidRequest(Unit unit, DateOnly from, DateOnly until)
    {
        UnitLifecycle.RequireActive(unit);
        if (unit.IsCommonSpace)
            throw DomainException.Conflict("invalid_lease", "Use a residential unit.");
        if (until <= from)
            throw DomainException.Unprocessable("invalid_lease", "Use an end date after the start.");
    }

    public static async Task RequireAvailableAsync(OperationsDbContext db, Guid unitId,
        DateOnly from, DateOnly until, CancellationToken ct, Guid? excludingLeaseId = null)
    {
        await LockUnitAsync(db, unitId, ct);
        await RequireNoOverlapUnderUnitLockAsync(db, unitId, from, until, ct, excludingLeaseId);
    }

    internal static async Task RequireNoOverlapUnderUnitLockAsync(OperationsDbContext db, Guid unitId,
        DateOnly from, DateOnly until, CancellationToken ct, Guid? excludingLeaseId = null)
    {
        if (await db.Leases.AnyAsync(ConflictsWithReservation(unitId, from, until, excludingLeaseId), ct))
            throw DomainException.Conflict("lease_overlap", "The requested lease overlaps an existing lease.");
    }

    internal static async Task<Household> RequireHouseholdInBuildingAsync(OperationsDbContext db, Guid householdId,
        Guid buildingId, CancellationToken ct)
    {
        var household = await db.Households.AsNoTracking().SingleOrDefaultAsync(h => h.Id == householdId, ct)
            ?? throw DomainException.NotFound();
        var buildings = db.Leases.Where(l => l.HouseholdId == householdId)
            .Join(db.Units, lease => lease.UnitId, unit => unit.Id, (_, unit) => unit.BuildingId);
        if ((household.BuildingId is { } scope ? scope != buildingId : !await buildings.AnyAsync(id => id == buildingId, ct))
            || await buildings.AnyAsync(id => id != buildingId, ct))
            throw DomainException.Forbidden();
        return household;
    }

    public static Expression<Func<Lease, bool>> ConflictsWithReservation(Guid unitId,
        DateOnly from, DateOnly until, Guid? excludingLeaseId = null) =>
        lease => lease.UnitId == unitId && lease.Id != excludingLeaseId &&
            !lease.Cancelled && lease.From < until && lease.Until > from;

    internal static Task<int> LockBuildingAsync(OperationsDbContext db, Guid buildingId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Buildings] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {buildingId}", ct);

    public static async Task LockUnitAsync(OperationsDbContext db, Guid unitId, CancellationToken ct, bool allowArchived = false)
    {
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("The unit guard requires an explicit transaction held through the write and commit.");
        if (transaction.GetDbTransaction().IsolationLevel is not
            (IsolationLevel.ReadCommitted or IsolationLevel.RepeatableRead or IsolationLevel.Serializable))
            throw new InvalidOperationException("The unit guard requires ReadCommitted, RepeatableRead, or Serializable isolation.");
        // Pin every unit guard to the same index, even when another index covers Id.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Units] WITH (UPDLOCK, HOLDLOCK, INDEX([PK_Units])) WHERE [Id] = {unitId}", ct);
        if (!allowArchived && await db.Units.AnyAsync(u => u.Id == unitId && u.DeletedAt != null, ct))
            throw DomainException.Conflict("unit_archived", "This unit has been removed from active use. Its history is read-only.");
    }
}
