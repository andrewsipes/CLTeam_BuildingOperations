using BuildingOperations.Shared;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class ProgrammableDataObjectTests : IAsyncLifetime
{
    private const string Baseline = "20261222122228_NotificationQueueIndexes";
    private static readonly DateOnly Due = new(2026, 12, 22);
    private OperationsDbContext db = null!;

    public Task InitializeAsync()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION")
            ?? throw new InvalidOperationException("TEST_SQL_CONNECTION is required."))
        { InitialCatalog = $"BuildingOpsObjectsTest_{Guid.NewGuid():N}" };
        db = new OperationsDbContext(new DbContextOptionsBuilder<OperationsDbContext>()
            .UseSqlServer(connection.ConnectionString).Options);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (!db.Database.GetDbConnection().Database.StartsWith("BuildingOpsObjectsTest_", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to delete a non-test database.");
        await db.Database.EnsureDeletedAsync();
        await db.DisposeAsync();
    }

    [Fact]
    public async Task ViewAggregatesPaymentsWithoutLineFanoutAndRetainsHistoricalIdentity()
    {
        await db.Database.MigrateAsync();
        var fixture = await SeedAsync();
        var rows = await db.Database.SqlQueryRaw<BalanceRow>(
            "SELECT [StatementId], [BuildingId], [UnitId], [HouseholdId], [Total], [Paid], [Balance] FROM dbo.StatementBalances")
            .ToListAsync();
        Assert.Equal(4, rows.Count);
        var partial = Assert.Single(rows, r => r.StatementId == fixture.Partial.Id);
        Assert.Equal((100.0001m, 30m, 70.0001m), (partial.Total, partial.Paid, partial.Balance));
        Assert.Equal(fixture.Partial.UnitId, partial.UnitId);
        Assert.Equal(fixture.Partial.HouseholdId, partial.HouseholdId);
        Assert.Equal(0m, Assert.Single(rows, r => r.StatementId == fixture.Paid.Id).Balance);
        Assert.Equal((0m, 0m), (Assert.Single(rows, r => r.StatementId == fixture.Zero.Id).Paid,
            Assert.Single(rows, r => r.StatementId == fixture.Zero.Id).Balance));

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.Units SET DeletedAt = {DateTimeOffset.UtcNow} WHERE Id = {fixture.Partial.UnitId}");
        Assert.Equal(4, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.StatementBalances").SingleAsync());
        var retained = await db.Database.SqlQuery<BalanceRow>($"""
            SELECT [StatementId], [BuildingId], [UnitId], [HouseholdId], [Total], [Paid], [Balance]
            FROM dbo.StatementBalances WHERE StatementId = {fixture.Partial.Id}
            """).SingleAsync();
        Assert.Equal(partial.HouseholdId, retained.HouseholdId);
        Assert.Equal(partial.Balance, retained.Balance);
        var beforeRejectedWrite = await RetainedAsync();
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.StatementBalances SET Total = Total + 1 WHERE StatementId = {fixture.Partial.Id}"));
        Assert.Equal(beforeRejectedWrite, await RetainedAsync());
    }

    [Fact]
    public async Task BuildingFunctionIsComposableAndNeverTreatsNullOrUnknownScopeAsGlobal()
    {
        await db.Database.MigrateAsync();
        var fixture = await SeedAsync();
        var rows = await Balances(fixture.BuildingId).OrderBy(r => r.StatementId).ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(fixture.BuildingId, r.BuildingId));
        Assert.DoesNotContain(rows, r => r.StatementId == fixture.Other.Id);
        Assert.Equal(1, await Balances(fixture.BuildingId).CountAsync(r => r.Balance > 0));
        Assert.Empty(await Balances(Guid.NewGuid()).ToListAsync());
        Assert.Empty(await Balances(Guid.Empty).ToListAsync());
        Assert.Empty(await Balances(null).ToListAsync());
        Assert.Single(await Balances(fixture.OtherBuildingId).ToListAsync());
    }

    [Fact]
    public async Task OutstandingFunctionUsesCurrentBalanceAndStrictExplicitDueDateNotStoredOverdueFlag()
    {
        await db.Database.MigrateAsync();
        var fixture = await SeedAsync();
        Assert.Empty(await Outstanding(fixture.BuildingId, Due.AddDays(-1)).ToListAsync());
        Assert.Empty(await Outstanding(fixture.BuildingId, Due).ToListAsync());
        var late = Assert.Single(await Outstanding(fixture.BuildingId, Due.AddDays(1)).ToListAsync());
        Assert.Equal(fixture.Partial.Id, late.StatementId);
        Assert.Equal(1, late.DaysPastDue);
        Assert.Equal(70.0001m, late.Balance);
        Assert.Empty(await Outstanding(null, Due.AddDays(1)).ToListAsync());
        Assert.Empty(await Outstanding(fixture.BuildingId, null).ToListAsync());
        Assert.Empty(await Outstanding(Guid.NewGuid(), Due.AddDays(1)).ToListAsync());
        Assert.Equal(fixture.Other.Id, Assert.Single(
            await Outstanding(fixture.OtherBuildingId, Due.AddDays(1)).ToListAsync()).StatementId);
        // A privileged writer can overpay; reporting must expose the credit, not clamp it.
        db.Payments.Add(Payment(fixture.Partial.Id, fixture.ActorId, 70.01m));
        await db.SaveChangesAsync();
        Assert.Equal(-0.0099m, (await Balances(fixture.BuildingId)
            .SingleAsync(r => r.StatementId == fixture.Partial.Id)).Balance);
        Assert.Empty(await Outstanding(fixture.BuildingId, Due.AddDays(1)).ToListAsync());
        // The date selects due-date eligibility, not a reconstruction of past payment state.
        Assert.Empty(await Outstanding(fixture.BuildingId, Due.AddDays(30)).ToListAsync());
    }

    [Fact]
    public async Task MigrationRoundTripPreservesRowsAndTriggersAndCreatesObjectsOnAnEmptyDatabase()
    {
        await db.GetService<IMigrator>().MigrateAsync(Baseline);
        var fixture = await SeedAsync();
        var retained = await RetainedAsync();
        Assert.Equal(0, await ObjectCountAsync());
        await db.Database.MigrateAsync();
        Assert.Equal(3, await ObjectCountAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(retained, await RetainedAsync());
        await db.GetService<IMigrator>().MigrateAsync(Baseline);
        Assert.Equal(0, await ObjectCountAsync());
        Assert.Equal(retained, await RetainedAsync());
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.triggers WHERE name = N'TR_Payments_AuditCapture' AND is_disabled = 0").SingleAsync());
        await db.Database.MigrateAsync();
        Assert.Equal(3, await ObjectCountAsync());
        Assert.Equal(retained, await RetainedAsync());
        Assert.Equal(3, await Balances(fixture.BuildingId).CountAsync());
    }

    [Fact]
    public async Task IdempotentUpgradeScriptCanRunTwiceWithoutChangingData()
    {
        await db.GetService<IMigrator>().MigrateAsync(Baseline);
        await SeedAsync();
        var retained = await RetainedAsync();
        var script = db.GetService<IMigrator>().GenerateScript(Baseline,
            "20261222193000_StatementReconciliationObjects", MigrationsSqlGenerationOptions.Idempotent);
        var batches = Regex.Split(script, @"(?m)^\s*GO\s*$").Where(b => !string.IsNullOrWhiteSpace(b)).ToArray();
        await db.Database.OpenConnectionAsync();
        try
        {
            for (var run = 0; run < 2; run++)
                foreach (var batch in batches)
                    await db.Database.ExecuteSqlRawAsync(batch);
        }
        finally { await db.Database.CloseConnectionAsync(); }
        Assert.Equal(3, await ObjectCountAsync());
        Assert.DoesNotContain("20261222193000_StatementReconciliationObjects", await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(retained, await RetainedAsync());
    }

    [Fact]
    public async Task ViewPreservesAggregatesLargerThanAnIndividualAmountAndExposesCredits()
    {
        await db.Database.MigrateAsync();
        var fixture = await SeedAsync();
        db.Payments.AddRange(Enumerable.Range(0, 3)
            .Select(_ => Payment(fixture.Other.Id, fixture.ActorId, 90_000_000_000_000m)));
        await db.SaveChangesAsync();
        var row = Assert.Single(await Balances(fixture.OtherBuildingId).ToListAsync());
        Assert.Equal(270_000_000_000_000m, row.Paid);
        Assert.Equal(-269_999_999_999_923m, row.Balance);
        Assert.Empty(await Outstanding(fixture.OtherBuildingId, DateOnly.MaxValue).ToListAsync());
    }

    [Fact]
    public async Task ObjectsReturnNoRowsForEmptyDataAndPaymentTriggerRollsBackWithMultiRowWrite()
    {
        await db.Database.MigrateAsync();
        Assert.Equal(3, await ObjectCountAsync());
        Assert.Empty(await db.Database.SqlQueryRaw<BalanceRow>(
            "SELECT [StatementId], [BuildingId], [UnitId], [HouseholdId], [Total], [Paid], [Balance] FROM dbo.StatementBalances").ToListAsync());
        Assert.Empty(await Balances(Guid.NewGuid()).ToListAsync());
        Assert.Empty(await Outstanding(Guid.NewGuid(), Due).ToListAsync());
        var fixture = await SeedAsync();
        var before = await RetainedAsync();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var key1 = Guid.NewGuid();
            var key2 = Guid.NewGuid();
            var at = DateTimeOffset.UtcNow;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO dbo.Payments ([Id], [StatementId], [ActorId], [IdempotencyKey], [Amount], [At])
                VALUES ({first}, {fixture.Partial.Id}, {fixture.ActorId}, {key1}, 1.00, {at}),
                       ({second}, {fixture.Partial.Id}, {fixture.ActorId}, {key2}, 2.00, {at});
                """);
            var audit = await db.Audit.Where(a => a.ResourceId == first || a.ResourceId == second).ToListAsync();
            Assert.Equal(2, audit.Count);
            Assert.All(audit, a =>
            {
                Assert.Equal("database.SimulatedPayment.inserted", a.Action);
                Assert.Equal(fixture.BuildingId, a.BuildingId);
                Assert.Equal("Unknown", a.ActorType);
                Assert.Contains("DatabaseTrigger", a.ChangesJson);
                Assert.Equal("Success", a.Outcome);
            });
            Assert.Single(audit.Select(a => a.CorrelationId).Distinct());
            Assert.Equal(67.0001m, (await Balances(fixture.BuildingId).SingleAsync(r => r.StatementId == fixture.Partial.Id)).Balance);
            await transaction.RollbackAsync();
        }
        Assert.Equal(before, await RetainedAsync());
        Assert.Equal(70.0001m, (await Balances(fixture.BuildingId).SingleAsync(r => r.StatementId == fixture.Partial.Id)).Balance);
    }

    private IQueryable<BalanceRow> Balances(Guid? buildingId) => db.Database.SqlQuery<BalanceRow>($"""
        SELECT [StatementId], [BuildingId], [UnitId], [HouseholdId], [Total], [Paid], [Balance]
        FROM dbo.StatementBalancesForBuilding({buildingId})
        """);

    private IQueryable<OutstandingRow> Outstanding(Guid? buildingId, DateOnly? asOf) => db.Database.SqlQuery<OutstandingRow>($"""
        SELECT [StatementId], [Balance], [DaysPastDue]
        FROM dbo.OutstandingStatementsForBuilding({buildingId}, {asOf})
        """);

    private Task<int> ObjectCountAsync() => db.Database.SqlQueryRaw<int>("""
        SELECT COUNT(*) AS [Value] FROM sys.objects
        WHERE schema_id = SCHEMA_ID(N'dbo') AND
            ((name = N'StatementBalances' AND type = 'V') OR
             (name IN (N'StatementBalancesForBuilding', N'OutstandingStatementsForBuilding') AND type = 'IF'))
        """).SingleAsync();

    private async Task<string[]> RetainedAsync()
    {
        var result = new List<string>();
        foreach (var query in new[]
        {
            "SELECT (SELECT Id, BuildingId, [From], [Until], SharedCost, Allocation, IssuedAt, DueDate, Version FROM dbo.BillingRuns ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]",
            "SELECT (SELECT * FROM dbo.Statements ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]",
            "SELECT (SELECT * FROM dbo.StatementLines ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]",
            "SELECT (SELECT Id, StatementId, ActorId, IdempotencyKey, Amount, At, Version FROM dbo.Payments ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]",
            "SELECT (SELECT * FROM dbo.Audit ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]",
            "SELECT (SELECT * FROM dbo.Units ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]"
        })
            result.Add(await db.Database.SqlQueryRaw<string>(query).SingleAsync());
        return result.ToArray();
    }

    private async Task<Fixture> SeedAsync()
    {
        // Use the baseline columns so this fixture also verifies upgrades from the old schema.
        var buildings = new[] { Guid.NewGuid(), Guid.NewGuid() };
        foreach (var building in buildings)
        {
            var floor = Guid.NewGuid();
            var unit = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Buildings (Id, Name, Address, Contact, Status)
                    VALUES ({building}, N'Synthetic building', N'Example', N'Example office', N'Active');
                INSERT INTO Floors (Id, BuildingId, Number, Name) VALUES ({floor}, {building}, 1, N'First');
                INSERT INTO Units (Id, BuildingId, FloorId, Number, Area, X, Y, Width, Height, IsCommonSpace)
                    VALUES ({unit}, {building}, {floor}, N'101', 70, 0, 0, 90, 80, 0);
                """);
        }
        var person = new Person { DisplayName = "Synthetic resident", Email = "resident@example.invalid", Phone = "+12025550100" };
        db.People.Add(person);
        var actor = new UserAccount { ObjectId = Guid.NewGuid(), PersonId = person.Id };
        db.Accounts.Add(actor);
        var household = new Household { Name = "Synthetic household" };
        db.Households.Add(household);
        var period = new DateOnly(2020, 1, 1);
        async Task<Statement> AddStatement(Guid building, decimal total, bool overdue = false)
        {
            var run = new BillingRun
            {
                BuildingId = building,
                From = period,
                Until = period.AddMonths(1),
                DueDate = Due,
                IssuedAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)
            };
            period = period.AddMonths(1);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO BillingRuns (Id, BuildingId, [From], [Until], SharedCost, Allocation, IssuedAt, DueDate)
                    VALUES ({run.Id}, {run.BuildingId}, {run.From}, {run.Until}, {run.SharedCost},
                        {(int)run.Allocation}, {run.IssuedAt}, {run.DueDate})
                """);
            var statement = new Statement
            {
                BillingRunId = run.Id,
                UnitId = await db.Units.Where(u => u.BuildingId == building).Select(u => u.Id).FirstAsync(),
                HouseholdId = household.Id,
                Total = total,
                Overdue = overdue
            };
            db.Statements.Add(statement);
            db.StatementLines.AddRange(
                new StatementLine { StatementId = statement.Id, Amount = total, Description = "Synthetic charge" },
                new StatementLine { StatementId = statement.Id, Amount = 0, Description = "Synthetic zero line" });
            return statement;
        }
        var partial = await AddStatement(buildings[0], 100.0001m);
        var paid = await AddStatement(buildings[0], 50m, overdue: true);
        var zero = await AddStatement(buildings[0], 0m);
        var other = await AddStatement(buildings[1], 77m);
        await db.SaveChangesAsync();
        foreach (var payment in new[] { Payment(partial.Id, actor.Id, 10m), Payment(partial.Id, actor.Id, 20m),
            Payment(paid.Id, actor.Id, 50m) })
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Payments (Id, StatementId, ActorId, IdempotencyKey, Amount, At)
                    VALUES ({payment.Id}, {payment.StatementId}, {payment.ActorId}, {payment.IdempotencyKey},
                        {payment.Amount}, {payment.At})
                """);
        return new(buildings[0], buildings[1], actor.Id, partial, paid, zero, other);
    }

    private static SimulatedPayment Payment(Guid statementId, Guid actorId, decimal amount) => new()
    {
        StatementId = statementId,
        ActorId = actorId,
        Amount = amount,
        IdempotencyKey = Guid.NewGuid(),
        At = DateTimeOffset.UtcNow
    };

    private sealed record Fixture(Guid BuildingId, Guid OtherBuildingId, Guid ActorId,
        Statement Partial, Statement Paid, Statement Zero, Statement Other);

    public sealed class BalanceRow
    {
        public Guid StatementId { get; set; }
        public Guid BuildingId { get; set; }
        public Guid UnitId { get; set; }
        public Guid HouseholdId { get; set; }
        public decimal Total { get; set; }
        public decimal Paid { get; set; }
        public decimal Balance { get; set; }
    }

    public sealed class OutstandingRow
    {
        public Guid StatementId { get; set; }
        public decimal Balance { get; set; }
        public int DaysPastDue { get; set; }
    }
}
