using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

internal static class UnitLifecycle
{
    public static void RequireActive(Unit unit)
    {
        if (unit.DeletedAt is not null)
            throw DomainException.Conflict("unit_archived", "This unit has been removed from active use. Restore it before adding or assigning operational work. Existing history is kept.");
    }

    public static async Task RequireArchivableAsync(OperationsDbContext db, Guid unitId, DateOnly today, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Unit archival requires the building and unit locks through commit.");
        if (await db.Leases.AnyAsync(l => l.UnitId == unitId && !l.Cancelled && l.Until > today, ct) ||
            await db.LeaseDrafts.AnyAsync(d => d.UnitId == unitId && d.CancelledAt == null, ct) ||
            await db.WorkOrders.AnyAsync(w => w.UnitId == unitId && w.Status != WorkStatus.Closed && w.Status != WorkStatus.Cancelled, ct) ||
            await db.Ownerships.AnyAsync(o => o.UnitId == unitId && (o.Until == null || o.Until > today), ct) ||
            await db.Meters.AnyAsync(m => m.UnitId == unitId && (m.RetiredOn == null || m.RetiredOn > today), ct))
            throw DomainException.Conflict("unit_in_use",
                "End or cancel current and future leases, cancel draft leases, close work orders and ownership periods, and retire meters before removing this unit. History will be kept.");

        var leases = await db.Leases.AsNoTracking().Where(l => l.UnitId == unitId && !l.Cancelled).ToListAsync(ct);
        var billed = await (from statement in db.Statements
                            join run in db.BillingRuns on statement.BillingRunId equals run.Id
                            where statement.UnitId == unitId
                            orderby run.From
                            select new { statement.HouseholdId, run.From, run.Until }).ToListAsync(ct);
        foreach (var lease in leases)
        {
            var coveredUntil = lease.From;
            foreach (var period in billed.Where(p => p.HouseholdId == lease.HouseholdId && p.Until > lease.From && p.From < lease.Until))
            {
                if (period.From > coveredUntil) break;
                if (period.Until > coveredUntil) coveredUntil = period.Until;
            }
            if (coveredUntil < lease.Until)
                throw DomainException.Conflict("unit_unbilled",
                    "Issue billing for all recorded lease periods before removing this unit. Issued statements and payments will be kept.");
        }
    }
}
