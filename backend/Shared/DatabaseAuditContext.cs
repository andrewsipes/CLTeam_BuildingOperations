using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

internal static class DatabaseAuditContext
{
    private const string SetSql = "EXEC sys.sp_set_session_context @key=N'BuildingOperations.AuditContext', @value=@context;";
    private const string ClearSql = "EXEC sys.sp_set_session_context @key=N'BuildingOperations.AuditContext', @value=NULL;";

    private static SqlParameter Parameter(OperationsDbContext db)
    {
        var contexts = db.ChangeTracker.Entries<AuditEntry>()
            .Where(e => e.State == EntityState.Added && e.Entity.Outcome == "Success")
            .Select(e => (e.Entity.ActorId, e.Entity.ActorType, e.Entity.CorrelationId)).Distinct().ToArray();
        var json = contexts.Length == 1 ? JsonSerializer.Serialize(new
        {
            actorId = contexts[0].ActorId,
            actorType = contexts[0].ActorType,
            correlationId = contexts[0].CorrelationId
        }) : null;
        return new SqlParameter("@context", System.Data.SqlDbType.NVarChar, 4000)
        { Value = (object?)json ?? DBNull.Value };
    }

    public static void Set(OperationsDbContext db) => db.Database.ExecuteSqlRaw(SetSql, Parameter(db));
    public static Task SetAsync(OperationsDbContext db, CancellationToken ct)
        => db.Database.ExecuteSqlRawAsync(SetSql, [Parameter(db)], ct);

    public static void Clear(OperationsDbContext db)
    {
        try { db.Database.ExecuteSqlRaw(ClearSql); }
        catch (SqlException)
        {
            if (db.Database.GetDbConnection() is SqlConnection connection) SqlConnection.ClearPool(connection);
            throw;
        }
    }

    public static async Task ClearAsync(OperationsDbContext db)
    {
        try { await db.Database.ExecuteSqlRawAsync(ClearSql, CancellationToken.None); }
        catch (SqlException)
        {
            if (db.Database.GetDbConnection() is SqlConnection connection) SqlConnection.ClearPool(connection);
            throw;
        }
    }
}
