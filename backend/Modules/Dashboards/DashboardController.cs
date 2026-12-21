using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Dashboards;

[ApiController, Route("api/v1/dashboard")]
public sealed class DashboardController(OperationsDbContext db, Access access, TimeProvider time, JobHealth jobs)
    : ControllerBase
{
    [HttpGet("resident")]
    [ProducesResponseType<ResidentDashboard>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Resident([FromQuery, BindRequired] Guid buildingId, CancellationToken ct)
    {
        await RequireRoleAsync(Role.Resident, buildingId, ct);
        var units = (await access.ResidentUnitsAsync(ct)).Where(u => u.BuildingId == buildingId);
        var homes = await units.OrderBy(u => u.Number).Select(u => new HomeSnapshot(u.Id, u.Number,
            db.Floors.Where(f => f.Id == u.FloorId).Select(f => f.Name).First(), u.Area)).ToListAsync(ct);
        var statements = (await access.StatementsAsync(ct, ownOnly: true)).Where(s =>
            db.BillingRuns.Any(r => r.Id == s.BillingRunId && r.BuildingId == buildingId));
        var latest = await (from s in statements
                            join r in db.BillingRuns on s.BillingRunId equals r.Id
                            join u in db.Units on s.UnitId equals u.Id
                            orderby r.IssuedAt descending, r.Until descending, s.Id
                            select new
                            {
                                s.Id,
                                Unit = u.Number,
                                r.From,
                                r.Until,
                                r.DueDate,
                                r.IssuedAt,
                                s.Total,
                                Paid = db.Payments.Where(p => p.StatementId == s.Id).Sum(p => (decimal?)p.Amount) ?? 0m
                            })
            .FirstOrDefaultAsync(ct);
        var statement = latest is null ? null : new StatementSnapshot(latest.Id, latest.Unit, latest.From, latest.Until,
            latest.DueDate, latest.IssuedAt, latest.Total, latest.Paid, latest.Total - latest.Paid);
        var meters = db.Meters.Where(m => m.BuildingId == buildingId && units.Any(u => u.Id == m.UnitId));
        return Ok(new ResidentDashboard(homes, statement, await BalanceAsync(statements, ct), await MeteringAsync(meters, ct)));
    }

    [HttpGet("manager")]
    [ProducesResponseType<ManagerDashboard>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Manager([FromQuery, BindRequired] Guid buildingId, CancellationToken ct)
    {
        await RequireRoleAsync(Role.BuildingManager, buildingId, ct);
        var today = access.Today;
        var now = time.GetUtcNow();
        var units = db.Units.Where(u => u.BuildingId == buildingId && u.DeletedAt == null);
        var leases = db.Leases.Where(l => !l.Cancelled && l.From <= today && l.Until > today &&
            units.Any(u => u.Id == l.UnitId));
        var property = new PropertySnapshot(await db.Buildings.Where(b => b.Id == buildingId).Select(b => b.Name).SingleAsync(ct),
            await db.Floors.CountAsync(f => f.BuildingId == buildingId, ct),
            await units.CountAsync(u => !u.IsCommonSpace, ct), await units.CountAsync(u => u.IsCommonSpace, ct),
            await leases.Select(l => l.UnitId).Distinct().CountAsync(ct), await access.BuildingPeople(buildingId).CountAsync(ct),
            await db.Ownerships.Where(o => units.Any(u => u.Id == o.UnitId) && o.From <= today &&
                (o.Until == null || o.Until > today)).Select(o => o.PersonId).Distinct().CountAsync(ct));
        var work = db.WorkOrders.Where(w => w.BuildingId == buildingId &&
            w.Status != WorkStatus.Closed && w.Status != WorkStatus.Cancelled);
        var states = await work.GroupBy(w => w.Status).Select(g => new { Label = g.Key, Count = g.Count() }).ToListAsync(ct);
        var priorities = await work.GroupBy(w => w.Priority).Select(g => new { Label = g.Key, Count = g.Count() }).ToListAsync(ct);
        var workload = new WorkloadSnapshot(await work.CountAsync(ct),
            await work.CountAsync(w => w.TechnicianId == null && w.Status != WorkStatus.Resolved, ct),
            await work.CountAsync(w => w.Status != WorkStatus.Resolved && (w.SlaBreached || w.DueAt < now), ct),
            await work.CountAsync(w => w.CreatedAt >= now.AddDays(-7), ct),
            await work.CountAsync(w => w.CreatedAt < now.AddDays(-7) && w.CreatedAt >= now.AddDays(-30), ct),
            await work.CountAsync(w => w.CreatedAt < now.AddDays(-30), ct),
            states.Select(s => new CountByLabel(s.Label.ToString(), s.Count)).ToArray(),
            priorities.Select(p => new CountByLabel(p.Label.ToString(), p.Count)).ToArray());
        var statements = db.Statements.Where(s => db.BillingRuns.Any(r => r.Id == s.BillingRunId && r.BuildingId == buildingId));
        var runs = await db.BillingRuns.Where(r => r.BuildingId == buildingId).OrderByDescending(r => r.IssuedAt).ThenBy(r => r.Id)
            .Take(3).Select(r => new BillingPeriodSnapshot(r.Id, r.From, r.Until, r.DueDate, r.IssuedAt, r.SharedCost)).ToListAsync(ct);
        var finance = new FinanceSnapshot(await BalanceAsync(statements, ct), await statements.CountAsync(ct), runs);
        var expiry = new LeaseExpirySnapshot(await leases.CountAsync(l => l.Until <= today.AddDays(30), ct),
            await leases.CountAsync(l => l.Until <= today.AddDays(60), ct),
            await leases.CountAsync(l => l.Until <= today.AddDays(90), ct),
            await leases.Where(l => l.Until <= today.AddDays(90)).OrderBy(l => l.Until).ThenBy(l => l.Id).Take(5)
                .Select(l => new LeaseSnapshot(l.Id, db.Units.Where(u => u.Id == l.UnitId).Select(u => u.Number).First(),
                    db.Households.Where(h => h.Id == l.HouseholdId).Select(h => h.Name).First(), l.Until)).ToListAsync(ct));
        var tariffs = await db.Tariffs.Where(t => t.BuildingId == buildingId && t.EffectiveFrom <= today &&
            !db.Tariffs.Any(newer => newer.BuildingId == buildingId && newer.Utility == t.Utility &&
                newer.EffectiveFrom <= today && newer.EffectiveFrom > t.EffectiveFrom))
            .OrderBy(t => t.Utility).Select(t => new TariffSnapshot(t.Utility, t.EffectiveFrom, t.Rate)).ToListAsync(ct);
        return Ok(new ManagerDashboard(property, workload, finance,
            await MeteringAsync(db.Meters.Where(m => m.BuildingId == buildingId &&
                (m.UnitId == null || db.Units.Any(u => u.Id == m.UnitId && u.DeletedAt == null))), ct), expiry, tariffs));
    }

    [HttpGet("administrator")]
    [ProducesResponseType<PlatformDashboard>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Administrator(CancellationToken ct, Guid? buildingId = null)
    {
        await access.RequireAdminAsync(ct);
        var buildings = db.Buildings.AsNoTracking();
        if (buildingId is { } id)
        {
            if (!await buildings.AnyAsync(b => b.Id == id, ct)) throw DomainException.NotFound();
            buildings = buildings.Where(b => b.Id == id);
        }
        var roles = await db.Roles.Where(r => db.Accounts.Any(a => a.Id == r.UserAccountId && a.Enabled))
            .GroupBy(r => r.Role).Select(g => new { Role = g.Key, Users = g.Select(r => r.UserAccountId).Distinct().Count() }).ToListAsync(ct);
        var overview = await buildings.OrderBy(b => b.Name).ThenBy(b => b.Id).Take(10)
            .Select(b => new BuildingSnapshot(b.Id, b.Name, db.Floors.Count(f => f.BuildingId == b.Id),
                db.Units.Count(u => u.BuildingId == b.Id && u.DeletedAt == null), db.WorkOrders.Count(w => w.BuildingId == b.Id &&
                    w.Status != WorkStatus.Closed && w.Status != WorkStatus.Cancelled))).ToListAsync(ct);
        var sla = await db.SlaPolicies.OrderBy(s => s.Priority).ToListAsync(ct);
        var configuration = new ConfigurationSnapshot(
            await db.ConfigurationEntries.CountAsync(c => c.Enabled && c.Kind == ConfigurationKind.Category, ct),
            await db.ConfigurationEntries.CountAsync(c => c.Enabled && c.Kind == ConfigurationKind.UtilityType, ct),
            sla.Select(s => new SlaSnapshot(s.Priority.ToString(), s.Hours, s.AutoCloseHours)).ToArray());
        return Ok(new PlatformDashboard(await db.Accounts.CountAsync(ct), await db.Accounts.CountAsync(a => a.Enabled, ct),
            await db.Accounts.CountAsync(a => !a.Enabled, ct),
            await db.Accounts.CountAsync(a => a.Enabled && !db.Roles.Any(r => r.UserAccountId == a.Id), ct),
            Enum.GetValues<Role>().Select(role => new CountByLabel(role.ToString(),
                roles.SingleOrDefault(r => r.Role == role)?.Users ?? 0)).ToArray(),
            await buildings.CountAsync(ct), overview, configuration, jobs.Snapshot(),
            await db.Outbox.CountAsync(o => o.DeliveredAt == null, ct)));
    }

    private async Task RequireRoleAsync(Role role, Guid buildingId, CancellationToken ct)
    {
        var user = await access.AccountAsync(ct);
        if (!await db.Roles.AnyAsync(r => r.UserAccountId == user.Id && r.Role == role && r.BuildingId == buildingId, ct))
            throw DomainException.Forbidden();
    }

    private async Task<decimal> BalanceAsync(IQueryable<Statement> statements, CancellationToken ct) =>
        (await statements.SumAsync(s => (decimal?)s.Total, ct) ?? 0m) -
        (await db.Payments.Where(p => statements.Any(s => s.Id == p.StatementId)).SumAsync(p => (decimal?)p.Amount, ct) ?? 0m);

    private async Task<MeteringSnapshot> MeteringAsync(IQueryable<Meter> query, CancellationToken ct)
    {
        var today = access.Today;
        var period = new DateOnly(today.Year, today.Month, 1);
        var active = query.Where(m => m.RetiredOn == null || m.RetiredOn > today);
        var missing = active.Where(m => !db.Readings.Any(r => r.MeterId == m.Id && r.Date >= period && r.Date <= today));
        var meters = await active.OrderBy(m => m.SerialNumber).ThenBy(m => m.Id).Take(5)
            .Select(m => new MeterSnapshot(m.Id, m.SerialNumber, m.Utility,
                db.Readings.Where(r => r.MeterId == m.Id).OrderByDescending(r => r.Date).Select(r => (DateOnly?)r.Date).FirstOrDefault(),
                db.Readings.Where(r => r.MeterId == m.Id).OrderByDescending(r => r.Date).Select(r => (decimal?)r.Value).FirstOrDefault()))
            .ToListAsync(ct);
        return new(period, await active.CountAsync(ct), await missing.CountAsync(ct), meters);
    }
}
