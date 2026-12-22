using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public sealed class Access(OperationsDbContext db, IHttpContextAccessor http, TimeProvider time,
    CurrentAccount accounts, IAuthorizationService authorization)
{
    public DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    public async Task<UserAccount> AccountAsync(CancellationToken ct) =>
        await accounts.FindAsync(http.HttpContext?.User, ct) ?? throw DomainException.Forbidden();

    public async Task<bool> IsAdminAsync(CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        return await db.Roles.AnyAsync(x => x.UserAccountId == user.Id && x.Role == Role.Administrator, ct);
    }

    public async Task RequireAdminAsync(CancellationToken ct)
    {
        if (!await IsAdminAsync(ct)) throw DomainException.Forbidden();
    }

    public async Task<Person> LockActivePersonAsync(Guid id, CancellationToken ct) =>
        await TryLockActivePersonAsync(id, ct) ?? throw DomainException.NotFound();

    public async Task<Person?> TryLockActivePersonAsync(Guid id, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Locking a contact requires an active transaction.");
        return await db.People.FromSqlInterpolated(
                $"SELECT * FROM [People] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id}")
            .SingleOrDefaultAsync(p => p.DeletedAt == null, ct);
    }

    private async Task<bool> AuthorizeBuildingAsync(string policy, Guid buildingId, CancellationToken ct)
    {
        var principal = http.HttpContext?.User;
        if (principal is null || await accounts.FindAsync(principal, ct) is null) throw DomainException.Forbidden();
        return (await authorization.AuthorizeAsync(principal, new BuildingAccessResource(buildingId, ct), policy)).Succeeded;
    }

    public Task<bool> IsManagerAsync(Guid buildingId, CancellationToken ct) =>
        AuthorizeBuildingAsync(BuildingPolicies.Manager, buildingId, ct);

    public Task<bool> IsPropertyEditorAsync(Guid buildingId, CancellationToken ct) =>
        AuthorizeBuildingAsync(BuildingPolicies.PropertyEditor, buildingId, ct);

    public async Task RequirePropertyEditorAsync(Guid buildingId, CancellationToken ct)
    {
        if (!await IsPropertyEditorAsync(buildingId, ct)) throw DomainException.Forbidden();
    }

    public async Task RequireBuildingReaderAsync(Guid buildingId, CancellationToken ct)
    {
        if (!await IsPropertyEditorAsync(buildingId, ct)) throw DomainException.Forbidden();
    }

    public async Task RequireConfigurationReaderAsync(CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        if (!await IsAdminAsync(ct) &&
            !await db.Roles.AnyAsync(r => r.UserAccountId == user.Id && r.Role == Role.BuildingManager, ct))
            throw DomainException.Forbidden();
    }

    public IQueryable<Person> BuildingPeople(Guid buildingId) => db.People.Where(p => p.DeletedAt == null && (p.BuildingId == buildingId ||
        db.Accounts.Any(a => a.PersonId == p.Id && db.Roles.Any(r => r.UserAccountId == a.Id &&
            r.Role == Role.Resident && r.BuildingId == buildingId)) ||
        db.Members.Any(m => m.PersonId == p.Id && db.Leases.Any(l => l.HouseholdId == m.HouseholdId &&
            db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == buildingId))) ||
        db.Ownerships.Any(o => o.PersonId == p.Id && db.Units.Any(u => u.Id == o.UnitId && u.BuildingId == buildingId))));

    public async Task RequireResidentPersonAsync(Guid buildingId, Guid personId, CancellationToken ct)
    {
        if (!await db.People.AnyAsync(p => p.Id == personId && p.DeletedAt == null, ct) ||
            !await db.Members.AnyAsync(m => m.PersonId == personId &&
            (m.Until == null || m.Until > Today) && db.Leases.Any(l =>
                l.HouseholdId == m.HouseholdId && !l.Cancelled && l.Until > Today &&
                m.From < l.Until && (m.Until == null || m.Until > l.From) &&
                db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == buildingId)), ct))
            throw DomainException.NotFound();
    }

    public async Task<Guid> HouseholdBuildingAsync(Guid id, CancellationToken ct)
    {
        var household = await db.Households.SingleOrDefaultAsync(h => h.Id == id, ct) ?? throw DomainException.NotFound();
        var building = household.BuildingId ?? await db.Leases.Where(l => l.HouseholdId == id)
            .Select(l => db.Units.Where(u => u.Id == l.UnitId).Select(u => (Guid?)u.BuildingId).First())
            .FirstOrDefaultAsync(ct) ?? throw DomainException.Forbidden();
        if (await db.Leases.AnyAsync(l => l.HouseholdId == id &&
            db.Units.Any(u => u.Id == l.UnitId && u.BuildingId != building), ct))
            throw DomainException.Forbidden();
        return building;
    }

    public async Task RequireManagerAsync(Guid buildingId, CancellationToken ct)
    {
        if (!await IsManagerAsync(buildingId, ct)) throw DomainException.Forbidden();
    }

    public async Task<IQueryable<Building>> BuildingsAsync(CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        if (await IsAdminAsync(ct)) return db.Buildings.AsNoTracking();
        var ids = db.Roles.Where(r => r.UserAccountId == user.Id &&
            (r.Role == Role.BuildingManager || r.Role == Role.Resident ||
             (r.Role == Role.Technician && db.WorkOrders.Any(w => w.BuildingId == r.BuildingId &&
                 w.TechnicianId == user.Id)))).Select(r => r.BuildingId);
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
        var ownedUnitIds = db.Ownerships.Where(o => o.PersonId == user.PersonId && o.From <= today &&
            (o.Until == null || o.Until > today)).Select(o => o.UnitId);
        return db.Units.Where(u => u.DeletedAt == null && (unitIds.Contains(u.Id) || ownedUnitIds.Contains(u.Id)) &&
            db.Roles.Any(r => r.UserAccountId == user.Id && r.Role == Role.Resident && r.BuildingId == u.BuildingId));
    }

    public async Task<IQueryable<WorkOrder>> WorkOrdersAsync(CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        if (await IsAdminAsync(ct)) return db.WorkOrders;
        return db.WorkOrders.Where(w =>
            db.Roles.Any(r => r.UserAccountId == user.Id && r.BuildingId == w.BuildingId &&
                (r.Role == Role.BuildingManager || (r.Role == Role.Technician && w.TechnicianId == user.Id) ||
                 (r.Role == Role.Resident && w.ReportedBy == user.Id))));
    }

    public async Task<IQueryable<Lease>> ReadableLeasesAsync(Unit unit, CancellationToken ct)
    {
        var query = db.Leases.AsNoTracking().Where(l => l.UnitId == unit.Id);
        if (await IsPropertyEditorAsync(unit.BuildingId, ct)) return query;
        var user = await AccountAsync(ct);
        return query.Where(l => db.Members.Any(m => m.HouseholdId == l.HouseholdId &&
            m.PersonId == user.PersonId && m.From < l.Until &&
            (m.Until == null || m.Until > l.From)) &&
            db.Roles.Any(r => r.UserAccountId == user.Id && r.Role == Role.Resident &&
                r.BuildingId == unit.BuildingId));
    }

    public async Task<IQueryable<Statement>> StatementsAsync(CancellationToken ct, bool ownOnly = false)
    {
        var user = await AccountAsync(ct);
        if (!ownOnly && await IsAdminAsync(ct)) return db.Statements;
        // Financial history follows household membership at the billed period, not the next tenant.
        return db.Statements.Where(s =>
            (!ownOnly && db.Units.Any(u => u.Id == s.UnitId && db.Roles.Any(r => r.UserAccountId == user.Id &&
                r.BuildingId == u.BuildingId && r.Role == Role.BuildingManager))) ||
            db.BillingRuns.Any(run => run.Id == s.BillingRunId &&
                db.Roles.Any(r => r.UserAccountId == user.Id && r.BuildingId == run.BuildingId && r.Role == Role.Resident) &&
                db.Members.Any(m => m.HouseholdId == s.HouseholdId && m.PersonId == user.PersonId &&
                    m.From <= run.From && (m.Until == null || m.Until >= run.Until))));
    }

    public async Task<bool> IsOwnRequestAsync(WorkOrder work, CancellationToken ct)
    {
        var user = await AccountAsync(ct);
        return work.ReportedBy == user.Id && await db.Roles.AnyAsync(r => r.UserAccountId == user.Id &&
            r.BuildingId == work.BuildingId && r.Role == Role.Resident, ct);
    }

    public async Task RequireMeterReaderAsync(Meter meter, CancellationToken ct, bool writing = false)
    {
        if (await IsManagerAsync(meter.BuildingId, ct) || (!writing && await IsAdminAsync(ct))) return;
        if (meter.UnitId is { } unit && await (await ResidentUnitsAsync(ct)).AnyAsync(u => u.Id == unit, ct)) return;
        throw DomainException.Forbidden();
    }

    public async Task<bool> IsStaffAsync(WorkOrder work, CancellationToken ct)
    {
        if (await IsManagerAsync(work.BuildingId, ct)) return true;
        var user = await AccountAsync(ct);
        return work.TechnicianId == user.Id && await db.Roles.AnyAsync(r => r.UserAccountId == user.Id &&
            r.BuildingId == work.BuildingId && r.Role == Role.Technician, ct);
    }
}
