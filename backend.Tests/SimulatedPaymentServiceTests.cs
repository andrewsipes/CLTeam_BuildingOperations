using BuildingOperations.Modules.Billing;
using BuildingOperations.Modules.Billing.Application;
using BuildingOperations.Modules.Billing.Domain;
using BuildingOperations.Shared;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class SimulatedPaymentServiceTests
{
    [Fact]
    public async Task ResidentReceiptIsCreatedOnlyAfterLockedRetryAndBalanceChecks()
    {
        var ports = new PaymentPorts();
        var result = await ports.Service.RecordAsync(ports.Scope.StatementId, ports.Input, default);
        Assert.False(result.Replayed);
        Assert.Equal(ports.PaymentId, result.Id);
        Assert.Equal(ports.Receipt, ports.SavedReceipt);
        Assert.Equal(PaymentPorts.Now, ports.SavedAt);
        Assert.Equal(["authorize", "begin", "retry", "totals", "provider", "save", "commit", "dispose"], ports.Calls);
        Assert.True(ports.Committed);
    }

    [Fact]
    public async Task ManagerReceiptIsNormalizedWithoutCallingTheProvider()
    {
        var ports = new PaymentPorts { Manager = true };
        var date = ports.Scope.Today.AddDays(-1);
        var input = ports.Input with { PaymentDate = date, Method = " Cash ", Reference = " Synthetic receipt " };
        await ports.Service.RecordAsync(ports.Scope.StatementId, input, default);
        Assert.Equal(new(date, "Cash", "Synthetic receipt"), ports.SavedReceipt);
        Assert.Equal(["authorize", "begin", "retry", "totals", "save", "commit", "dispose"], ports.Calls);
    }

    [Fact]
    public async Task ExactRetryDoesNotCheckBalanceCallProviderSaveOrCommit()
    {
        var ports = new PaymentPorts();
        ports.Existing = new(ports.PaymentId, ports.Scope.StatementId, ports.Input.Amount, null, null, null);
        var result = await ports.Service.RecordAsync(ports.Scope.StatementId, ports.Input, default);
        Assert.Equal(new(ports.PaymentId, Replayed: true), result);
        Assert.Equal(["authorize", "begin", "retry", "dispose"], ports.Calls);
        Assert.False(ports.Committed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConflictingRetryDisposesWithoutCallingProviderOrWriting(bool differentStatement)
    {
        var ports = new PaymentPorts();
        ports.Existing = new(ports.PaymentId, differentStatement ? Guid.NewGuid() : ports.Scope.StatementId,
            differentStatement ? ports.Input.Amount : ports.Input.Amount + 1m, null, null, null);
        var error = await Assert.ThrowsAsync<DomainException>(() =>
            ports.Service.RecordAsync(ports.Scope.StatementId, ports.Input, default));
        Assert.Equal("payment_retry_mismatch", error.Code);
        Assert.Equal(409, error.Status);
        Assert.Equal(["authorize", "begin", "retry", "dispose"], ports.Calls);
    }

    [Fact]
    public async Task AdjustedBalanceRejectsOverpaymentBeforeProviderOrWrite()
    {
        var ports = new PaymentPorts { Totals = new(8m, 7m) };
        var error = await Assert.ThrowsAsync<DomainException>(() =>
            ports.Service.RecordAsync(ports.Scope.StatementId, ports.Input, default));
        Assert.Equal("overpayment", error.Code);
        Assert.Equal(409, error.Status);
        Assert.Equal(["authorize", "begin", "retry", "totals", "dispose"], ports.Calls);
    }

    [Fact]
    public async Task AuthorizationPrecedesDomainValidationAndInvalidInputDoesNotOpenATransaction()
    {
        var ports = new PaymentPorts();
        var error = await Assert.ThrowsAsync<DomainException>(() =>
            ports.Service.RecordAsync(ports.Scope.StatementId, ports.Input with { IdempotencyKey = Guid.Empty }, default));
        Assert.Equal("invalid_payment", error.Code);
        Assert.Equal(["authorize"], ports.Calls);
    }

    [Theory]
    [InlineData("authorize")]
    [InlineData("begin")]
    [InlineData("retry")]
    [InlineData("totals")]
    [InlineData("provider")]
    [InlineData("save")]
    [InlineData("commit")]
    public async Task FailuresPropagateAndDisposeAnyAcquiredTransaction(string operation)
    {
        var ports = new PaymentPorts { FailAt = operation };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ports.Service.RecordAsync(ports.Scope.StatementId, ports.Input, default));
        Assert.Same(ports.Failure, error);
        Assert.Equal(operation is not ("authorize" or "begin"), ports.Calls.Contains("dispose"));
        Assert.False(ports.Committed);
        Assert.Equal(operation, ports.Calls.Last(c => c != "dispose"));
    }

    private sealed class PaymentPorts : IPaymentAuthorization, IPaymentStore, IPaymentTransaction, ISimulatedPaymentProvider
    {
        public static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        private readonly PaymentScope scope = new(Guid.NewGuid(), Guid.NewGuid(), 10m, Guid.NewGuid(), false, new(2026, 12, 28));
        public bool Manager { get; init; }
        public PaymentScope Scope => scope with { Manager = Manager };
        public PaymentInput Input { get; } = new(Guid.NewGuid(), 1m);
        public Guid PaymentId { get; } = Guid.NewGuid();
        public SimulatedPaymentReceipt Receipt { get; } = new(new(2026, 12, 27), "Simulation", "Synthetic receipt");
        public PaymentRecord? Existing { get; set; }
        public PaymentTotals Totals { get; init; } = new(0m, 10m);
        public List<string> Calls { get; } = [];
        public string? FailAt { get; init; }
        public InvalidOperationException Failure { get; } = new("Synthetic payment failure.");
        public SimulatedPaymentReceipt? SavedReceipt { get; private set; }
        public DateTimeOffset? SavedAt { get; private set; }
        public bool Committed { get; private set; }
        public SimulatedPaymentService Service => new(this, this, this, new FixedTime());

        private void Call(string operation)
        {
            Calls.Add(operation);
            if (FailAt == operation) throw Failure;
        }

        public Task<PaymentScope> RequireAsync(Guid statementId, CancellationToken ct)
        {
            Call("authorize");
            Assert.Equal(Scope.StatementId, statementId);
            return Task.FromResult(Scope);
        }

        public Task<IPaymentTransaction> BeginAsync(PaymentScope authorized, CancellationToken ct)
        {
            Call("begin");
            Assert.Equal(Scope, authorized);
            return Task.FromResult<IPaymentTransaction>(this);
        }

        public Task<PaymentRecord?> FindRetryAsync(Guid key, CancellationToken ct)
        {
            Call("retry");
            Assert.Equal(Input.IdempotencyKey, key);
            return Task.FromResult(Existing);
        }

        public Task<PaymentTotals> TotalsAsync(CancellationToken ct)
        {
            Call("totals");
            return Task.FromResult(Totals);
        }

        public SimulatedPaymentReceipt Create(Guid key)
        {
            Call("provider");
            Assert.Equal(Input.IdempotencyKey, key);
            return Receipt;
        }

        public Task<Guid> SaveAsync(PaymentInput input, SimulatedPaymentReceipt receipt, DateTimeOffset at, CancellationToken ct)
        {
            Call("save");
            Assert.Equal(Input.Amount, input.Amount);
            SavedReceipt = receipt;
            SavedAt = at;
            return Task.FromResult(PaymentId);
        }

        public Task CommitAsync(CancellationToken ct)
        {
            Call("commit");
            Committed = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Call("dispose");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => PaymentPorts.Now;
    }
}
