namespace BuildingOperations.Modules.Billing;

public interface ISimulatedPaymentProvider
{
    SimulatedPaymentReceipt Create(Guid idempotencyKey);
}

public sealed record SimulatedPaymentReceipt(DateOnly Date, string Method, string Reference);
