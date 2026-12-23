using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class MigrationSeedTests : IAsyncLifetime
{
    private OperationsDbContext db = null!;
    private readonly string password = $"Demo!{Guid.NewGuid():N}";
    private static readonly IHostEnvironment Development = Host.CreateApplicationBuilder(
        new HostApplicationBuilderSettings { EnvironmentName = "Development" }).Environment;

    public Task InitializeAsync()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION")
            ?? throw new InvalidOperationException("TEST_SQL_CONNECTION is required."))
        { InitialCatalog = $"BuildingOpsMigrationTest_{Guid.NewGuid():N}" };
        db = new OperationsDbContext(new DbContextOptionsBuilder<OperationsDbContext>()
            .UseSqlServer(connection.ConnectionString).Options);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (!db.Database.GetDbConnection().Database.StartsWith("BuildingOpsMigrationTest_", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to delete a non-test database.");
        await db.Database.EnsureDeletedAsync();
        await db.DisposeAsync();
    }

    private IConfiguration Config(string date = "2026-12-10", string seed = "42") =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Mode"] = "Local",
            ["Demo:Password"] = password,
            ["Demo:ReferenceDate"] = date,
            ["Demo:RandomSeed"] = seed
        }).Build();

    [Theory]
    [InlineData("below")]
    [InlineData("diverged")]
    [InlineData("check")]
    [InlineData("unreviewed")]
    public async Task HostedGateRejectsUnsafeHistoryWithoutChangingIt(string scenario)
    {
        const string baseline = "20261213200857_BuildingStatusOptions";
        const string unreviewed = "20990101000000_Unreviewed";
        await db.GetService<IMigrator>().MigrateAsync(scenario == "below"
            ? "20261213172625_PropertyInventory" : baseline);
        if (scenario == "diverged")
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('20990101000000_Unreviewed','10.0.12')");
        var before = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        if (scenario == "unreviewed")
        {
            var changed = db.Database.GetMigrations().Append(unreviewed).ToArray();
            var error = Assert.Throws<InvalidOperationException>(() => HostedMigrations.RequiresMigration(changed, before, apply: true));
            Assert.Contains("exceed the authorized batch", error.Message);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => HostedMigrations.VerifyAsync(db, apply: scenario != "check"));
            Assert.Contains(scenario == "check" ? "Pending hosted migrations" : "reviewed baseline", error.Message);
        }
        Assert.Equal(before, await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.People') AND name = N'Email'").SingleAsync());
    }

    [Theory]
    [InlineData("20261213200857_BuildingStatusOptions")]
    [InlineData("20261215191500_UnitAvailability")]
    public async Task HostedGateRequiresReviewOfLayoutMigrationBeforeExpandingHostedBatch(string startingMigration)
    {
        await db.GetService<IMigrator>().MigrateAsync(startingMigration);
        var before = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => HostedMigrations.VerifyAsync(db, apply: true));
        Assert.Contains("exceed the authorized batch", error.Message);
        Assert.Equal(before, await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task DoorRemovalDeletesOnlyDoorsPreservesOtherDataAndPreventsRecreation()
    {
        await db.Database.MigrateAsync();
        await DemoSeedData.SeedAsync(db, Config(), Development, TimeProvider.System);
        await RestoreLegacyMeterFixtureAsync();
        await db.GetService<IMigrator>().MigrateAsync("20261220160755_FloorLayoutFeatures");
        var floor = await db.Floors.FirstAsync();
        var retained = new LayoutFeature
        {
            BuildingId = floor.BuildingId,
            FloorId = floor.Id,
            Kind = LayoutFeatureKind.Corridor,
            Label = "Retained corridor",
            X = 35.125m,
            Y = 40,
            Width = 100,
            Height = 20
        };
        db.LayoutFeatures.Add(retained);
        await db.SaveChangesAsync();
        var doorId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [LayoutFeatures] ([Id], [BuildingId], [FloorId], [Kind], [Label], [X], [Y], [Width], [Height], [QuarterTurns])
            VALUES ({doorId}, {floor.BuildingId}, {floor.Id}, 2, N'Legacy door', 10, 20, 24, 16, 0)
            """);
        var retainedBefore = JsonSerializer.Serialize(
            await db.LayoutFeatures.AsNoTracking().SingleAsync(f => f.Id == retained.Id));
        var unitsBefore = await db.Database.SqlQueryRaw<string>(
            "SELECT (SELECT * FROM [Units] ORDER BY [Id] FOR JSON PATH) AS [Value]").SingleAsync();
        var leasesBefore = JsonSerializer.Serialize(await db.Leases.AsNoTracking().OrderBy(l => l.Id).ToListAsync());
        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(retainedBefore, JsonSerializer.Serialize(Assert.Single(await db.LayoutFeatures.ToListAsync())));
        Assert.Equal(unitsBefore, await db.Database.SqlQueryRaw<string>(
            "SELECT (SELECT * FROM [Units] ORDER BY [Id] FOR JSON PATH) AS [Value]").SingleAsync());
        Assert.Equal(leasesBefore, JsonSerializer.Serialize(await db.Leases.AsNoTracking().OrderBy(l => l.Id).ToListAsync()));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [LayoutFeatures] ([Id], [BuildingId], [FloorId], [Kind], [Label], [X], [Y], [Width], [Height], [QuarterTurns])
            VALUES ({doorId}, {floor.BuildingId}, {floor.Id}, 2, N'Disallowed door', 10, 20, 24, 16, 0)
            """));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixedLayoutSizeUpgradePreservesIdentityAndFailsAtomicallyIfExpansionWouldOverlap(bool overlap)
    {
        await db.Database.MigrateAsync();
        await DemoSeedData.SeedAsync(db, Config(), Development, TimeProvider.System);
        await RestoreLegacyMeterFixtureAsync();
        var unit = await db.Units.AsNoTracking().Where(u => !u.IsCommonSpace).FirstAsync();
        await db.GetService<IMigrator>().MigrateAsync("20261220171111_RemoveDoorLayoutFeatures");
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [LayoutFeatures] ([Id], [BuildingId], [FloorId], [Kind], [Label], [X], [Y], [Width], [Height], [QuarterTurns])
            VALUES ({id}, {unit.BuildingId}, {unit.FloorId}, 0, N'Stairwell', 600, 0, 52, 80, 0)
            """);
        if (overlap)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [Units] SET [X] = 665, [Y] = 0, [Width] = 20, [Height] = 20 WHERE [Id] = {unit.Id}");
            var failure = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
            Assert.Equal(51000, failure.Number);
            Assert.Equal(52m, await db.Database.SqlQuery<decimal>(
                $"SELECT [Width] AS [Value] FROM [LayoutFeatures] WHERE [Id] = {id}").SingleAsync());
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Units') AND name = N'DeletedAt'").SingleAsync());
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [Units] SET [X] = {unit.X}, [Y] = {unit.Y}, [Width] = {unit.Width}, [Height] = {unit.Height} WHERE [Id] = {unit.Id}");
        }
        await db.Database.MigrateAsync();
        var feature = await db.LayoutFeatures.AsNoTracking().SingleAsync(f => f.Id == id);
        Assert.Equal((90m, 80m, 600m, 0m, "Stairs"), (feature.Width, feature.Height, feature.X, feature.Y, feature.Label));
        Assert.Equal(68, await db.Units.CountAsync());
        Assert.Equal(60, await db.Leases.CountAsync());
        Assert.Null((await db.Units.AsNoTracking().SingleAsync(u => u.Id == unit.Id)).DeletedAt);
    }

    [Fact]
    public async Task ReadingPhotoUpgradePreservesHistoryEnforcesSqlBoundsAndBlocksDataLosingDowngrade()
    {
        await db.Database.MigrateAsync();
        await DemoSeedData.SeedAsync(db, Config(), Development, TimeProvider.System);
        const string baseline = "20261222233608_SimulatedPaymentDetails";
        await db.GetService<IMigrator>().MigrateAsync(baseline);
        var before = await db.Database.SqlQueryRaw<string>(
            "SELECT (SELECT * FROM Readings ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]").SingleAsync();
        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.All(await db.Readings.AsNoTracking().ToListAsync(), r =>
        {
            Assert.Null(r.Photo);
            Assert.Null(r.PhotoContentType);
        });
        await db.GetService<IMigrator>().MigrateAsync(baseline);
        Assert.Equal(before, await db.Database.SqlQueryRaw<string>(
            "SELECT (SELECT * FROM Readings ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]").SingleAsync());
        await db.Database.MigrateAsync();
        var meter = await db.Meters.Select(m => m.Id).FirstAsync();
        var id = Guid.NewGuid();
        var date = new DateOnly(2090, 1, 1);
        foreach (var bytes in new[] { Array.Empty<byte>(), new byte[2_097_153] })
        {
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT Readings (Id, MeterId, Date, Value, Photo, PhotoContentType)
                VALUES ({id}, {meter}, {date}, 10, {bytes}, 'image/png')
                """))).Number);
        }
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT Readings (Id, MeterId, Date, Value, PhotoContentType)
            VALUES ({id}, {meter}, {date}, 10, 'image/png')
            """))).Number);
        var reading = new MeterReading { MeterId = meter, Date = date, Value = 10, Photo = new byte[] { 1 }, PhotoContentType = "image/png" };
        db.Readings.Add(reading);
        await db.SaveChangesAsync();
        Assert.Equal(51000, (await Assert.ThrowsAsync<SqlException>(
            () => db.GetService<IMigrator>().MigrateAsync(baseline))).Number);
        Assert.Equal(new byte[] { 1 }, (await db.Readings.AsNoTracking().SingleAsync(r => r.Id == reading.Id)).Photo);
    }

    private async Task RestoreLegacyMeterFixtureAsync()
    {
        // These isolated pre-M5 upgrade fixtures must represent the original unknown metadata.
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            DISABLE TRIGGER [TR_Readings_Immutable] ON [Readings];
            UPDATE [Readings] SET [PeriodFrom] = NULL, [PeriodUntil] = NULL;
            ENABLE TRIGGER [TR_Readings_Immutable] ON [Readings];
            UPDATE [Meters] SET [InstalledOn] = NULL, [UnitOfMeasure] = NULL;
            """);
        await tx.CommitAsync();
        db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task EmptyDatabaseMigratesAndSeedMeetsPx08WithoutResettingDemoProgress()
    {
        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Empty(await db.Buildings.ToListAsync());
        Assert.True(await DemoSeedData.SeedAsync(db, Config(), Development, TimeProvider.System));
        Assert.Equal(2, await db.Buildings.CountAsync());
        Assert.Equal(60, await db.Units.CountAsync(u => !u.IsCommonSpace));
        Assert.Equal(8, await db.Units.CountAsync(u => u.IsCommonSpace));
        var initialUnits = await db.Units.AsNoTracking().OrderBy(u => u.Id).ToListAsync();
        Assert.True(await DemoLayoutFeatures.SeedAsync(db, Config(), Development, TimeProvider.System));
        Assert.All(Enum.GetValues<LayoutFeatureKind>().Where(k => k != LayoutFeatureKind.Wall),
            kind => Assert.True(db.LayoutFeatures.Any(f => f.Kind == kind)));
        var placed = await db.LayoutFeatures.FirstAsync();
        placed.X = 41.125m;
        await db.SaveChangesAsync();
        var featureCount = await db.LayoutFeatures.CountAsync();
        Assert.False(await DemoLayoutFeatures.SeedAsync(db, Config(), Development, TimeProvider.System));
        Assert.Equal(featureCount, await db.LayoutFeatures.CountAsync());
        Assert.Equal(41.125m, await db.LayoutFeatures.Where(f => f.Id == placed.Id).Select(f => f.X).SingleAsync());
        Assert.Equal(JsonSerializer.Serialize(initialUnits),
            JsonSerializer.Serialize(await db.Units.AsNoTracking().OrderBy(u => u.Id).ToListAsync()));
        Assert.All(await db.Buildings.ToListAsync(), b =>
        {
            Assert.EndsWith("@example.invalid", b.Contact);
            Assert.True(Enum.IsDefined(b.Status));
        });
        Assert.Equal(BuildingStatus.Active, (await db.Buildings.SingleAsync(b => b.Id == DemoSeedData.AuroraId)).Status);
        Assert.Equal(BuildingStatus.Inactive, (await db.Buildings.SingleAsync(b => b.Id == DemoSeedData.Id(2))).Status);
        Assert.Equal(Enum.GetValues<UnitType>().Order(),
            (await db.Units.Where(u => !u.IsCommonSpace).Select(u => u.Type!.Value).Distinct().ToListAsync()).Order());
        Assert.All(await db.Units.Where(u => !u.IsCommonSpace).ToListAsync(), u =>
        {
            Assert.NotNull(u.Type);
            Assert.NotNull(u.Rooms);
            Assert.InRange(u.Rooms.Value, 0, 1000);
        });
        foreach (var building in await db.Buildings.Select(b => b.Id).ToListAsync())
            Assert.Equal(new[] { "Basement", "Elevator", "Roof", "Stairs" },
                await db.Units.Where(u => u.BuildingId == building && u.IsCommonSpace).OrderBy(u => u.Number).Select(u => u.Number).ToArrayAsync());
        Assert.All(await db.Units.Where(u => u.IsCommonSpace).ToListAsync(), u =>
        {
            Assert.Null(u.Type);
            Assert.Null(u.Rooms);
        });
        Assert.True(await db.People.CountAsync() >= 100);
        Assert.All(await db.People.ToListAsync(), p =>
        {
            Assert.Equal(SyntheticContacts.Email(p.Id), p.Email);
            Assert.Equal(SyntheticContacts.Phone, p.Phone);
        });
        Assert.Equal(300, await db.WorkOrders.CountAsync());
        Assert.Equal(Enum.GetValues<WorkStatus>().Order(), (await db.WorkOrders.Select(w => w.Status).Distinct().ToListAsync()).Order());
        Assert.Equal(720, await db.Statements.CountAsync());
        Assert.Equal(24, await db.BillingRuns.CountAsync());
        Assert.Equal(840, await db.Readings.CountAsync());
        Assert.All(await db.Meters.ToListAsync(), meter =>
        {
            Assert.Equal("m3", meter.UnitOfMeasure);
            Assert.Equal(new DateOnly(2025, 10, 1), meter.InstalledOn);
        });
        Assert.All(await db.Buildings.ToListAsync(), building => Assert.Equal(30, building.PaymentDueDays));
        Assert.All(await db.BillingRuns.ToListAsync(), run =>
            Assert.Equal(DateOnly.FromDateTime(run.IssuedAt.UtcDateTime).AddDays(30), run.DueDate));
        var readings = await db.Readings.OrderBy(r => r.Date).ToListAsync();
        Assert.All(readings, reading =>
        {
            Assert.Equal(reading.Date.AddMonths(-1), reading.PeriodFrom);
            Assert.Equal(reading.Date, reading.PeriodUntil);
        });
        foreach (var meter in readings.GroupBy(r => r.MeterId))
        {
            Assert.Equal(Enumerable.Range(0, 14).Select(i => new DateOnly(2025, 11, 1).AddMonths(i)),
                meter.Select(r => r.Date));
            Assert.All(meter.Zip(meter.Skip(1)), pair => Assert.True(pair.Second.Value > pair.First.Value));
        }
        Assert.All(await db.Statements.GroupBy(s => s.UnitId).Select(g => g.Count()).ToListAsync(), n => Assert.Equal(12, n));
        var unit = await db.Units.SingleAsync(u => u.Id == DemoSeedData.ApartmentId);
        Assert.Equal("4B", unit.Number);
        Assert.Equal(UnitType.Apartment, unit.Type);
        Assert.Equal(4, (await db.Floors.SingleAsync(f => f.Id == unit.FloorId)).Number);
        Assert.Equal("Aurora Residence", (await db.Buildings.SingleAsync(b => b.Id == unit.BuildingId)).Name);
        var owners = await db.Ownerships.Where(o => o.UnitId == unit.Id).ToListAsync();
        Assert.Equal(3, owners.Count);
        Assert.Equal(2, owners.Count(o => o.From <= new DateOnly(2026, 12, 10) && o.Until == null));
        Assert.Contains(owners, o => o.Until == new DateOnly(2024, 12, 1));
        Assert.True(await db.Ownerships.AnyAsync(o => o.From == new DateOnly(2027, 1, 1) &&
            o.Until == new DateOnly(2027, 12, 1)));
        var runDates = await db.BillingRuns.Where(r => r.BuildingId == unit.BuildingId).OrderBy(r => r.From)
            .Select(r => r.From).ToListAsync();
        Assert.Equal(Enumerable.Range(0, 12).Select(i => new DateOnly(2025, 11, 1).AddMonths(i)), runDates);
        Assert.False(await db.BillingRuns.AnyAsync(r => r.From == new DateOnly(2026, 11, 1)));
        var mismatched = await (from s in db.Statements
                                where s.Total != db.StatementLines.Where(l => l.StatementId == s.Id).Sum(l => l.Amount)
                                select s.Id).CountAsync();
        Assert.Equal(0, mismatched);
        foreach (var role in Enum.GetValues<Role>())
        {
            var accountId = DemoSeedData.AccountId(role);
            var credential = await db.LocalCredentials.SingleAsync(c => c.UserAccountId == accountId);
            Assert.Equal(DemoSeedData.UserName(role), credential.UserName);
            Assert.NotEqual(PasswordVerificationResult.Failed,
                new PasswordHasher<LocalCredential>().VerifyHashedPassword(credential, credential.PasswordHash, password));
            Assert.True(await db.Roles.AnyAsync(r => r.UserAccountId == accountId && r.Role == role));
        }
        var leak = await db.WorkOrders.SingleAsync(w => w.Id == DemoSeedData.Id(5000));
        leak.Status = WorkStatus.Triaged;
        unit.X = 25.125m;
        unit.Y = 40.0625m;
        unit.Width = 75.5m;
        unit.Height = 70.25m;
        var editedGeometry = (unit.X, unit.Y, unit.Width, unit.Height);
        var editedPerson = await db.People.SingleAsync(p => p.Id == DemoSeedData.Id(2032));
        editedPerson.Email = "edited-demo@example.invalid";
        editedPerson.Phone = "+1 202-555-0199";
        var deletedAt = DateTimeOffset.UtcNow;
        editedPerson.DeletedAt = deletedAt;
        var deletedAccount = await db.Accounts.SingleAsync(a => a.PersonId == editedPerson.Id);
        deletedAccount.Enabled = false;
        await db.SaveChangesAsync();
        var hash = (await db.LocalCredentials.FirstAsync()).PasswordHash;
        Assert.False(await DemoSeedData.SeedAsync(db, Config(), Development, TimeProvider.System));
        Assert.Equal(WorkStatus.Triaged, (await db.WorkOrders.SingleAsync(w => w.Id == leak.Id)).Status);
        Assert.Equal(hash, (await db.LocalCredentials.FirstAsync()).PasswordHash);
        var retainedUnit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == unit.Id);
        Assert.Equal(editedGeometry, (retainedUnit.X, retainedUnit.Y, retainedUnit.Width, retainedUnit.Height));
        await db.Entry(editedPerson).ReloadAsync();
        Assert.Equal("edited-demo@example.invalid", editedPerson.Email);
        Assert.Equal("+1 202-555-0199", editedPerson.Phone);
        Assert.Equal(deletedAt, editedPerson.DeletedAt);
        await db.Entry(deletedAccount).ReloadAsync();
        Assert.False(deletedAccount.Enabled);
        Assert.Equal(300, await db.WorkOrders.CountAsync());
        Assert.Equal(63, await db.Ownerships.CountAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => DemoSeedData.SeedAsync(db, Config(seed: "43"), Development, TimeProvider.System));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DemoSeedData.SeedAsync(db, Config("2027-01-01"), Development, TimeProvider.System));
    }

    [Fact]
    public async Task MeterDetailsUpgradePreservesUnknownHistoryAndExistingCatalogAndRejectsDataLosingDowngrade()
    {
        var migrations = db.Database.GetMigrations().ToArray();
        var index = Array.FindIndex(migrations, m => m.EndsWith("_MeterDetails", StringComparison.Ordinal));
        Assert.True(index > 0);
        var previous = migrations[index - 1];
        await db.GetService<IMigrator>().MigrateAsync(previous);
        var building = Guid.NewGuid();
        var meter = Guid.NewGuid();
        var reading = Guid.NewGuid();
        var catalog = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT Buildings (Id, Name, Address, Contact, Status)
                VALUES ({building}, N'Synthetic meter upgrade', N'Synthetic', N'Office', N'Active');
            INSERT Meters (Id, BuildingId, SerialNumber, Utility)
                VALUES ({meter}, {building}, N'Retained meter', N'water');
            INSERT Readings (Id, MeterId, Date, Value)
                VALUES ({reading}, {meter}, '2026-01-02', 12.5);
            INSERT ConfigurationEntries (Id, Enabled, Kind, Name)
                VALUES ({catalog}, 0, 1, N'hot-water');
            """);
        var version = await db.Meters.Where(m => m.Id == meter).Select(m => m.Version).SingleAsync();
        await db.Database.MigrateAsync();
        var saved = await db.Meters.AsNoTracking().SingleAsync();
        Assert.Equal(meter, saved.Id);
        Assert.Equal(version, saved.Version);
        Assert.Null(saved.InstalledOn);
        Assert.Null(saved.UnitOfMeasure);
        Assert.Equal(12.5m, (await db.Readings.AsNoTracking().SingleAsync()).Value);
        var existingCatalog = await db.ConfigurationEntries.AsNoTracking().SingleAsync(c => c.Name == "hot-water");
        Assert.Equal(catalog, existingCatalog.Id);
        Assert.False(existingCatalog.Enabled);
        Assert.False(db.Database.HasPendingModelChanges());
        await db.GetService<IMigrator>().MigrateAsync(previous);
        await db.Database.MigrateAsync();
        Assert.Equal(version, (await db.Meters.AsNoTracking().SingleAsync()).Version);
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Meters SET UnitOfMeasure = N'm3' WHERE Id = {meter}"));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Meters SET UnitOfMeasure = N'm3', InstalledOn = '2026-01-02', RetiredOn = '2026-01-01' WHERE Id = {meter}"));
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Meters SET UnitOfMeasure = N'm3', InstalledOn = '2026-01-01' WHERE Id = {meter}");
        var failure = await Assert.ThrowsAsync<SqlException>(() => db.GetService<IMigrator>().MigrateAsync(previous));
        Assert.Contains("would be lost", failure.Message);
        var retained = await db.Meters.AsNoTracking().SingleAsync();
        Assert.Equal("m3", retained.UnitOfMeasure);
        Assert.Equal(new DateOnly(2026, 1, 1), retained.InstalledOn);
    }

    [Fact]
    public async Task ReadingPeriodsUpgradePreservesLegacyRowsAndEnforcesSqlBoundsAndUniquePeriods()
    {
        var migrations = db.Database.GetMigrations().ToArray();
        var index = Array.FindIndex(migrations, m => m.EndsWith("_ReadingPeriods", StringComparison.Ordinal));
        Assert.True(index > 0);
        var previous = migrations[index - 1];
        await db.GetService<IMigrator>().MigrateAsync(previous);
        var building = Guid.NewGuid();
        var meter = Guid.NewGuid();
        var legacy = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT Buildings (Id, Name, Address, Contact, Status)
                VALUES ({building}, N'Synthetic reading upgrade', N'Synthetic', N'Office', N'Active');
            INSERT Meters (Id, BuildingId, SerialNumber, Utility)
                VALUES ({meter}, {building}, N'Period upgrade', N'water');
            INSERT Readings (Id, MeterId, Date, Value)
                VALUES ({legacy}, {meter}, '2025-12-01', 10);
            """);
        var version = await db.Readings.Where(r => r.Id == legacy).Select(r => r.Version).SingleAsync();
        await db.Database.MigrateAsync();
        var saved = await db.Readings.AsNoTracking().SingleAsync();
        Assert.Equal(version, saved.Version);
        Assert.Null(saved.PeriodFrom);
        Assert.Null(saved.PeriodUntil);
        var next = Guid.NewGuid();
        var duplicate = Guid.NewGuid();
        var invalid = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT Readings (Id, MeterId, Date, Value, PeriodFrom)
                VALUES ({next}, {meter}, '2026-01-31', 20, '2026-01-01');
            """));
        Assert.Equal(547, invalid.Number);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT Readings (Id, MeterId, Date, Value, PeriodFrom, PeriodUntil)
                VALUES ({next}, {meter}, '2026-01-31', 20, '2026-01-01', '2026-02-01');
            """);
        var unique = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT Readings (Id, MeterId, Date, Value, PeriodFrom, PeriodUntil)
                VALUES ({duplicate}, {meter}, '2026-02-01', 20, '2026-01-01', '2026-02-01');
            """));
        Assert.Contains(unique.Number, new[] { 2601, 2627 });
        var downgrade = await Assert.ThrowsAsync<SqlException>(() => db.GetService<IMigrator>().MigrateAsync(previous));
        Assert.Contains("would be lost", downgrade.Message);
        Assert.Equal(2, await db.Readings.CountAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task UnitAvailabilityUpgradePreservesInventoryAndRequiresNonblankBoundedReasons()
    {
        var migrations = db.Database.GetMigrations().ToArray();
        var index = Array.FindIndex(migrations, m => m.EndsWith("_UnitAvailability", StringComparison.Ordinal));
        Assert.True(index > 0);
        await db.GetService<IMigrator>().MigrateAsync(migrations[index - 1]);
        var building = Guid.NewGuid();
        var floor = Guid.NewGuid();
        var unit = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT Buildings (Id, Name, Address, Contact, Status) VALUES ({building}, N'Upgrade fixture', N'Synthetic', N'Office', N'Active')");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT Floors (Id, BuildingId, Number, Name) VALUES ({floor}, {building}, 1, N'First floor')");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT Units (Id, BuildingId, FloorId, Number, Area, X, Y, Width, Height, IsCommonSpace) VALUES ({unit}, {building}, {floor}, N'U1', 70, 0, 0, 90, 80, 0)");
        var version = await db.Units.Where(u => u.Id == unit).Select(u => u.Version).SingleAsync();
        await db.Database.MigrateAsync();
        var saved = await db.Units.AsNoTracking().SingleAsync();
        Assert.Equal(unit, saved.Id);
        Assert.Equal(version, saved.Version);
        Assert.Equal("U1", saved.Number);
        Assert.Equal(70, saved.Area);
        Assert.Null(saved.UnavailableReason);
        foreach (var reason in new[] { "", "   ", new string('x', 501) })
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE Units SET UnavailableReason = {reason} WHERE Id = {unit}"));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task RequiredContactsUpgradePreservesExistingPeopleAccountsAndRoles()
    {
        var migrations = db.Database.GetMigrations().ToArray();
        var contactsIndex = Array.FindIndex(migrations, m => m.EndsWith("_PersonContacts", StringComparison.Ordinal));
        Assert.True(contactsIndex > 0);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(migrations[contactsIndex - 1]);
        var personId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var objectId = Guid.NewGuid();
        var roleId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT People (Id, DisplayName) VALUES ({personId}, N'Synthetic upgrade person')");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT Accounts (Id, PersonId, ObjectId, Enabled) VALUES ({accountId}, {personId}, {objectId}, 1)");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT Roles (Id, UserAccountId, Role, BuildingId) VALUES ({roleId}, {accountId}, 0, NULL)");
        await db.Database.MigrateAsync();
        var person = await db.People.SingleAsync();
        Assert.Equal(personId, person.Id);
        Assert.Equal("Synthetic upgrade person", person.DisplayName);
        Assert.Equal(SyntheticContacts.Email(personId), person.Email);
        Assert.Equal(SyntheticContacts.Phone, person.Phone);
        Assert.Null(person.DeletedAt);
        var account = await db.Accounts.SingleAsync();
        Assert.Equal(accountId, account.Id);
        Assert.Equal(personId, account.PersonId);
        Assert.Equal(objectId, account.ObjectId);
        Assert.Equal(roleId, (await db.Roles.SingleAsync()).Id);
        person.Email = "preserved@example.invalid";
        person.Phone = "+1 202-555-0199";
        await db.SaveChangesAsync();
        await db.Database.MigrateAsync();
        await db.Entry(person).ReloadAsync();
        Assert.Equal("preserved@example.invalid", person.Email);
        Assert.Equal("+1 202-555-0199", person.Phone);
        foreach (var (email, phone) in new[] { ("", SyntheticContacts.Phone), ("valid@example.invalid", " ") })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT People (Id, DisplayName, Email, Phone) VALUES ({Guid.NewGuid()}, N'Invalid', {email}, {phone})"));
            Assert.Equal(547, error.Number);
            Assert.Contains("CK_Person_Contact", error.Message);
        }
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EarlierDemoFixtureIsRejectedWithoutReplacingExistingInventory(int version)
    {
        await db.Database.MigrateAsync();
        db.Buildings.Add(new Building
        {
            Id = DemoSeedData.AuroraId,
            Name = "Retained demo progress",
            Address = "Synthetic",
            Contact = "Retained office",
            Status = BuildingStatus.Active
        });
        var floor = new Floor { BuildingId = DemoSeedData.AuroraId, Number = 1, Name = "Retained floor" };
        var unit = new Unit
        {
            BuildingId = DemoSeedData.AuroraId,
            FloorId = floor.Id,
            Number = "Retained stairwell",
            Area = 12.5m,
            IsCommonSpace = true,
            X = 17.125m,
            Y = 11.0625m,
            Width = 90,
            Height = 80
        };
        db.Floors.Add(floor);
        db.Units.Add(unit);
        db.Audit.Add(new AuditEntry
        {
            Action = "demo.seeded",
            ResourceId = DemoSeedData.AuroraId,
            At = DateTimeOffset.UtcNow,
            CorrelationId = $"demo-seed-v{version}",
            ChangesJson = $$"""{"version":{{version}},"seed":42,"referenceDate":"2026-12-10"}"""
        });
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DemoSeedData.SeedAsync(db, Config(), Development, TimeProvider.System));
        Assert.Contains("new disposable database", error.Message);
        Assert.Equal("Retained demo progress", (await db.Buildings.SingleAsync()).Name);
        var retained = await db.Units.AsNoTracking().SingleAsync();
        Assert.Equal(unit.Id, retained.Id);
        Assert.Equal(unit.Version, retained.Version);
        Assert.Equal(floor.Id, retained.FloorId);
        Assert.Equal((17.125m, 11.0625m, 90m, 80m),
            (retained.X, retained.Y, retained.Width, retained.Height));
        Assert.Empty(await db.LocalCredentials.ToListAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildingStatusUpgradeUpdatesOnlyTheKnownVersionTwoDemoValue(bool hasMarker)
    {
        await db.GetService<IMigrator>().MigrateAsync("20261213172625_PropertyInventory");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO [Buildings] ([Id], [Name], [Address], [Contact], [Status])
            VALUES ({DemoSeedData.AuroraId}, N'Aurora Residence', N'Synthetic', N'Office', N'Active'),
                ({DemoSeedData.Id(2)}, N'Cedar Residence', N'Synthetic', N'Office', N'Under refurbishment')
            """);
        if (hasMarker)
        {
            db.Audit.Add(new AuditEntry
            {
                Action = "demo.seeded",
                ResourceId = DemoSeedData.AuroraId,
                At = DateTimeOffset.UtcNow,
                CorrelationId = "demo-seed-v2",
                ChangesJson = """{"version":2,"seed":42,"referenceDate":"2026-12-10"}"""
            });
            await db.SaveChangesAsync();
        }
        else
        {
            var failure = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
            Assert.Contains("Classify existing building statuses", failure.Message);
            Assert.Equal("Under refurbishment", await db.Database.SqlQueryRaw<string>(
                "SELECT [Status] AS [Value] FROM [Buildings] WHERE [Name] = N'Cedar Residence'").SingleAsync());
            return;
        }
        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(BuildingStatus.Active, (await db.Buildings.SingleAsync(b => b.Id == DemoSeedData.AuroraId)).Status);
        Assert.Equal(BuildingStatus.Inactive, (await db.Buildings.SingleAsync(b => b.Id == DemoSeedData.Id(2))).Status);
        Assert.Equal(2, await db.Buildings.CountAsync());
        Assert.Equal("demo-seed-v2", (await db.Audit.SingleAsync()).CorrelationId);
        Assert.Empty(await db.LocalCredentials.ToListAsync());
    }

    [Fact]
    public async Task DemoLayoutsPersistDistinctNonoverlappingRectanglesOnEveryFloor()
    {
        await db.Database.MigrateAsync();
        await DemoSeedData.SeedAsync(db, Config(), Development, TimeProvider.System);
        var floors = await db.Floors.AsNoTracking().ToListAsync();
        var units = await db.Units.AsNoTracking().ToListAsync();
        Assert.Equal(16, floors.Count);
        Assert.All(floors, floor =>
        {
            var shapes = units.Where(u => u.FloorId == floor.Id).ToArray();
            Assert.NotEmpty(shapes);
            Assert.All(shapes, shape =>
            {
                Assert.Equal(floor.BuildingId, shape.BuildingId);
                Assert.True(shape.X >= 0 && shape.Y >= 0 && shape.Width > 0 && shape.Height > 0);
            });
            for (var i = 0; i < shapes.Length; i++)
                for (var j = i + 1; j < shapes.Length; j++)
                {
                    var a = shapes[i];
                    var b = shapes[j];
                    Assert.True(a.X + a.Width <= b.X || b.X + b.Width <= a.X ||
                        a.Y + a.Height <= b.Y || b.Y + b.Height <= a.Y,
                        $"Overlapping seeded shapes {a.Number} and {b.Number} on {floor.Name}.");
                }
            var counterpart = floors.Single(f => f.BuildingId != floor.BuildingId && f.Number == floor.Number);
            var otherShapes = units.Where(u => u.FloorId == counterpart.Id).OrderBy(u => u.Number)
                .Select(u => (u.X, u.Y, u.Width, u.Height, u.IsCommonSpace));
            Assert.False(shapes.OrderBy(u => u.Number)
                .Select(u => (u.X, u.Y, u.Width, u.Height, u.IsCommonSpace)).SequenceEqual(otherShapes));
        });
    }

    [Fact]
    public async Task SeedIsReproducibleAcrossFreshDatabasesAndRejectsUnsafeModes()
    {
        await db.Database.MigrateAsync();
        var production = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" }).Environment;
        await Assert.ThrowsAsync<InvalidOperationException>(() => DemoSeedData.SeedAsync(db, Config(), production, TimeProvider.System));
        Assert.Empty(await db.Buildings.ToListAsync());
        await DemoSeedData.SeedAsync(db, Config(), Development, TimeProvider.System);
        var fingerprint = await FingerprintAsync(db);
        var connection = new SqlConnectionStringBuilder(db.Database.GetConnectionString()!)
        { InitialCatalog = $"BuildingOpsMigrationTest_{Guid.NewGuid():N}" };
        await using var other = new OperationsDbContext(new DbContextOptionsBuilder<OperationsDbContext>()
            .UseSqlServer(connection.ConnectionString).Options);
        try
        {
            await other.Database.MigrateAsync();
            await DemoSeedData.SeedAsync(other, Config(), Development, TimeProvider.System);
            Assert.Equal(fingerprint, await FingerprintAsync(other));
        }
        finally { await other.Database.EnsureDeletedAsync(); }
    }

    private static async Task<string> FingerprintAsync(OperationsDbContext context)
    {
        var data = new
        {
            Buildings = await context.Buildings.OrderBy(b => b.Id).Select(b => new { b.Id, b.Contact, b.Status }).ToListAsync(),
            Floors = await context.Floors.OrderBy(f => f.Id).Select(f => new { f.Id, f.Number, f.Name }).ToListAsync(),
            Units = await context.Units.OrderBy(u => u.Id).Select(u => new
            {
                u.Id,
                u.BuildingId,
                u.FloorId,
                u.Area,
                u.Number,
                u.Type,
                u.Rooms,
                u.IsCommonSpace,
                u.X,
                u.Y,
                u.Width,
                u.Height
            }).ToListAsync(),
            People = await context.People.OrderBy(p => p.Id).Select(p => new { p.Id, p.DisplayName }).ToListAsync(),
            Ownerships = await context.Ownerships.OrderBy(o => o.Id)
                .Select(o => new { o.Id, o.UnitId, o.PersonId, o.From, o.Until }).ToListAsync(),
            Readings = await context.Readings.OrderBy(r => r.Id).Select(r => new { r.Id, r.Date, r.Value }).ToListAsync(),
            Statements = await context.Statements.OrderBy(s => s.Id).Select(s => new { s.Id, s.UnitId, s.Total }).ToListAsync(),
            Work = await context.WorkOrders.OrderBy(w => w.Id).Select(w => new { w.Id, w.Status, w.CreatedAt, w.UnitId }).ToListAsync()
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data))));
    }

    [Fact]
    public async Task ProvisionedApplicationCanUseDataButCannotChangeSchemaOrImmutableHistory()
    {
        await db.Database.MigrateAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Operations"] = db.Database.GetConnectionString(),
            ["Database:ApplicationPassword"] = password
        }).Build();
        await DatabaseInitialization.ProvisionApplicationAsync(config);
        await DatabaseInitialization.ProvisionApplicationAsync(config);
        var connection = new SqlConnectionStringBuilder(db.Database.GetConnectionString()!)
        { UserID = "buildingops_app", Password = password };
        await using var application = new OperationsDbContext(new DbContextOptionsBuilder<OperationsDbContext>()
            .UseSqlServer(connection.ConnectionString).Options);
        var building = new Building { Name = "Application permission check", Address = "Synthetic" };
        application.Buildings.Add(building);
        await application.SaveChangesAsync();
        Assert.Equal(building.Id, (await application.Buildings.SingleAsync()).Id);
        Assert.Equal(0, await application.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM dbo.StatementBalances").SingleAsync());
        Assert.Equal(0, await application.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS [Value] FROM dbo.StatementBalancesForBuilding({building.Id})").SingleAsync());
        Assert.Equal(0, await application.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS [Value] FROM dbo.OutstandingStatementsForBuilding({building.Id}, {new DateOnly(2026, 12, 22)})")
            .SingleAsync());
        await Assert.ThrowsAsync<SqlException>(() => application.Database.ExecuteSqlRawAsync(
            "CREATE TABLE [dbo].[UnauthorizedSchemaChange] ([Id] int NOT NULL)"));
        await Assert.ThrowsAsync<SqlException>(() => application.Database.ExecuteSqlRawAsync(
            "ALTER TABLE [dbo].[Buildings] ADD [UnauthorizedColumn] int NULL"));
        await Assert.ThrowsAsync<SqlException>(() => application.Database.ExecuteSqlRawAsync(
            "DELETE FROM [dbo].[__EFMigrationsHistory] WHERE 1 = 0"));
        var audit = new AuditEntry
        {
            Action = "demo.permission_checked",
            ResourceId = building.Id,
            At = DateTimeOffset.UtcNow,
            CorrelationId = "permission-test"
        };
        application.Audit.Add(audit);
        await application.SaveChangesAsync();
        await Assert.ThrowsAsync<SqlException>(() => application.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM [Audit] WHERE [Id] = {audit.Id}"));
    }

    [Fact]
    public async Task LeaseLifecycleUpgradePreservesDraftAndLeaseWithoutInferringNewValues()
    {
        await db.GetService<IMigrator>().MigrateAsync("20261215191500_UnitAvailability");
        var building = Guid.NewGuid();
        var floor = Guid.NewGuid();
        var unit = Guid.NewGuid();
        var household = Guid.NewGuid();
        var lease = Guid.NewGuid();
        var draftId = Guid.NewGuid();
        var from = new DateOnly(2026, 1, 1);
        var until = from.AddYears(1);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [Buildings] ([Id], [Name], [Address])
                VALUES ({building}, N'Upgrade sentinel', N'Synthetic address');
            INSERT INTO [Floors] ([Id], [BuildingId], [Number], [Name])
                VALUES ({floor}, {building}, 4, N'Synthetic floor');
            INSERT INTO [Units] ([Id], [BuildingId], [FloorId], [Number], [Area], [X], [Y], [Width], [Height], [IsCommonSpace])
                VALUES ({unit}, {building}, {floor}, N'4B', 60, 0, 0, 5, 10, 0);
            INSERT INTO [Households] ([Id], [Name], [BuildingId])
                VALUES ({household}, N'Synthetic household', {building});
            INSERT INTO [Leases] ([Id], [UnitId], [HouseholdId], [From], [Until], [MonthlyRent], [Cancelled])
                VALUES ({lease}, {unit}, {household}, {from}, {until}, 842.1234, 0);
            INSERT INTO [LeaseDrafts] ([Id], [UnitId], [HouseholdId], [From], [Until], [MonthlyRent])
                VALUES ({draftId}, {unit}, {household}, {until}, {until.AddYears(1)}, 941.4321);
            """);

        await db.Database.MigrateAsync();
        var stored = await db.Leases.AsNoTracking().SingleAsync();
        Assert.Equal((lease, unit, household, from, until, 842.1234m, false),
            (stored.Id, stored.UnitId, stored.HouseholdId, stored.From, stored.Until, stored.MonthlyRent, stored.Cancelled));
        Assert.Null(stored.OriginalUntil);
        Assert.Null(stored.TerminationReason);
        Assert.Null(stored.EndedAt);
        Assert.Null(stored.PreviousLeaseId);
        Assert.Null(stored.Currency);
        Assert.Null(stored.Deposit);
        Assert.Null(stored.Notes);
        var draft = await db.LeaseDrafts.AsNoTracking().SingleAsync();
        Assert.Equal((draftId, unit, household, until, until.AddYears(1), 941.4321m),
            (draft.Id, draft.UnitId, draft.HouseholdId, draft.From, draft.Until, draft.MonthlyRent));
        Assert.Null(draft.CancelledAt);
        Assert.Null(draft.PreviousLeaseId);
        Assert.Null(draft.Currency);
        Assert.Null(draft.Deposit);
        Assert.Null(draft.Notes);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task BillingTermsUpgradeRetainsIssuedHistoryAndGuardsConstraintsAndDataLosingDowngrade()
    {
        await db.Database.MigrateAsync();
        await DemoSeedData.SeedAsync(db, Config(), Development, TimeProvider.System);
        const string baseline = "20261222230509_ReadingPeriods";
        await db.GetService<IMigrator>().MigrateAsync(baseline);
        var retained = await db.Database.SqlQueryRaw<string>(
            "SELECT (SELECT * FROM Statements ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]").SingleAsync();
        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.All(await db.Buildings.AsNoTracking().ToListAsync(), b => Assert.Equal(30, b.PaymentDueDays));
        Assert.All(await db.BillingRuns.AsNoTracking().ToListAsync(), r => Assert.Null(r.InputFingerprint));
        Assert.Equal(retained, await db.Database.SqlQueryRaw<string>(
            "SELECT (SELECT * FROM Statements ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]").SingleAsync());
        var building = await db.Buildings.Select(b => b.Id).FirstAsync();
        var invalid = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Buildings SET PaymentDueDays = -1 WHERE Id = {building}"));
        Assert.Equal(547, invalid.Number);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Buildings SET PaymentDueDays = 7 WHERE Id = {building}");
        Assert.Equal(51000, (await Assert.ThrowsAsync<SqlException>(
            () => db.GetService<IMigrator>().MigrateAsync(baseline))).Number);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Buildings SET PaymentDueDays = 30 WHERE Id = {building}");
        await db.GetService<IMigrator>().MigrateAsync(baseline);
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name = N'StatementAdjustments'").SingleAsync());
        await db.Database.MigrateAsync();
        var statement = await db.Statements.AsNoTracking().FirstAsync();
        var actor = await db.Accounts.Select(a => a.Id).FirstAsync();
        var adjustment = new StatementAdjustment
        {
            StatementId = statement.Id,
            ActorId = actor,
            IdempotencyKey = Guid.NewGuid(),
            Amount = 1,
            Reason = "Synthetic migration adjustment",
            At = DateTimeOffset.UtcNow
        };
        db.StatementAdjustments.Add(adjustment);
        await db.SaveChangesAsync();
        Assert.Equal(51000, (await Assert.ThrowsAsync<SqlException>(
            () => db.GetService<IMigrator>().MigrateAsync(baseline))).Number);
        Assert.Equal(1, await db.StatementAdjustments.CountAsync());
        Assert.Equal(retained, await db.Database.SqlQueryRaw<string>(
            "SELECT (SELECT * FROM Statements ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]").SingleAsync());
    }

    [Fact]
    public async Task SimulatedPaymentDetailsUpgradePreservesUnknownHistoryEnforcesCompleteMetadataAndGuardsDowngrade()
    {
        await db.Database.MigrateAsync();
        await SeedData.SeedAsync(db);
        var lease = await db.Leases.FirstAsync();
        var building = await db.Units.Where(u => u.Id == lease.UnitId).Select(u => u.BuildingId).SingleAsync();
        var run = new BillingRun
        {
            BuildingId = building,
            From = lease.From,
            Until = lease.From.AddDays(1),
            DueDate = lease.From.AddDays(30),
            IssuedAt = DateTimeOffset.UtcNow
        };
        var statement = new Statement { BillingRunId = run.Id, UnitId = lease.UnitId, HouseholdId = lease.HouseholdId, Total = 100 };
        var payment = new SimulatedPayment
        {
            StatementId = statement.Id,
            ActorId = Guid.NewGuid(),
            Amount = 1,
            IdempotencyKey = Guid.NewGuid(),
            At = DateTimeOffset.UtcNow
        };
        db.BillingRuns.Add(run); db.Statements.Add(statement); db.Payments.Add(payment);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        const string baseline = "20261222231917_BillingTermsAndAdjustments";
        await db.GetService<IMigrator>().MigrateAsync(baseline);
        var retained = await db.Database.SqlQueryRaw<string>(
            "SELECT (SELECT Id, StatementId, ActorId, IdempotencyKey, Amount, At, Version FROM Payments ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]").SingleAsync();
        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        var legacy = await db.Payments.AsNoTracking().SingleAsync();
        Assert.Null(legacy.PaymentDate); Assert.Null(legacy.Method); Assert.Null(legacy.Reference);
        Assert.Equal(retained, await db.Database.SqlQueryRaw<string>(
            "SELECT (SELECT Id, StatementId, ActorId, IdempotencyKey, Amount, At, Version FROM Payments ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES) AS [Value]").SingleAsync());
        var invalid = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT Payments (Id, StatementId, ActorId, IdempotencyKey, Amount, At, PaymentDate) VALUES ({Guid.NewGuid()}, {statement.Id}, {payment.ActorId}, {Guid.NewGuid()}, 1, {payment.At}, {DateOnly.FromDateTime(DateTime.UtcNow)})"));
        Assert.Equal(547, invalid.Number);
        await db.GetService<IMigrator>().MigrateAsync(baseline);
        await db.Database.MigrateAsync();
        db.Payments.Add(new SimulatedPayment
        {
            StatementId = statement.Id,
            ActorId = payment.ActorId,
            Amount = 1,
            IdempotencyKey = Guid.NewGuid(),
            At = DateTimeOffset.UtcNow,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Method = "Cash",
            Reference = "Synthetic retained receipt"
        });
        await db.SaveChangesAsync();
        Assert.Equal(51000, (await Assert.ThrowsAsync<SqlException>(
            () => db.GetService<IMigrator>().MigrateAsync(baseline))).Number);
        Assert.Equal(2, await db.Payments.CountAsync());
    }

    [Theory]
    [InlineData("20261202233726_MeterRetirement")]
    [InlineData("20261213200857_BuildingStatusOptions")]
    [InlineData(null)]
    public async Task PreviousReleaseSchemaUpgradesWithoutLosingExistingDataOrInsertingDemoData(string? baseline)
    {
        baseline ??= Environment.GetEnvironmentVariable("MIGRATION_BASELINE") ?? "20261202233726_MeterRetirement";
        Assert.Contains(baseline, db.Database.GetMigrations());
        await db.GetService<IMigrator>().MigrateAsync(baseline);
        var requiresClassification = !(await db.Database.GetAppliedMigrationsAsync())
            .Contains("20261213200857_BuildingStatusOptions");
        var id = Guid.NewGuid();
        var floorId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var householdId = Guid.NewGuid();
        var leaseId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var statementId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [Buildings] ([Id], [Name], [Address])
                VALUES ({id}, N'Upgrade sentinel', N'Synthetic retained address');
            INSERT INTO [Floors] ([Id], [BuildingId], [Number], [Name])
                VALUES ({floorId}, {id}, 4, N'Retained floor');
            INSERT INTO [Units] ([Id], [BuildingId], [FloorId], [Number], [Area], [X], [Y], [Width], [Height], [IsCommonSpace])
                VALUES ({unitId}, {id}, {floorId}, N'4B', 60, 0, 0, 5, 10, 0);
            INSERT INTO [Households] ([Id], [Name]) VALUES ({householdId}, N'Retained household');
            INSERT INTO [Leases] ([Id], [UnitId], [HouseholdId], [From], [Until], [MonthlyRent], [Cancelled])
                VALUES ({leaseId}, {unitId}, {householdId}, '2026-01-01', '2027-01-01', 1234.56, 0);
            INSERT INTO [BillingRuns] ([Id], [BuildingId], [From], [Until], [SharedCost], [Allocation], [IssuedAt], [DueDate])
                VALUES ({runId}, {id}, '2026-01-01', '2026-02-01', 0, 0, '2026-02-01T00:00:00+00:00', '2026-02-15');
            INSERT INTO [Statements] ([Id], [BillingRunId], [UnitId], [HouseholdId], [Total], [Overdue])
                VALUES ({statementId}, {runId}, {unitId}, {householdId}, 1234.56, 0);
            INSERT INTO [StatementLines] ([Id], [StatementId], [Description], [Amount])
                VALUES ({lineId}, {statementId}, N'Retained rent', 1234.56);
            """);
        if (requiresClassification)
        {
            await db.GetService<IMigrator>().MigrateAsync("20261213172625_PropertyInventory");
            var classification = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
            Assert.Contains("Classify existing building statuses", classification.Message);
            Assert.Equal("Not recorded", await db.Database.SqlQueryRaw<string>(
                "SELECT [Status] AS [Value] FROM [Buildings]").SingleAsync());
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Buildings] SET [Status] = N'Inactive' WHERE [Id] = {id}");
        }
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var sentinel = await db.Buildings.SingleAsync();
        Assert.Equal(id, sentinel.Id);
        Assert.Equal("Upgrade sentinel", sentinel.Name);
        Assert.Equal("Synthetic retained address", sentinel.Address);
        Assert.Equal("", sentinel.Contact);
        Assert.Equal(requiresClassification ? BuildingStatus.Inactive : BuildingStatus.Active, sentinel.Status);
        Assert.Null((await db.Units.SingleAsync()).Type);
        Assert.Null((await db.Units.SingleAsync()).Rooms);
        Assert.Equal(floorId, (await db.Units.SingleAsync()).FloorId);
        var lease = await db.Leases.SingleAsync();
        Assert.Equal(leaseId, lease.Id);
        Assert.Equal(unitId, lease.UnitId);
        Assert.Equal(householdId, lease.HouseholdId);
        Assert.Equal(1234.56m, lease.MonthlyRent);
        Assert.Null(lease.Currency);
        Assert.Null(lease.Deposit);
        Assert.Null(lease.Notes);
        var statement = await db.Statements.SingleAsync();
        Assert.Equal(statementId, statement.Id);
        Assert.Equal(runId, statement.BillingRunId);
        Assert.Equal(unitId, statement.UnitId);
        Assert.Equal(householdId, statement.HouseholdId);
        Assert.Equal(1234.56m, statement.Total);
        var line = await db.StatementLines.SingleAsync();
        Assert.Equal(lineId, line.Id);
        Assert.Equal(statementId, line.StatementId);
        Assert.Equal("Retained rent", line.Description);
        Assert.Equal(statement.Total, line.Amount);
        Assert.Single(await db.BillingRuns.ToListAsync());
        Assert.Single(await db.Households.ToListAsync());
        Assert.Empty(await db.LocalCredentials.ToListAsync());
        Assert.False(await db.Buildings.AnyAsync(b => b.Id == DemoSeedData.AuroraId));
    }
}
