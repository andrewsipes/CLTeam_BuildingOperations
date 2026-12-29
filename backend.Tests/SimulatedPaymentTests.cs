using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Modules.Billing;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task SimulatedManagerPaymentsRetainMetadataScopeAndFullRetryIdentity()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        var (id, total) = await AdjustableStatementAsync(manager);
        var route = $"/api/v1/statements/{id}/simulated-payments";
        var key = Guid.NewGuid();
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        object Body(DateOnly day, string method = "Cash", string reference = "Synthetic private receipt") =>
            new { amount = 1m, idempotencyKey = key, paymentDate = day, method, reference };
        await ReadProblemAsync(await outsider.PostAsJsonAsync(route, Body(date)), HttpStatusCode.NotFound);
        Assert.Equal("provider_details_managed", (await ReadProblemAsync(
            await resident.PostAsJsonAsync(route, Body(date)), HttpStatusCode.BadRequest)).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsJsonAsync(route, Body(date))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync(route, Body(date, " Cash ", " Synthetic private receipt "))).StatusCode);
        foreach (var changed in new[] { Body(date.AddDays(-1)), Body(date, "Transfer"), Body(date, reference: "Different") })
            Assert.Equal("payment_retry_mismatch", (await ReadProblemAsync(await manager.PostAsJsonAsync(route, changed),
                HttpStatusCode.Conflict)).GetProperty("title").GetString());
        var detail = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/statements/{id}");
        Assert.Equal(total - 1m, detail.GetProperty("balance").GetDecimal());
        var payment = Assert.Single(detail.GetProperty("payments").EnumerateArray());
        Assert.Equal(date, payment.GetProperty("paymentDate").Deserialize<DateOnly>());
        Assert.Equal("Cash", payment.GetProperty("method").GetString());
        Assert.Equal("Synthetic private receipt", payment.GetProperty("reference").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var events = await db.Audit.Where(a => a.ResourceId == payment.GetProperty("id").GetGuid()).ToListAsync();
        Assert.NotEmpty(events);
        Assert.All(events, a => Assert.DoesNotContain("Synthetic private receipt", a.ChangesJson));
    }

    [Theory]
    [InlineData(null, "Cash", "Reference", 400, "payment_details_required")]
    [InlineData(0, "", "Reference", 400, "payment_details_required")]
    [InlineData(0, "Cash", " ", 400, "payment_details_required")]
    [InlineData(1, "Cash", "Reference", 422, "future_payment")]
    public async Task SimulatedManagerPaymentsRejectMissingBlankAndFutureMetadata(int? offset, string method, string reference,
        int status, string code)
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var (id, _) = await AdjustableStatementAsync(manager);
        var result = await manager.PostAsJsonAsync($"/api/v1/statements/{id}/simulated-payments",
            new
            {
                amount = 1,
                idempotencyKey = Guid.NewGuid(),
                paymentDate = offset is { } days ? (DateOnly?)DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days) : null,
                method,
                reference
            });
        Assert.Equal(code, (await ReadProblemAsync(result, (HttpStatusCode)status)).GetProperty("title").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<OperationsDbContext>().Payments.ToListAsync());
    }

    [Fact]
    public async Task SimulatedResidentPaymentsUseProviderOnlyOnceAndSerializeDifferentRetryKeys()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var (id, total) = await AdjustableStatementAsync(manager);
        var provider = new CountingPaymentProvider();
        await using var scope = factory.Services.CreateAsyncScope();
        var connection = scope.ServiceProvider.GetRequiredService<OperationsDbContext>().Database.GetConnectionString();
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:Operations"] = connection }));
            b.ConfigureServices(s => s.AddSingleton<ISimulatedPaymentProvider>(provider));
        });
        using var resident = app.CreateClient();
        resident.BaseAddress = new Uri("https://localhost");
        resident.DefaultRequestHeaders.Authorization = new("Test", ApiFactory.ResidentOid.ToString());
        var route = $"/api/v1/statements/{id}/simulated-payments";
        var body = new { amount = 1m, idempotencyKey = Guid.NewGuid() };
        using var created = await resident.PostAsJsonAsync(route, body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var creation = await created.Content.ReadFromJsonAsync<JsonElement>();
        var paymentId = creation.GetProperty("id").GetGuid();
        Assert.Equal(3, creation.EnumerateObject().Count());
        Assert.False(creation.GetProperty("replayed").GetBoolean());
        Assert.True(creation.GetProperty("simulated").GetBoolean());
        Assert.Equal($"{route}/{paymentId}", created.Headers.Location?.OriginalString);
        using var replayed = await resident.PostAsJsonAsync(route, body);
        Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
        Assert.Null(replayed.Headers.Location);
        var replay = await replayed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(paymentId, replay.GetProperty("id").GetGuid());
        Assert.Equal(3, replay.EnumerateObject().Count());
        Assert.True(replay.GetProperty("replayed").GetBoolean());
        Assert.True(replay.GetProperty("simulated").GetBoolean());
        Assert.Equal(1, provider.Calls);
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => resident.PostAsJsonAsync(route,
            new { amount = total - 1m, idempotencyKey = Guid.NewGuid() })));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(2, provider.Calls);
        var detail = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/statements/{id}");
        Assert.Equal(0m, detail.GetProperty("balance").GetDecimal());
        Assert.All(detail.GetProperty("payments").EnumerateArray(), p =>
        {
            Assert.Equal("Simulation", p.GetProperty("method").GetString());
            Assert.StartsWith("synthetic-provider-", p.GetProperty("reference").GetString());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SimulatedPaymentFailuresRollBackAndReleaseTheRetryKey(bool failInSql)
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var (id, _) = await AdjustableStatementAsync(manager);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var provider = new FailingPaymentProvider { Fail = !failInSql };
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:Operations"] = db.Database.GetConnectionString() }));
            b.ConfigureServices(s => s.AddSingleton<ISimulatedPaymentProvider>(provider));
        });
        using var resident = app.CreateClient();
        resident.BaseAddress = new Uri("https://localhost");
        resident.DefaultRequestHeaders.Authorization = new("Test", ApiFactory.ResidentOid.ToString());
        var route = $"/api/v1/statements/{id}/simulated-payments";
        var body = new { amount = 1m, idempotencyKey = Guid.NewGuid() };
        if (failInSql)
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER [TR_Test_RejectPayment] ON [Payments] AFTER INSERT AS
                BEGIN
                    THROW 51002, 'Synthetic payment write failure.', 1;
                END
                """);
        try
        {
            using var rejected = await resident.PostAsJsonAsync(route, body);
            var problem = await ReadProblemAsync(rejected, HttpStatusCode.InternalServerError);
            Assert.Equal("internal_error", problem.GetProperty("title").GetString());
            Assert.DoesNotContain("Synthetic payment", problem.GetRawText());
            Assert.False(await db.Payments.AnyAsync(p => p.StatementId == id));
            Assert.False(await db.Outbox.AnyAsync(o => o.ResourceId == id && o.Kind == "payment.recorded"));
            Assert.False(await db.Audit.AnyAsync(a => a.Action == "payment.simulated" && a.Outcome == "Success"));
            var failure = await db.Audit.SingleAsync(a => a.ResourceId == id && a.Action == "payment.simulated" && a.Outcome == "Failure");
            Assert.Equal(problem.GetProperty("traceId").GetString(), failure.CorrelationId);
            using var details = JsonDocument.Parse(failure.ChangesJson!);
            Assert.False(details.RootElement.GetProperty("committed").GetBoolean());
        }
        finally
        {
            if (failInSql)
                await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [TR_Test_RejectPayment];");
        }
        provider.Fail = false;
        using var accepted = await resident.PostAsJsonAsync(route, body);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var payment = await db.Payments.SingleAsync(p => p.StatementId == id);
        Assert.Equal(body.idempotencyKey, payment.IdempotencyKey);
        Assert.Equal("payment.recorded", (await db.Outbox.SingleAsync(o => o.ResourceId == id && o.Kind == "payment.recorded")).Kind);
        Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == payment.Id && a.Action == "payment.simulated" && a.Outcome == "Success"));
    }

    private sealed class FailingPaymentProvider : ISimulatedPaymentProvider
    {
        public bool Fail { get; set; }
        public SimulatedPaymentReceipt Create(Guid key) => Fail
            ? throw new InvalidOperationException("Synthetic payment provider failure.")
            : new(DateOnly.FromDateTime(DateTime.UtcNow), "Simulation", $"synthetic-retry-{key:N}");
    }

    private sealed class CountingPaymentProvider : ISimulatedPaymentProvider
    {
        public int Calls { get; private set; }
        public SimulatedPaymentReceipt Create(Guid key)
        {
            Calls++;
            return new(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-Calls), "Simulation", $"synthetic-provider-{key:N}");
        }
    }
}
