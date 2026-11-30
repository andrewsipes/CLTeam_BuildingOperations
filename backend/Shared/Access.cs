using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public sealed class Access(OperationsDbContext db, IHttpContextAccessor http, TimeProvider time)
{
    private UserAccount? account;
    public DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    public async Task<UserAccount> AccountAsync(CancellationToken ct)
    {
        if (account is not null) return account;
        var principal = http.HttpContext?.User;
        var local = principal?.Identity?.AuthenticationType == LocalAuthentication.Scheme;
        if (!Guid.TryParse(principal?.FindFirstValue(local ? ClaimTypes.NameIdentifier : "oid"), out var oid))
            throw DomainException.Forbidden();
        account = await db.Accounts.SingleOrDefaultAsync(x => (local ? x.Id == oid : x.ObjectId == oid) && x.Enabled, ct)
            ?? throw DomainException.Forbidden();
        return account;
    }

    public async Task<bool> IsAdminAsync(CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        return await db.Roles.AnyAsync(x => x.UserAccountId == user.Id && x.Role == Role.Administrator, ct);
    }

    public async Task RequireAdminAsync(CancellationToken ct)
    {
        if (!await IsAdminAsync(ct)) throw DomainException.Forbidden();
    }

    public async Task<bool> IsManagerAsync(Guid buildingId, CancellationToken ct)
    {
        if (await IsAdminAsync(ct)) return true;
        var user = await AccountAsync(ct);
        return await db.Roles.AnyAsync(x => x.UserAccountId == user.Id &&
            x.BuildingId == buildingId && x.Role == Role.BuildingManager, ct);
    }

    public async Task RequireManagerAsync(Guid buildingId, CancellationToken ct)
    {
        if (!await IsManagerAsync(buildingId, ct)) throw DomainException.Forbidden();
    }

    public async Task<IQueryable<Building>> BuildingsAsync(CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        if (await IsAdminAsync(ct)) return db.Buildings.AsNoTracking();
        var ids = db.Roles.Where(r => r.UserAccountId == user.Id).Select(r => r.BuildingId);
        return db.Buildings.AsNoTracking().Where(b => ids.Contains(b.Id));
    }

    public async Task<IQueryable<Unit>> ResidentUnitsAsync(CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        var today = Today;
        var households = db.Members.Where(m => m.PersonId == user.PersonId && m.From <= today &&
            (m.Until == null || m.Until > today)).Select(m => m.HouseholdId);
        var unitIds = db.Leases.Where(l => !l.Cancelled && l.From <= today && l.Until > today &&
            households.Contains(l.HouseholdId)).Select(l => l.UnitId);
        return db.Units.Where(u => unitIds.Contains(u.Id) &&
            db.Roles.Any(r => r.UserAccountId == user.Id && r.Role == Role.Resident && r.BuildingId == u.BuildingId));
    }

    public async Task<IQueryable<WorkOrder>> WorkOrdersAsync(CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        if (await IsAdminAsync(ct)) return db.WorkOrders;
        var ownUnits = (await ResidentUnitsAsync(ct)).Select(u => u.Id);
        return db.WorkOrders.Where(w =>
            db.Roles.Any(r => r.UserAccountId == user.Id && r.BuildingId == w.BuildingId &&
                (r.Role == Role.BuildingManager || (r.Role == Role.Technician && w.TechnicianId == user.Id))) ||
            (w.ReportedBy == user.Id && (ownUnits.Contains(w.UnitId) ||
                db.Units.Any(u => u.Id == w.UnitId && u.IsCommonSpace &&
                    db.Units.Any(own => ownUnits.Contains(own.Id) && own.BuildingId == w.BuildingId)))));
    }

    public async Task<IQueryable<Statement>> StatementsAsync(CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        if (await IsAdminAsync(ct)) return db.Statements;
        // Financial history follows household membership at the billed period, not the next tenant.
        return db.Statements.Where(s =>
            db.Units.Any(u => u.Id == s.UnitId && db.Roles.Any(r => r.UserAccountId == user.Id &&
                r.BuildingId == u.BuildingId && r.Role == Role.BuildingManager)) ||
            db.BillingRuns.Any(run => run.Id == s.BillingRunId &&
                db.Roles.Any(r => r.UserAccountId == user.Id && r.BuildingId == run.BuildingId && r.Role == Role.Resident) &&
                db.Members.Any(m => m.HouseholdId == s.HouseholdId && m.PersonId == user.PersonId &&
                    m.From <= run.From && (m.Until == null || m.Until >= run.Until))));
    }

    public async Task<bool> IsStaffAsync(WorkOrder work, CancellationToken ct)
    {
        if (await IsManagerAsync(work.BuildingId, ct)) return true;
        var user = await AccountAsync(ct);
        return work.TechnicianId == user.Id && await db.Roles.AnyAsync(r => r.UserAccountId == user.Id &&
            r.BuildingId == work.BuildingId && r.Role == Role.Technician, ct);
    }
}
