using BuildingOperations.Modules.Billing.Domain;

namespace BuildingOperations.Modules.Billing.Application;

public sealed record PaymentScope(Guid StatementId, Guid BillingRunId, decimal Total,
    Guid ActorId, bool Manager, DateOnly Today);
public sealed record PaymentTotals(decimal Paid, decimal AdjustedTotal);
public sealed record PaymentResult(Guid Id, bool Replayed);

public interface IPaymentAuthorization
{
    Task<PaymentScope> RequireAsync(Guid statementId, CancellationToken ct);
}

public interface IPaymentStore
{
    Task<IPaymentTransaction> BeginAsync(PaymentScope scope, CancellationToken ct);
}

public interface IPaymentTransaction : IAsyncDisposable
{
    Task<PaymentRecord?> FindRetryAsync(Guid key, CancellationToken ct);
    Task<PaymentTotals> TotalsAsync(CancellationToken ct);
    Task<Guid> SaveAsync(PaymentInput input, SimulatedPaymentReceipt receipt, DateTimeOffset at, CancellationToken ct);
    Task CommitAsync(CancellationToken ct);
}
