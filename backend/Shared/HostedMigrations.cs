using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

internal static class HostedMigrations
{
    private const string Baseline = "20261213200857_BuildingStatusOptions";
    private static readonly string[] ReviewedBatch =
    [
        "20261214210119_PersonContacts",
        "20261215144844_LeaseDrafts",
        "20261215153716_PersonDeletion",
        "20261215191500_UnitAvailability",
        "20261216145414_LeaseLifecycleTerms",
        "20261216152633_LeaseScheduledEnding",
        "20261216170931_LeaseRenewalMemberships"
    ];

    internal static async Task RunAsync(string[] args)
    {
        if (args.Length != 3 || args[2] is not ("check" or "apply"))
            throw new InvalidOperationException("Usage: --migrate-hosted {preview|release} {check|apply}");

        var (server, database) = args[1] switch
        {
            "preview" => ("cltteam-building-operations-sql-server", "cltteam-building-operations-sql"),
            "release" => ("cltteam-building-operations-sql-prod-server", "cltteam-building-operations-prod"),
            _ => throw new InvalidOperationException("Invalid hosted migration target.")
        };
        var settings = new SqlConnectionStringBuilder
        {
            DataSource = $"tcp:{server}.database.windows.net,1433",
            InitialCatalog = database,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = false,
            ConnectTimeout = 15,
            ConnectRetryCount = 0,
            Pooling = false
        };

        try
        {
            await using var connection = new SqlConnection(settings.ConnectionString)
            {
                AccessToken = (await File.ReadAllTextAsync("/run/sql-token")).Trim()
            };
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await connection.OpenAsync();
                    break;
                }
                catch (SqlException error) when (error.Number == 40615 && attempt < 10)
                {
                    await Task.Delay(TimeSpan.FromSeconds(30));
                }
            }

            var options = new DbContextOptionsBuilder<OperationsDbContext>()
                .UseSqlServer(connection, sql => sql.CommandTimeout(120)).Options;
            await using var db = new OperationsDbContext(options);
            var latest = await VerifyAsync(db, args[2] == "apply");
            Console.WriteLine($"Verified hosted migration history for {args[1]} through {latest}.");
        }
        catch (SqlException error)
        {
            Console.Error.WriteLine($"Hosted migration failed (SQL error {error.Number}). Inspect migration history before retrying.");
            Environment.ExitCode = 1;
        }

    }

    internal static async Task<string> VerifyAsync(OperationsDbContext db, bool apply)
    {
        var known = db.Database.GetMigrations().ToArray();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        if (RequiresMigration(known, applied, apply))
        {
            await db.Database.MigrateAsync();
            if (!(await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(known))
                throw new InvalidOperationException("Hosted migration history did not match the deployed image after migration.");
        }
        return known[^1];
    }

    internal static bool RequiresMigration(string[] known, string[] applied, bool apply)
    {
        var baselineIndex = Array.IndexOf(known, Baseline);
        if (baselineIndex < 0 || applied.Length <= baselineIndex ||
            !applied.SequenceEqual(known.Take(applied.Length)))
            throw new InvalidOperationException("Hosted migration history must match the reviewed baseline and image prefix.");
        if (applied.Length == known.Length) return false;
        if (!apply)
            throw new InvalidOperationException("Pending hosted migrations: approve the target's migration switch before rollout.");
        if (!known.Skip(baselineIndex + 1).SequenceEqual(ReviewedBatch))
            throw new InvalidOperationException("Pending migrations exceed the authorized batch. Review SQL permissions and compatibility.");
        return true;
    }
}
