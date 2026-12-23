namespace BuildingOperations.Modules.Billing;

public interface ISimulatedPaymentProvider
{
    SimulatedPaymentReceipt Create(Guid idempotencyKey);
}

public sealed record SimulatedPaymentReceipt(DateOnly Date, string Method, string Reference);

public sealed class FakePaymentProvider(TimeProvider time) : ISimulatedPaymentProvider
{
    public SimulatedPaymentReceipt Create(Guid idempotencyKey) =>
        new(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), "Simulation", $"sim-{idempotencyKey:N}");
}
