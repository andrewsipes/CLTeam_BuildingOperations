using BuildingOperations.Modules.Billing.Application;
using BuildingOperations.Modules.Billing.Domain;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BuildingOperations.Modules.Billing.Adapters;

public sealed class SqlPaymentAuthorization(OperationsDbContext db, Access access) : IPaymentAuthorization
{
    public async Task<PaymentScope> RequireAsync(Guid statementId, CancellationToken ct)
    {
        var statement = await (await access.StatementsAsync(ct)).SingleOrDefaultAsync(s => s.Id == statementId, ct)
            ?? throw DomainException.NotFound();
        var buildingId = await db.BillingRuns.Where(r => r.Id == statement.BillingRunId).Select(r => r.BuildingId).SingleAsync(ct);
        var manager = await access.IsManagerAsync(buildingId, ct);
        if (!manager &&
            !await (await access.StatementsAsync(ct, ownOnly: true)).AnyAsync(s => s.Id == statementId, ct))
            throw DomainException.Forbidden();
        var actor = await access.AccountAsync(ct);
        return new(statement.Id, statement.BillingRunId, statement.Total, actor.Id, manager, access.Today);
    }
}

public sealed class SqlPaymentStore(OperationsDbContext db, Changes changes) : IPaymentStore
{
    public async Task<IPaymentTransaction> BeginAsync(PaymentScope scope, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT [Id] FROM [Accounts] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {scope.ActorId}", ct);
            await BillingLocks.LockStatementAsync(db, scope.StatementId, ct);
            return new Transaction(db, changes, transaction, scope);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private sealed class Transaction(OperationsDbContext db, Changes changes,
        IDbContextTransaction transaction, PaymentScope scope) : IPaymentTransaction
    {
        public async Task<PaymentRecord?> FindRetryAsync(Guid key, CancellationToken ct)
        {
            var existing = await db.Payments.SingleOrDefaultAsync(p => p.ActorId == scope.ActorId && p.IdempotencyKey == key, ct);
            return existing is null ? null : new(existing.Id, existing.StatementId, existing.Amount,
                existing.PaymentDate, existing.Method, existing.Reference);
        }

        public async Task<PaymentTotals> TotalsAsync(CancellationToken ct)
        {
            var paid = await db.Payments.Where(p => p.StatementId == scope.StatementId).SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
            return new(paid, scope.Total + await BillingBalances.AdjustmentsAsync(db, scope.StatementId, ct));
        }

        public async Task<Guid> SaveAsync(PaymentInput input, SimulatedPaymentReceipt receipt, DateTimeOffset at, CancellationToken ct)
        {
            var payment = new SimulatedPayment
            {
                StatementId = scope.StatementId,
                ActorId = scope.ActorId,
                Amount = input.Amount,
                IdempotencyKey = input.IdempotencyKey,
                At = at,
                PaymentDate = receipt.Date,
                Method = receipt.Method,
                Reference = receipt.Reference
            };
            db.Payments.Add(payment);
            var run = await db.BillingRuns.SingleAsync(r => r.Id == scope.BillingRunId, ct);
            await changes.RecordAsync("payment.simulated", payment.Id, run.BuildingId, ct);
            changes.Notify($"payment:{payment.Id}", "payment.recorded", scope.StatementId, scope.ActorId);
            await changes.SaveAsync(ct);
            return payment.Id;
        }

        public Task CommitAsync(CancellationToken ct) => changes.CommitAsync(transaction, ct);
        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
