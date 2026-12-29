using BuildingOperations.Modules.Billing.Domain;

namespace BuildingOperations.Modules.Billing.Application;

public sealed class SimulatedPaymentService(IPaymentAuthorization authorization, IPaymentStore store,
    ISimulatedPaymentProvider provider, TimeProvider time)
{
    public async Task<PaymentResult> RecordAsync(Guid statementId, PaymentInput input, CancellationToken ct)
    {
        var scope = await authorization.RequireAsync(statementId, ct);
        PaymentRules.Validate(input, scope.Manager, scope.Today);
        await using var transaction = await store.BeginAsync(scope, ct);
        var existing = await transaction.FindRetryAsync(input.IdempotencyKey, ct);
        if (existing is not null)
        {
            PaymentRules.RequireMatchingRetry(existing, statementId, input, scope.Manager);
            return new(existing.Id, Replayed: true);
        }
        var totals = await transaction.TotalsAsync(ct);
        PaymentRules.RequireBalance(input.Amount, totals.Paid, totals.AdjustedTotal);
        var receipt = scope.Manager
            ? new SimulatedPaymentReceipt(input.PaymentDate!.Value, input.Method!.Trim(), input.Reference!.Trim())
            : provider.Create(input.IdempotencyKey);
        var id = await transaction.SaveAsync(input, receipt, time.GetUtcNow(), ct);
        await transaction.CommitAsync(ct);
        return new(id, Replayed: false);
    }
}
