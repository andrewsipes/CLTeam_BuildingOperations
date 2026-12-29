using System.Data.Common;
using System.Net.Http.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task ScheduledAutoCloseNotifiesOnceForEachResolutionAfterManagerReopens()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.Resolved;
        work.ResolvedAt = now.AddDays(-8);
        work.AutoCloseAt = now.AddDays(-1);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<ScheduledOperations>().RunAsync(default);
        Assert.Equal(WorkStatus.Closed, work.Status);

        using var manager = factory.Client(ApiFactory.ManagerOid);
        foreach (var status in new[] { "InProgress", "Resolved" })
        {
            (await manager.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions",
                new { status, version = work.Version })).EnsureSuccessStatusCode();
            await db.Entry(work).ReloadAsync();
        }
        var jobs = new ScheduledOperations(db, new WorkOrderClock(now.AddDays(8)),
            scope.ServiceProvider.GetRequiredService<ReadCache>(),
            scope.ServiceProvider.GetRequiredService<AuditFailureWriter>());
        await jobs.RunAsync(default);
        await jobs.RunAsync(default);
        Assert.Equal(WorkStatus.Closed, work.Status);
        Assert.Equal(2, await db.Outbox.CountAsync(o => o.ResourceId == work.Id && o.Key.StartsWith("auto-close:")));
        Assert.Equal(2, await db.Notifications.CountAsync(n => n.ResourceId == work.Id && n.Kind == "work_order.closed"));
        Assert.Equal(2, await db.History.CountAsync(h => h.WorkOrderId == work.Id && h.Status == WorkStatus.Closed));
    }

    [Fact]
    public async Task ScheduledLeaseReminderBacklogIsBoundedAndDrainsWithoutDuplicateDelivery()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var leases = Enumerable.Range(0, 101).Select(index =>
        {
            var unit = new Unit
            {
                BuildingId = factory.BuildingId,
                FloorId = factory.FloorId,
                Number = $"job-backlog-{index}",
                Area = 40
            };
            db.Units.Add(unit);
            return new Lease
            {
                UnitId = unit.Id,
                HouseholdId = factory.HouseholdId,
                From = today.AddMonths(-1),
                Until = today.AddDays(15),
                MonthlyRent = 100
            };
        }).ToArray();
        db.Leases.AddRange(leases);
        await db.SaveChangesAsync();
        var ids = leases.Select(l => l.Id).ToArray();
        var jobs = scope.ServiceProvider.GetRequiredService<ScheduledOperations>();
        await jobs.RunAsync(default);
        var firstBatch = await db.Outbox.Where(o => ids.Contains(o.ResourceId) && o.Kind == "lease.expiring")
            .Select(o => o.ResourceId).Distinct().CountAsync();
        Assert.InRange(firstBatch, 1, 100);
        await jobs.RunAsync(default);
        Assert.Equal(101, await db.Outbox.Where(o => ids.Contains(o.ResourceId) && o.Kind == "lease.expiring")
            .Select(o => o.ResourceId).Distinct().CountAsync());
        var notifications = await db.Notifications.CountAsync();
        await jobs.RunAsync(default);
        Assert.Equal(notifications, await db.Notifications.CountAsync());
        Assert.Equal(101, await db.Notifications.CountAsync(n => ids.Contains(n.ResourceId) &&
            n.UserAccountId == factory.ResidentId && n.Kind == "lease.expiring"));
    }

    [Fact]
    public async Task ScheduledJobsRespectBoundariesAndConcurrentRerunsAreNoOps()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var breach = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        breach.DueAt = now.AddTicks(-1);
        var close = new WorkOrder
        {
            BuildingId = factory.BuildingId,
            UnitId = factory.UnitId,
            ReportedBy = factory.ResidentId,
            Title = "Synthetic auto-close",
            CreatedAt = now.AddDays(-9),
            DueAt = now.AddDays(-8),
            Status = WorkStatus.Resolved,
            ResolvedAt = now.AddDays(-7),
            AutoCloseAt = now
        };
        var dueNow = new WorkOrder
        {
            BuildingId = factory.BuildingId,
            UnitId = factory.UnitId,
            ReportedBy = factory.ResidentId,
            Title = "Synthetic due boundary",
            CreatedAt = now.AddDays(-1),
            DueAt = now
        };
        db.WorkOrders.AddRange(close, dueNow);
        var lease = new Lease
        {
            UnitId = AddScheduledUnit(db, "job-ended").Id,
            HouseholdId = factory.HouseholdId,
            From = today.AddMonths(-1),
            Until = today
        };
        db.Leases.Add(lease);
        Announcement Notice(DateTimeOffset publish, DateTimeOffset expire) => new()
        {
            BuildingId = factory.BuildingId,
            TargetRole = Role.Resident,
            Title = "Synthetic boundary",
            Body = "Private notice body",
            PublishAt = publish,
            ExpiresAt = expire
        };
        var live = Notice(now, now.AddHours(1));
        var missed = Notice(now.AddHours(-2), now);
        var expired = Notice(now.AddHours(-2), now);
        expired.Published = true;
        var future = Notice(now.AddTicks(1), now.AddHours(1));
        var withdrawn = Notice(now.AddHours(-1), now.AddHours(1));
        withdrawn.Expired = true;
        db.Announcements.AddRange(live, missed, expired, future, withdrawn);
        var statements = new List<Statement>();
        for (var index = 0; index < 4; index++)
        {
            var run = new BillingRun
            {
                BuildingId = factory.BuildingId,
                From = today.AddYears(-2).AddMonths(index),
                Until = today.AddYears(-2).AddMonths(index + 1),
                IssuedAt = now.AddDays(-3),
                DueDate = index == 3 ? today : today.AddDays(-1)
            };
            var statement = new Statement
            {
                BillingRunId = run.Id,
                UnitId = factory.UnitId,
                HouseholdId = factory.HouseholdId,
                Total = 100
            };
            db.BillingRuns.Add(run);
            db.Statements.Add(statement);
            statements.Add(statement);
            if (index is 1 or 2)
                db.Payments.Add(new SimulatedPayment
                {
                    StatementId = statement.Id,
                    ActorId = factory.ResidentId,
                    IdempotencyKey = Guid.NewGuid(),
                    At = now.AddDays(-1),
                    Amount = index == 1 ? 25 : 100
                });
        }
        await db.SaveChangesAsync();

        async Task<ScheduledRunResult> Run()
        {
            await using var workerScope = factory.Services.CreateAsyncScope();
            var services = workerScope.ServiceProvider;
            return await new ScheduledOperations(services.GetRequiredService<OperationsDbContext>(),
                new WorkOrderClock(now), services.GetRequiredService<ReadCache>(),
                services.GetRequiredService<AuditFailureWriter>()).RunAsync(default);
        }
        var runs = await Task.WhenAll(Run(), Run());
        var committed = Assert.Single(runs, run => run.SlaBreaches == 1);
        var repeated = Assert.Single(runs, run => run.SlaBreaches == 0);
        Assert.Equal(1, committed.AutoClosures);
        Assert.Equal(2, committed.OverdueStatements);
        Assert.Equal(1, committed.AnnouncementsPublished);
        Assert.Equal(2, committed.AnnouncementsExpired);
        Assert.Equal(now, committed.StartedAt);
        Assert.Equal(now, committed.CompletedAt);
        AssertScheduledNoOp(repeated);
        AssertScheduledNoOp(await Run());
        db.ChangeTracker.Clear();
        Assert.True((await db.WorkOrders.SingleAsync(w => w.Id == breach.Id)).SlaBreached);
        Assert.False((await db.WorkOrders.SingleAsync(w => w.Id == dueNow.Id)).SlaBreached);
        Assert.Equal(WorkStatus.Closed, (await db.WorkOrders.SingleAsync(w => w.Id == close.Id)).Status);
        Assert.Equal(now, (await db.Leases.SingleAsync(l => l.Id == lease.Id)).EndedAt);
        Assert.True((await db.Announcements.SingleAsync(a => a.Id == live.Id)).Published);
        Assert.True((await db.Announcements.SingleAsync(a => a.Id == missed.Id)).Expired);
        Assert.True((await db.Announcements.SingleAsync(a => a.Id == expired.Id)).Expired);
        Assert.False((await db.Announcements.SingleAsync(a => a.Id == future.Id)).Published);
        Assert.False((await db.Announcements.SingleAsync(a => a.Id == withdrawn.Id)).Published);
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.ResourceId == live.Id));
        Assert.False(await db.Notifications.AnyAsync(n => n.ResourceId == missed.Id ||
            n.ResourceId == expired.Id || n.ResourceId == future.Id || n.ResourceId == withdrawn.Id));
        Assert.True((await db.Statements.SingleAsync(s => s.Id == statements[0].Id)).Overdue);
        Assert.True((await db.Statements.SingleAsync(s => s.Id == statements[1].Id)).Overdue);
        Assert.False((await db.Statements.SingleAsync(s => s.Id == statements[2].Id)).Overdue);
        Assert.False((await db.Statements.SingleAsync(s => s.Id == statements[3].Id)).Overdue);
        Assert.Equal(committed.NotificationsDelivered, await db.Notifications.CountAsync());
        Assert.Equal(committed.LeasesEnded, await db.Audit.CountAsync(a =>
            a.Action == "lease.ended" && a.CorrelationId == committed.RunId.ToString("N")));
    }

    [Fact]
    public async Task ScheduledOverdueRechecksTheBalanceWhenAPaymentWinsTheStatementGuard()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var run = new BillingRun
        {
            BuildingId = factory.BuildingId,
            From = today.AddYears(-2),
            Until = today.AddYears(-2).AddMonths(1),
            IssuedAt = now.AddDays(-3),
            DueDate = today.AddDays(-1)
        };
        var statement = new Statement
        {
            BillingRunId = run.Id,
            UnitId = factory.UnitId,
            HouseholdId = factory.HouseholdId,
            Total = 100
        };
        db.BillingRuns.Add(run);
        db.Statements.Add(statement);
        await db.SaveChangesAsync();
        var gate = new ScheduledStatementGate();
        var options = new DbContextOptionsBuilder<OperationsDbContext>()
            .UseSqlServer(db.Database.GetConnectionString()).AddInterceptors(gate).Options;
        await using var workerDb = new OperationsDbContext(options);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var processing = new ScheduledOperations(workerDb, new WorkOrderClock(now),
            services.GetRequiredService<ReadCache>(), services.GetRequiredService<AuditFailureWriter>()).RunAsync(timeout.Token);
        try
        {
            var first = await Task.WhenAny(gate.Reached.Task, processing).WaitAsync(timeout.Token);
            if (first == processing) await processing;
            Assert.True(gate.Reached.Task.IsCompletedSuccessfully);
            using var manager = factory.Client(ApiFactory.ManagerOid);
            (await manager.PostAsJsonAsync($"/api/v1/statements/{statement.Id}/simulated-payments",
                new
                {
                    amount = 100m,
                    idempotencyKey = Guid.NewGuid(),
                    paymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
                    method = "Cash",
                    reference = "Synthetic worker race receipt"
                }, timeout.Token)).EnsureSuccessStatusCode();
        }
        finally
        {
            gate.Continue.TrySetResult();
            await processing;
        }
        Assert.Equal(0, (await processing).OverdueStatements);
        await db.Entry(statement).ReloadAsync();
        Assert.False(statement.Overdue);
        Assert.False(await db.Outbox.AnyAsync(o => o.ResourceId == statement.Id && o.Kind == "statement.overdue"));
    }

    [Fact]
    public async Task ScheduledOutboxDrainsAcrossRunsAndShutdownCancellationIsNotAFailure()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        var messages = Enumerable.Range(0, 501).Select(index => new OutboxMessage
        {
            Key = $"scheduled-backlog:{index}",
            Kind = "synthetic.scheduled",
            RecipientId = factory.ResidentId,
            ResourceId = factory.WorkOrderId,
            CreatedAt = now
        }).ToArray();
        db.Outbox.AddRange(messages);
        await db.SaveChangesAsync();
        var jobs = new ScheduledOperations(db, new WorkOrderClock(now), services.GetRequiredService<ReadCache>(),
            services.GetRequiredService<AuditFailureWriter>());

        Assert.Equal(500, (await jobs.RunAsync(default)).NotificationsDelivered);
        var expected = await db.Outbox.CountAsync();
        Assert.Equal(expected - 500, (await jobs.RunAsync(default)).NotificationsDelivered);
        AssertScheduledNoOp(await jobs.RunAsync(default));
        Assert.False(await db.Outbox.AnyAsync(o => o.DeliveredAt == null));
        var ids = messages.Select(message => message.Id).ToArray();
        Assert.Equal(501, await db.Notifications.CountAsync(n => ids.Contains(n.Id) && n.Kind == "synthetic.scheduled"));

        using var shutdown = new CancellationTokenSource();
        shutdown.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => jobs.RunAsync(shutdown.Token));
        Assert.False(await db.Audit.AnyAsync(a => a.Action == "scheduled.run" && a.Outcome == "Failure"));
        Assert.Equal(expected, await db.Notifications.CountAsync());
    }

    [Fact]
    public async Task ScheduledWorkerCancellationRecordsEachJobWithoutClaimingCommitOrFailure()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.DueAt = DateTimeOffset.UtcNow.AddDays(-1);
        await db.SaveChangesAsync();
        await using var held = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = 'building-operations-jobs',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @result < 0 THROW 51000, 'Could not acquire the test jobs lock.', 1;
            """);
        var holder = await db.Database.SqlQuery<short>($"SELECT @@SPID AS [Value]").SingleAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jobs:Enabled"] = "true"
        }).Build();
        var health = new JobHealth(TimeProvider.System, configuration);
        using var logs = new FailureLogCapture(LogLevel.Information);
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(logs));
        using var worker = new OperationsWorker(factory.Services.GetRequiredService<IServiceScopeFactory>(),
            configuration, loggers.CreateLogger<OperationsWorker>(), health, TimeProvider.System);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await worker.StartAsync(timeout.Token);
        try
        {
            while (await db.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests
                WHERE blocking_session_id = {holder}
                """).SingleAsync(timeout.Token) == 0)
                await Task.Delay(25, timeout.Token);
            Assert.Equal("Running", health.Snapshot().Status);
        }
        finally { await worker.StopAsync(CancellationToken.None); }
        await held.RollbackAsync();
        var cancelled = logs.Entries.Where(entry => entry.State.Contains(new("Outcome", "Cancelled"))).ToArray();
        Assert.True(cancelled.Length == 5, logs.Serialized);
        Assert.All(cancelled, entry =>
        {
            Assert.Contains(new KeyValuePair<string, object?>("CommitConfirmed", false), entry.State);
            Assert.Contains(new KeyValuePair<string, object?>("StateChanges", null), entry.State);
        });
        Assert.DoesNotContain(logs.Entries, entry => entry.Level >= LogLevel.Error ||
            entry.State.Contains(new("Outcome", "Success")));
        Assert.False(await db.Audit.AnyAsync(a => a.Action == "scheduled.run" && a.Outcome == "Failure"));
        Assert.False(await db.WorkOrders.Where(w => w.Id == work.Id).Select(w => w.SlaBreached).SingleAsync());
        Assert.Empty(await db.Outbox.ToListAsync());
    }

    [Fact]
    public async Task ScheduledWorkerRecordsFailureAndCommittedRecoveryUsingFreshScopes()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.DueAt = DateTimeOffset.UtcNow.AddDays(-1);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER [TR_Test_ScheduledDeliveryFailure] ON [Notifications] AFTER INSERT AS
            BEGIN
                THROW 51002, 'Synthetic private payload must not appear in logs.', 1;
            END
            """);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jobs:Enabled"] = "true"
        }).Build();
        var health = new JobHealth(TimeProvider.System, configuration);
        using var logs = new FailureLogCapture(LogLevel.Information);
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(logs));
        using var worker = new OperationsWorker(factory.Services.GetRequiredService<IServiceScopeFactory>(),
            configuration, loggers.CreateLogger<OperationsWorker>(), health, TimeProvider.System);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(100));
        await worker.StartAsync(timeout.Token);
        try
        {
            await WaitForScheduledLogAsync(() => logs.Entries.Any(e =>
                e.State.Contains(new("ErrorCode", "scheduled_processing_failed"))), timeout.Token);
            Assert.Equal("Failed", health.Snapshot().Status);
            Assert.Equal(1, health.Snapshot().ConsecutiveFailures);
            Assert.False(await db.WorkOrders.AsNoTracking().Where(w => w.Id == work.Id).Select(w => w.SlaBreached).SingleAsync());
            Assert.Empty(await db.Outbox.ToListAsync());
            var failed = Assert.Single(await db.Audit.Where(a => a.Action == "scheduled.run" && a.Outcome == "Failure").ToListAsync());
            var failedJobs = logs.Entries.Where(entry => entry.State.Contains(new("Outcome", "BatchFailed"))).ToArray();
            Assert.Equal(5, failedJobs.Length);
            Assert.All(failedJobs, entry =>
            {
                Assert.Contains(new KeyValuePair<string, object?>("RunId", failed.ResourceId), entry.State);
                Assert.Contains(new KeyValuePair<string, object?>("CommitConfirmed", false), entry.State);
                Assert.Contains(new KeyValuePair<string, object?>("StateChanges", null), entry.State);
            });
            Assert.DoesNotContain(logs.Entries, entry => entry.State.Contains(new("Outcome", "Success")));
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [TR_Test_ScheduledDeliveryFailure];");
            await WaitForScheduledLogAsync(() => logs.Entries.Any(e => e.State.Contains(new("Outcome", "Success"))), timeout.Token);
        }
        finally { await worker.StopAsync(CancellationToken.None); }
        var recorded = Assert.Single(logs.Entries, entry => entry.State.Contains(new("Outcome", "Success")) &&
            !entry.State.Any(field => field.Key == "JobName"));
        var fields = recorded.State.ToDictionary(field => field.Key, field => field.Value);
        Assert.Equal(1, fields["SlaBreaches"]);
        Assert.IsType<Guid>(fields["RunId"]);
        Assert.True(Assert.IsType<DateTimeOffset>(fields["CompletedAtUtc"]) >=
            Assert.IsType<DateTimeOffset>(fields["StartedAtUtc"]));
        Assert.Equal(health.Snapshot().LastCompletedAt!.Value.Offset, TimeSpan.Zero);
        Assert.Equal("Healthy", health.Snapshot().Status);
        Assert.Equal(0, health.Snapshot().ConsecutiveFailures);
        Assert.NotNull(health.Snapshot().LastFailedAt);
        var successfulJobs = logs.Entries.Where(entry => entry.State.Contains(new("Outcome", "Success")) &&
            entry.State.Any(field => field.Key == "JobName")).ToArray();
        Assert.Equal(5, successfulJobs.Length);
        Assert.Equal(new[] { "M3-06", "M4-10", "M4-11", "M5-08", "M6-02" },
            successfulJobs.Select(entry => Assert.IsType<string>(
                entry.State.Single(field => field.Key == "RequirementId").Value)).Order());
        Assert.All(successfulJobs, entry =>
        {
            Assert.Contains(new KeyValuePair<string, object?>("RunId", fields["RunId"]), entry.State);
            Assert.Contains(new KeyValuePair<string, object?>("CommitConfirmed", true), entry.State);
            var job = entry.State.ToDictionary(field => field.Key, field => field.Value);
            Assert.True(Assert.IsType<DateTimeOffset>(job["BatchFinishedAtUtc"]) >=
                Assert.IsType<DateTimeOffset>(job["BatchStartedAtUtc"]));
        });
        Assert.Contains(successfulJobs, entry => entry.State.Contains(new("JobName", "sla_breach")) &&
            entry.State.Contains(new("StateChanges", 1)));
        Assert.DoesNotContain("Synthetic private payload", logs.Serialized);
        Assert.All(logs.Entries, entry => Assert.False(entry.HasException));
    }

    private Unit AddScheduledUnit(OperationsDbContext db, string number)
    {
        var unit = new Unit { BuildingId = factory.BuildingId, FloorId = factory.FloorId, Number = number, Area = 40 };
        db.Units.Add(unit);
        return unit;
    }

    private static void AssertScheduledNoOp(ScheduledRunResult run)
    {
        Assert.Equal(new int[8], new[]
        {
            run.SlaBreaches, run.AutoClosures, run.OverdueStatements, run.AnnouncementsPublished,
            run.AnnouncementsExpired, run.LeasesEnded, run.LeaseReminders, run.NotificationsDelivered
        });
    }

    private static async Task WaitForScheduledLogAsync(Func<bool> ready, CancellationToken ct)
    {
        while (!ready()) await Task.Delay(TimeSpan.FromMilliseconds(50), ct);
    }

    private sealed class ScheduledStatementGate : DbCommandInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("SELECT [Id] FROM [Statements] WITH (UPDLOCK, HOLDLOCK)", StringComparison.Ordinal))
            {
                Reached.TrySetResult();
                await Continue.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
}
