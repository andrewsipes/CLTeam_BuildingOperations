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
        Assert.Equal(HttpStatusCode.Created, (await resident.PostAsJsonAsync(route, body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await resident.PostAsJsonAsync(route, body)).StatusCode);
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
