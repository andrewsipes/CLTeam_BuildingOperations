using System.Data.SqlTypes;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BuildingOperations.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class IndexTuningTests : IAsyncLifetime
{
    private const string Baseline = "20261221140000_UnitArchivalAndFixedLayoutSizes";
    private const string InboxIndex = "IX_Notifications_UserAccountId_At_Id";
    private const string OutboxIndex = "IX_Outbox_CreatedAt_Id";
    private static readonly Guid Owner = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherOwner = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private OperationsDbContext db = null!;

    public Task InitializeAsync()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION")
            ?? throw new InvalidOperationException("TEST_SQL_CONNECTION is required."))
        { InitialCatalog = $"BuildingOpsIndexTest_{Guid.NewGuid():N}" };
        db = new OperationsDbContext(new DbContextOptionsBuilder<OperationsDbContext>()
            .UseSqlServer(connection.ConnectionString).Options);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (!db.Database.GetDbConnection().Database.StartsWith("BuildingOpsIndexTest_", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to delete a non-test database.");
        await db.Database.EnsureDeletedAsync();
        await db.DisposeAsync();
    }

    private IQueryable<Notification> Inbox(Guid owner) => db.Notifications.AsNoTracking()
        .Where(n => n.UserAccountId == owner).OrderByDescending(n => n.At).ThenBy(n => n.Id);

    private IQueryable<OutboxMessage> Pending() => db.Outbox.AsNoTracking()
        .Where(o => o.DeliveredAt == null).OrderBy(o => o.CreatedAt).Take(500);

    [Fact]
    public async Task ActualPlansAndMigrationRoundTripPreserveRowsAndImproveRepresentativeReads()
    {
        await db.GetService<IMigrator>().MigrateAsync(Baseline);
        await SeedAsync();
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE STATISTICS dbo.Notifications WITH FULLSCAN; UPDATE STATISTICS dbo.Outbox WITH FULLSCAN;");
        var retained = await RetainedRowsAsync();
        var secondPage = await Inbox(Owner).Skip(25).Take(25).Select(n => n.Id).ToArrayAsync();
        var beforeIndexes = await IndexSizesAsync();
        var beforeInbox = await CaptureAsync(Inbox(Owner).Skip(0).Take(25));
        var beforeOutbox = await CaptureAsync(Pending());

        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        await AssertIndexMetadataAsync();
        var afterInbox = await CaptureAsync(Inbox(Owner).Skip(0).Take(25));
        var afterOutbox = await CaptureAsync(Pending());
        var afterIndexes = await IndexSizesAsync();

        Assert.Equal(beforeInbox.Rows, afterInbox.Rows);
        Assert.Equal(beforeOutbox.Rows, afterOutbox.Rows);
        Assert.Equal(25, afterInbox.Rows.Length);
        Assert.Equal(500, afterOutbox.Rows.Length);
        Assert.Contains(InboxIndex, afterInbox.Metrics.Indexes);
        Assert.Contains(OutboxIndex, afterOutbox.Metrics.Indexes);
        Assert.DoesNotContain("Sort", afterInbox.Metrics.Operators);
        Assert.DoesNotContain("Sort", afterOutbox.Metrics.Operators);
        Assert.True(afterInbox.Metrics.LogicalReads < beforeInbox.Metrics.LogicalReads,
            "The controlled inbox fixture should require fewer logical reads.");
        Assert.True(afterOutbox.Metrics.LogicalReads < beforeOutbox.Metrics.LogicalReads,
            "The controlled pending-outbox fixture should require fewer logical reads.");
        Assert.Equal(secondPage, await Inbox(Owner).Skip(25).Take(25).Select(n => n.Id).ToArrayAsync());
        Assert.Empty(await Inbox(Owner).Skip(20000).Take(25).ToArrayAsync());
        Assert.Equal(retained, await RetainedRowsAsync());

        await db.GetService<IMigrator>().MigrateAsync(Baseline);
        var reverted = await IndexSizesAsync();
        Assert.Contains(reverted, i => i.Name == "IX_Notifications_UserAccountId");
        Assert.Contains(reverted, i => i.Name == "IX_Outbox_DeliveredAt");
        Assert.DoesNotContain(reverted, i => i.Name == InboxIndex || i.Name == OutboxIndex);
        Assert.Equal(retained, await RetainedRowsAsync());
        Assert.Equal(beforeInbox.Rows, (await CaptureAsync(Inbox(Owner).Skip(0).Take(25))).Rows);
        Assert.Equal(beforeOutbox.Rows, (await CaptureAsync(Pending())).Rows);

        await db.Database.MigrateAsync();
        await AssertIndexMetadataAsync();
        Assert.Equal(retained, await RetainedRowsAsync());
        await WriteEvidenceAsync(beforeInbox, afterInbox, beforeOutbox, afterOutbox, beforeIndexes, afterIndexes);
    }

    [Fact]
    public async Task EmptyInboxesTiedDatesReadFlagsAndDeliveryTransitionsKeepExistingSemantics()
    {
        await db.Database.MigrateAsync();
        Assert.Empty(await Inbox(Owner).ToArrayAsync());
        Assert.Empty(await Pending().ToArrayAsync());
        await AddAccountsAsync();
        var notifications = Enumerable.Range(1, 6).Select(i => new Notification
        {
            UserAccountId = i <= 4 ? Owner : OtherOwner,
            At = Epoch,
            Kind = new string('n', 160),
            ResourceId = Guid.NewGuid(),
            Read = i == 1
        }).ToArray();
        var first = new OutboxMessage
        {
            Key = new string('k', 200),
            Kind = new string('o', 100),
            ResourceId = Guid.NewGuid(),
            RecipientId = Owner,
            CreatedAt = Epoch
        };
        var second = new OutboxMessage
        {
            Key = "index-edge-second",
            Kind = "synthetic",
            RecipientId = Owner,
            CreatedAt = Epoch.AddSeconds(1)
        };
        var delivered = new OutboxMessage
        {
            Key = "index-edge-delivered",
            Kind = "synthetic",
            RecipientId = OtherOwner,
            CreatedAt = Epoch.AddDays(-1),
            DeliveredAt = Epoch
        };
        db.AddRange(notifications);
        db.AddRange(first, second, delivered);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var expected = notifications.Take(4).OrderBy(n => new SqlGuid(n.Id)).Select(n => n.Id).ToArray();
        Assert.Equal(expected, await Inbox(Owner).Select(n => n.Id).ToArrayAsync());
        Assert.Equal(expected.Take(2), await Inbox(Owner).Take(2).Select(n => n.Id).ToArrayAsync());
        Assert.Equal(expected.Skip(2), await Inbox(Owner).Skip(2).Take(2).Select(n => n.Id).ToArrayAsync());
        Assert.Equal(3, await Inbox(Owner).CountAsync(n => !n.Read));
        Assert.Equal(3, await db.Notifications.Where(n => n.UserAccountId == Owner && !n.Read)
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.Read, true)));
        Assert.Equal(0, await Inbox(Owner).CountAsync(n => !n.Read));
        Assert.Equal(2, await Inbox(OtherOwner).CountAsync(n => !n.Read));
        var changed = notifications[1];
        Assert.NotEqual(changed.Version, (await Inbox(Owner).SingleAsync(n => n.Id == changed.Id)).Version);
        await db.Notifications.Where(n => n.Id == changed.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.Read, false));
        Assert.Equal(1, await Inbox(Owner).CountAsync(n => !n.Read));

        Assert.Equal(new[] { first.Id, second.Id }, await Pending().Select(o => o.Id).ToArrayAsync());
        await db.Outbox.Where(o => o.Id == first.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.DeliveredAt, Epoch));
        Assert.Equal(new[] { second.Id }, await Pending().Select(o => o.Id).ToArrayAsync());
        await db.Outbox.Where(o => o.Id == delivered.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.DeliveredAt, (DateTimeOffset?)null));
        Assert.Equal(new[] { delivered.Id, second.Id }, await Pending().Select(o => o.Id).ToArrayAsync());
        Assert.Equal(3, await db.Outbox.CountAsync());

        var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO dbo.Outbox (Id, [Key], Kind, ResourceId, RecipientId, CreatedAt, DeliveredAt)
            SELECT {Guid.NewGuid()}, [Key], Kind, ResourceId, RecipientId, CreatedAt, DeliveredAt
            FROM dbo.Outbox WHERE Id = {first.Id}
            """));
        Assert.Equal(2601, duplicate.Number);
        var foreignKey = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO dbo.Notifications (Id, UserAccountId, Kind, ResourceId, At, [Read])
            VALUES ({Guid.NewGuid()}, {Guid.NewGuid()}, N'synthetic', {Guid.NewGuid()}, {Epoch}, 0)
            """));
        Assert.Equal(547, foreignKey.Number);
    }

    private async Task AddAccountsAsync()
    {
        foreach (var id in new[] { Owner, OtherOwner })
        {
            var person = new Person
            {
                DisplayName = "Synthetic index fixture",
                Email = "index-fixture@example.invalid",
                Phone = "+1-555-0100"
            };
            db.People.Add(person);
            db.Accounts.Add(new UserAccount { Id = id, ObjectId = id, PersonId = person.Id });
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    private async Task SeedAsync()
    {
        await AddAccountsAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH Digits AS (SELECT n FROM (VALUES(0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) d(n)),
            Numbers AS (
                SELECT TOP (60000) ROW_NUMBER() OVER (ORDER BY a.n,b.n,c.n,d.n,e.n) AS n
                FROM Digits a CROSS JOIN Digits b CROSS JOIN Digits c CROSS JOIN Digits d CROSS JOIN Digits e)
            INSERT INTO dbo.Outbox (Id, [Key], Kind, ResourceId, RecipientId, CreatedAt, DeliveredAt)
            SELECT CONVERT(uniqueidentifier,CONVERT(binary(16),n)), CONCAT(N'db-c05:',n),
                N'synthetic.index', {Owner}, {Owner}, DATEADD(second,CONVERT(int,n),{Epoch}),
                CASE WHEN n % 100 = 0 THEN NULL ELSE {Epoch} END FROM Numbers;

            WITH Digits AS (SELECT n FROM (VALUES(0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) d(n)),
            Numbers AS (
                SELECT TOP (40000) ROW_NUMBER() OVER (ORDER BY a.n,b.n,c.n,d.n,e.n) AS n
                FROM Digits a CROSS JOIN Digits b CROSS JOIN Digits c CROSS JOIN Digits d CROSS JOIN Digits e)
            INSERT INTO dbo.Notifications (Id, UserAccountId, Kind, ResourceId, At, [Read])
            SELECT CONVERT(uniqueidentifier,CONVERT(binary(16),n)),
                CASE WHEN n % 4 < 2 THEN {Owner} ELSE {OtherOwner} END,
                N'synthetic.index', {Owner}, DATEADD(second,CONVERT(int,n / 2),{Epoch}),
                CONVERT(bit,n % 3) FROM Numbers;
            """);
    }

    private async Task<string> RetainedRowsAsync()
    {
        var notifications = await db.Notifications.AsNoTracking().OrderBy(n => n.Id).ToArrayAsync();
        var outbox = await db.Outbox.AsNoTracking().OrderBy(o => o.Id).ToArrayAsync();
        return JsonSerializer.Serialize(new { notifications, outbox });
    }

    private async Task AssertIndexMetadataAsync()
    {
        var columns = await db.Database.SqlQueryRaw<IndexColumn>("""
            SELECT i.name AS Name, c.name AS [Column], CONVERT(int,ic.key_ordinal) AS Ordinal,
                ic.is_descending_key AS Descending, ic.is_included_column AS Included, i.filter_definition AS Filter
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
            JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
            WHERE i.name IN (N'IX_Notifications_UserAccountId_At_Id', N'IX_Outbox_CreatedAt_Id')
            """).ToListAsync();
        var inbox = columns.Where(c => c.Name == InboxIndex).ToArray();
        Assert.Equal(new[] { "UserAccountId", "At", "Id" },
            inbox.Where(c => !c.Included).OrderBy(c => c.Ordinal).Select(c => c.Column));
        Assert.Equal(new[] { false, true, false },
            inbox.Where(c => !c.Included).OrderBy(c => c.Ordinal).Select(c => c.Descending));
        Assert.Equal(new[] { "Kind", "Read", "ResourceId", "Version" },
            inbox.Where(c => c.Included).Select(c => c.Column).Order());
        Assert.All(inbox, c => Assert.Null(c.Filter));
        var outbox = columns.Where(c => c.Name == OutboxIndex).ToArray();
        Assert.Equal(new[] { "CreatedAt", "Id" },
            outbox.Where(c => !c.Included).OrderBy(c => c.Ordinal).Select(c => c.Column));
        Assert.All(outbox, c => Assert.False(c.Descending));
        Assert.All(outbox, c => Assert.Equal("([DeliveredAt] IS NULL)", c.Filter));
        Assert.Equal(new[] { "DeliveredAt", "Key", "Kind", "RecipientId", "ResourceId", "Version" },
            outbox.Where(c => c.Included).Select(c => c.Column).Order());
        var indexes = await IndexSizesAsync();
        Assert.DoesNotContain(indexes, i => i.Name == "IX_Notifications_UserAccountId" || i.Name == "IX_Outbox_DeliveredAt");
        Assert.Contains(indexes, i => i.Name == "IX_Outbox_Key");
    }

    private Task<List<IndexSize>> IndexSizesAsync() => db.Database.SqlQueryRaw<IndexSize>("""
        SELECT OBJECT_NAME(i.object_id) AS [Table], i.name AS Name,
            SUM(p.row_count) AS Rows, SUM(p.used_page_count) AS UsedPages
        FROM sys.indexes i JOIN sys.dm_db_partition_stats p
            ON p.object_id=i.object_id AND p.index_id=i.index_id
        WHERE i.object_id IN (OBJECT_ID(N'dbo.Notifications'),OBJECT_ID(N'dbo.Outbox'))
        GROUP BY i.object_id,i.name ORDER BY [Table],Name
        """).ToListAsync();

    private async Task<Capture> CaptureAsync<T>(IQueryable<T> query)
    {
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection();
        var messages = new List<string>();
        void OnMessage(object sender, SqlInfoMessageEventArgs args) => messages.Add(args.Message);
        connection.InfoMessage += OnMessage;
        try
        {
            await db.Database.ExecuteSqlRawAsync("SET STATISTICS IO ON; SET STATISTICS XML ON;");
            await using var command = query.CreateDbCommand();
            command.CommandTimeout = 120;
            var rows = new List<string>();
            string? plan = null;
            await using (var reader = await command.ExecuteReaderAsync())
            {
                do
                {
                    if (reader.FieldCount == 1 && reader.GetName(0).Contains("Showplan", StringComparison.Ordinal))
                    {
                        Assert.True(await reader.ReadAsync());
                        Assert.Null(plan);
                        plan = reader.GetString(0);
                    }
                    else
                        while (await reader.ReadAsync())
                        {
                            var values = new object[reader.FieldCount];
                            reader.GetValues(values);
                            rows.Add(JsonSerializer.Serialize(values));
                        }
                } while (await reader.NextResultAsync());
            }
            Assert.NotNull(plan);
            XNamespace ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
            var xml = XDocument.Parse(plan);
            var reads = messages.SelectMany(m => Regex.Matches(m, @"(?<!lob )logical reads (\d+)").Cast<Match>())
                .Sum(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
            Assert.True(reads > 0);
            var operators = xml.Descendants(ns + "RelOp").Select(e => (string)e.Attribute("PhysicalOp")!)
                .Distinct().Order().ToArray();
            var indexes = xml.Descendants(ns + "Object").Attributes("Index")
                .Select(a => a.Value.Trim('[', ']')).Distinct().Order().ToArray();
            var cost = xml.Descendants(ns + "StmtSimple").Attributes("StatementSubTreeCost")
                .Select(a => double.Parse(a.Value, CultureInfo.InvariantCulture)).Single();
            Assert.NotEmpty(xml.Descendants(ns + "RunTimeCountersPerThread"));
            return new Capture(plan, query.ToQueryString(), rows.ToArray(),
                new Metrics(rows.Count, reads, cost, operators, indexes, messages.ToArray()));
        }
        finally
        {
            connection.InfoMessage -= OnMessage;
            try { await db.Database.ExecuteSqlRawAsync("SET STATISTICS XML OFF; SET STATISTICS IO OFF;"); }
            finally { await db.Database.CloseConnectionAsync(); }
        }
    }

    private async Task WriteEvidenceAsync(Capture beforeInbox, Capture afterInbox, Capture beforeOutbox,
        Capture afterOutbox, List<IndexSize> beforeIndexes, List<IndexSize> afterIndexes)
    {
        var directory = Environment.GetEnvironmentVariable("INDEX_EVIDENCE_DIRECTORY");
        if (directory is null) return;
        Directory.CreateDirectory(directory);
        foreach (var (name, capture) in new[]
        {
            ("inbox-before", beforeInbox), ("inbox-after", afterInbox),
            ("outbox-before", beforeOutbox), ("outbox-after", afterOutbox)
        })
            await File.WriteAllTextAsync(Path.Combine(directory, name + ".sqlplan"),
                XDocument.Parse(capture.Plan).ToString() + "\n", new UTF8Encoding(false));
        await File.WriteAllTextAsync(Path.Combine(directory, "inbox.sql"), beforeInbox.Sql + "\n", new UTF8Encoding(false));
        await File.WriteAllTextAsync(Path.Combine(directory, "outbox.sql"), beforeOutbox.Sql + "\n", new UTF8Encoding(false));
        var version = await db.Database.SqlQueryRaw<string>(
            "SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ProductVersion')) AS Value").SingleAsync();
        var compatibility = await db.Database.SqlQueryRaw<int>(
            "SELECT CONVERT(int,compatibility_level) AS Value FROM sys.databases WHERE name=DB_NAME()").SingleAsync();
        await File.WriteAllTextAsync(Path.Combine(directory, "measurements.json"), JsonSerializer.Serialize(new
        {
            RecordedAt = DateTimeOffset.UtcNow,
            SqlServerVersion = version,
            CompatibilityLevel = compatibility,
            Baseline,
            AppliedMigrations = await db.Database.GetAppliedMigrationsAsync(),
            Fixture = new { Notifications = 40000, RecipientNotifications = 20000, Outbox = 60000, Pending = 600 },
            Execution = "Actual parameterized EF commands; full-scan fixture statistics; no index hints or cache clearing.",
            ResultAndRetainedRowEquality = true,
            DowngradeAndReupgrade = true,
            Inbox = new { Before = beforeInbox.Metrics, After = afterInbox.Metrics },
            Outbox = new { Before = beforeOutbox.Metrics, After = afterOutbox.Metrics },
            BeforeIndexes = beforeIndexes,
            AfterIndexes = afterIndexes
        }, Json) + "\n", new UTF8Encoding(false));
    }

    public sealed record IndexColumn(string Name, string Column, int Ordinal, bool Descending, bool Included, string? Filter);
    public sealed record IndexSize(string Table, string Name, long Rows, long UsedPages);
    private sealed record Metrics(int ReturnedRows, int LogicalReads, double EstimatedSubtreeCost,
        string[] Operators, string[] Indexes, string[] StatisticsIo);
    private sealed record Capture(string Plan, string Sql, string[] Rows, Metrics Metrics);
}
