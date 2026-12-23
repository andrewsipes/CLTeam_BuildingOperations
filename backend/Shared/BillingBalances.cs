using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

internal static class BillingBalances
{
    public static Task<decimal> AdjustmentsAsync(OperationsDbContext db, Guid statementId, CancellationToken ct) =>
        db.StatementAdjustments.Where(a => a.StatementId == statementId).SumAsync(a => a.Amount, ct);

    public static async Task<decimal> OutstandingAsync(OperationsDbContext db, IQueryable<Statement> statements, CancellationToken ct) =>
        (await statements.SumAsync(s => (decimal?)s.Total, ct) ?? 0m) +
        (await db.StatementAdjustments.Where(a => statements.Any(s => s.Id == a.StatementId))
            .SumAsync(a => (decimal?)a.Amount, ct) ?? 0m) -
        (await db.Payments.Where(p => statements.Any(s => s.Id == p.StatementId))
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m);
}
