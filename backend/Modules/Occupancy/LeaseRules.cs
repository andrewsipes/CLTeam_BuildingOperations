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
        if (unit.IsCommonSpace)
            throw DomainException.Conflict("invalid_lease", "Use a residential unit.");
        if (until <= from)
            throw DomainException.Unprocessable("invalid_lease", "Use an end date after the start.");
    }

    public static async Task RequireAvailableAsync(OperationsDbContext db, Guid unitId,
        DateOnly from, DateOnly until, CancellationToken ct, Guid? excludingLeaseId = null)
    {
        await LockUnitAsync(db, unitId, ct);
        if (await db.Leases.AnyAsync(ConflictsWithReservation(unitId, from, until, excludingLeaseId), ct))
            throw DomainException.Conflict("lease_overlap", "The requested lease overlaps an existing lease.");
    }

    public static Expression<Func<Lease, bool>> ConflictsWithReservation(Guid unitId,
        DateOnly from, DateOnly until, Guid? excludingLeaseId = null) =>
        lease => lease.UnitId == unitId && lease.Id != excludingLeaseId &&
            !lease.Cancelled && lease.From < until && lease.Until > from;

    public static async Task LockUnitAsync(OperationsDbContext db, Guid unitId, CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("The unit guard requires an explicit transaction held through the write and commit.");
        if (transaction.GetDbTransaction().IsolationLevel is not
            (IsolationLevel.ReadCommitted or IsolationLevel.RepeatableRead or IsolationLevel.Serializable))
            throw new InvalidOperationException("The unit guard requires ReadCommitted, RepeatableRead, or Serializable isolation.");
        // Pin every unit guard to the same index, even when another index covers Id.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Units] WITH (UPDLOCK, HOLDLOCK, INDEX([PK_Units])) WHERE [Id] = {unitId}", ct);
    }
}
