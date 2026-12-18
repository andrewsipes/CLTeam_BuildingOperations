using BuildingOperations.Modules.Maintenance;
using BuildingOperations.Modules.Occupancy;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public sealed class ScheduledOperations(OperationsDbContext db, TimeProvider time, ReadCache cache, AuditFailureWriter failures)
{
    private string correlationId = "";

    public async Task RunAsync(CancellationToken ct)
    {
        var runId = Guid.NewGuid();
        correlationId = runId.ToString("N");
        try { await ExecuteAsync(ct); }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            await failures.WriteSystemAsync("scheduled.run", runId, correlationId, ApiErrors.Describe(exception).Code);
            throw;
        }
    }

    private async Task ExecuteAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Transaction-owned distributed lock: another worker waits, and crashes release it automatically.
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = 'building-operations-jobs',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @result < 0 THROW 51000, 'Could not acquire the scheduled-jobs lock.', 1;
            """, ct);
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var late = await db.WorkOrders.Where(w => !w.SlaBreached && w.DueAt < now &&
            w.Status != WorkStatus.Resolved && w.Status != WorkStatus.Closed && w.Status != WorkStatus.Cancelled)
            .OrderBy(w => w.DueAt).Take(100).ToListAsync(ct);
        foreach (var work in late)
        {
            work.SlaBreached = true;
            Audit("work_order.sla_breached", work.Id, work.BuildingId, now);
            var managers = await ManagerIds(work.BuildingId).ToListAsync(ct);
            foreach (var manager in managers)
                await NotifyAsync($"sla:{work.Id}:{work.DueAt.UtcTicks}:{manager}", "work_order.sla_breached", work.Id, manager, now, ct);
        }
        var reopenCutoff = now.Subtract(WorkOrderRules.ReopenWindow);
        var resolved = await db.WorkOrders.Where(w => w.Status == WorkStatus.Resolved && w.AutoCloseAt <= now &&
                w.ResolvedAt <= reopenCutoff)
            .OrderBy(w => w.AutoCloseAt).Take(100).ToListAsync(ct);
        foreach (var work in resolved)
        {
            work.Status = WorkStatus.Closed;
            db.History.Add(new StatusHistory { WorkOrderId = work.Id, Status = WorkStatus.Closed, At = now });
            Audit("work_order.auto_closed", work.Id, work.BuildingId, now);
            await NotifyAsync($"auto-close:{work.Id}", "work_order.closed", work.Id, work.ReportedBy, now, ct);
        }
        var overdue = await db.Statements.Where(s => !s.Overdue &&
            db.BillingRuns.Any(r => r.Id == s.BillingRunId && r.DueDate < today) &&
            (db.Payments.Where(p => p.StatementId == s.Id).Sum(p => (decimal?)p.Amount) ?? 0) < s.Total)
            .OrderBy(s => s.Id).Take(100).ToListAsync(ct);
        foreach (var statement in overdue)
        {
            statement.Overdue = true;
            var building = await db.BillingRuns.Where(r => r.Id == statement.BillingRunId).Select(r => r.BuildingId).SingleAsync(ct);
            Audit("statement.overdue", statement.Id, building, now);
            foreach (var manager in await ManagerIds(building).ToListAsync(ct))
                await NotifyAsync($"overdue:{statement.Id}:{manager}", "statement.overdue", statement.Id, manager, now, ct);
        }
        var announcements = await db.Announcements.Where(a => !a.Published && !a.Expired && a.PublishAt <= now && a.ExpiresAt > now)
            .OrderBy(a => a.PublishAt).Take(100).ToListAsync(ct);
        foreach (var announcement in announcements)
        {
            announcement.Published = true;
            Audit("announcement.published", announcement.Id, announcement.BuildingId, now);
            var recipients = await AnnouncementRecipients(announcement, today).ToListAsync(ct);
            foreach (var recipient in recipients)
                await NotifyAsync($"announcement:{announcement.Id}:{recipient}", "announcement.published", announcement.Id, recipient, now, ct);
        }
        var expired = await db.Announcements.Where(a => !a.Expired && a.ExpiresAt <= now)
            .OrderBy(a => a.ExpiresAt).Take(100).ToListAsync(ct);
        foreach (var announcement in expired)
        {
            announcement.Expired = true;
            Audit("announcement.expired", announcement.Id, announcement.BuildingId, now);
        }
        await ProcessLeasesAsync(today, now, ct);
        await db.SaveChangesAsync(ct);
        var outbox = await db.Outbox.Where(o => o.DeliveredAt == null).OrderBy(o => o.CreatedAt).Take(500).ToListAsync(ct);
        foreach (var message in outbox)
        {
            db.Notifications.Add(new Notification
            {
                Id = message.Id,
                UserAccountId = message.RecipientId,
                Kind = message.Kind,
                ResourceId = message.ResourceId,
                At = now
            });
            message.DeliveredAt = now;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        cache.Invalidate();
    }

    private async Task ProcessLeasesAsync(DateOnly today, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = today.AddDays(30);
        var eligible = db.Leases.Where(l => l.EndedAt == null && !l.Cancelled);
        var upcoming = eligible.Where(l => l.Until > today && l.Until <= cutoff);
        var reminders = await PendingLeaseReminders(upcoming, today)
            .Select(r => new { Id = r.LeaseId, r.UnitId, r.BuildingId }).Distinct().ToListAsync(ct);
        var endings = await (from lease in eligible
                             join unit in db.Units on lease.UnitId equals unit.Id
                             where lease.OriginalUntil == null && lease.Until <= today
                             orderby lease.Until, lease.Id
                             select new { lease.Id, lease.UnitId, unit.BuildingId }).Take(100).ToListAsync(ct);
        var remindersByUnit = reminders.ToLookup(l => l.UnitId, l => l.Id);
        var endingsByUnit = endings.ToLookup(l => l.UnitId, l => l.Id);

        // Membership writers take the building guard; lease writers may also take the unit guard.
        foreach (var building in reminders.Select(l => l.BuildingId).Distinct().Order())
            await LeaseRules.LockBuildingAsync(db, building, ct);
        foreach (var unit in reminders.Concat(endings).GroupBy(l => l.UnitId).OrderBy(g => g.Key))
        {
            await LeaseRules.LockUnitAsync(db, unit.Key, ct);
            var building = unit.First().BuildingId;
            if (endingsByUnit.Contains(unit.Key))
            {
                var ids = endingsByUnit[unit.Key].ToArray();
                var leases = await eligible.Where(l => ids.Contains(l.Id) && l.OriginalUntil == null &&
                    l.Until <= today).ToListAsync(ct);
                foreach (var lease in leases)
                {
                    lease.EndedAt = now;
                    Audit("lease.ended", lease.Id, building, now);
                }
            }
            if (remindersByUnit.Contains(unit.Key))
            {
                var ids = remindersByUnit[unit.Key].ToArray();
                var pending = await PendingLeaseReminders(upcoming.Where(l => ids.Contains(l.Id)), today).Distinct().ToListAsync(ct);
                foreach (var reminder in pending)
                    EnqueueNotification($"lease-expiry:{reminder.LeaseId}:{reminder.RecipientId}", "lease.expiring",
                        reminder.LeaseId, reminder.RecipientId, now);
            }
        }
    }

    private IQueryable<Guid> ManagerIds(Guid building) =>
        db.Roles.Where(r => r.Role == Role.Administrator || (r.Role == Role.BuildingManager && r.BuildingId == building))
            .Where(r => db.Accounts.Any(a => a.Id == r.UserAccountId && a.Enabled)).Select(r => r.UserAccountId).Distinct();

    private IQueryable<PendingLeaseReminder> PendingLeaseReminders(IQueryable<Lease> leases, DateOnly today) =>
        from lease in leases
        join unit in db.Units on lease.UnitId equals unit.Id
        from grant in db.Roles.Where(r => r.Role == Role.Administrator || r.BuildingId == unit.BuildingId)
        join account in db.Accounts on grant.UserAccountId equals account.Id
        where account.Enabled &&
                   (grant.Role == Role.Administrator || grant.Role == Role.BuildingManager ||
                    grant.Role == Role.Resident &&
                    db.People.Any(p => p.Id == account.PersonId && p.DeletedAt == null) &&
                    db.Members.Any(m => m.PersonId == account.PersonId && m.HouseholdId == lease.HouseholdId &&
                        m.From < lease.Until && (m.Until == null || m.Until > today && m.Until > lease.From))) &&
                   !db.Outbox.Any(o => o.Key == "lease-expiry:" + lease.Id.ToString().ToLower() + ":" + account.Id.ToString().ToLower())
        select new PendingLeaseReminder(lease.Id, lease.UnitId, unit.BuildingId, account.Id);

    private sealed record PendingLeaseReminder(Guid LeaseId, Guid UnitId, Guid BuildingId, Guid RecipientId);

    private IQueryable<Guid> AnnouncementRecipients(Announcement a, DateOnly today) =>
        db.Roles.Where(r => r.BuildingId == a.BuildingId && (a.TargetRole == null || r.Role == a.TargetRole) &&
            db.Accounts.Any(user => user.Id == r.UserAccountId && user.Enabled &&
                (a.FloorId == null || r.Role == Role.Technician && db.WorkOrders.Any(w => w.TechnicianId == user.Id &&
                    w.BuildingId == a.BuildingId && db.Units.Any(u => u.Id == w.UnitId && u.FloorId == a.FloorId)) ||
                    r.Role == Role.Resident && db.Members.Any(m => m.PersonId == user.PersonId && m.From <= today &&
                    (m.Until == null || m.Until > today) &&
                    db.Leases.Any(l => l.HouseholdId == m.HouseholdId && !l.Cancelled && l.From <= today && l.Until > today &&
                        db.Units.Any(u => u.Id == l.UnitId && u.FloorId == a.FloorId))))))
            .Select(r => r.UserAccountId).Distinct();

    private async Task NotifyAsync(string key, string kind, Guid resource, Guid recipient, DateTimeOffset now, CancellationToken ct)
    {
        if (!await db.Outbox.AnyAsync(o => o.Key == key, ct))
            EnqueueNotification(key, kind, resource, recipient, now);
    }

    private void EnqueueNotification(string key, string kind, Guid resource, Guid recipient, DateTimeOffset now) =>
        db.Outbox.Add(new OutboxMessage { Key = key, Kind = kind, ResourceId = resource, RecipientId = recipient, CreatedAt = now });

    private void Audit(string action, Guid resource, Guid building, DateTimeOffset now) =>
        db.Audit.Add(new AuditEntry
        {
            ActorType = "System",
            Action = action,
            ResourceId = resource,
            BuildingId = building,
            At = now,
            CorrelationId = correlationId
        });
}

public sealed class OperationsWorker(IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<OperationsWorker> logger, JobHealth health)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Jobs:Enabled", true)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                health.Start();
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ScheduledOperations>().RunAsync(stoppingToken);
                health.Complete();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                health.Fail();
                FailureLog.Write(logger, LogLevel.Error, "scheduled_processing_failed", exception);
            }
        }
    }
}
