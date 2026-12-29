namespace BuildingOperations.Modules.Billing.Adapters;

public sealed class FakePaymentProvider(TimeProvider time) : ISimulatedPaymentProvider
{
    public SimulatedPaymentReceipt Create(Guid idempotencyKey) =>
        new(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), "Simulation", $"sim-{idempotencyKey:N}");
}
