using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Billing;

internal static class BillingLocks
{
    internal static Task<int> LockStatementAsync(OperationsDbContext db, Guid id, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Statements] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id}", ct);
}
