using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task BillingTermsDefaultFromIssueDateRequireScopedVersionedUpdatesAndDetectStalePreview()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var route = $"/api/v1/buildings/{factory.BuildingId}/billing-settings";
        var settings = await manager.GetFromJsonAsync<JsonElement>(route);
        Assert.Equal(30, settings.GetProperty("dueDays").GetInt32());
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var body = new { buildingId = factory.BuildingId, from = until.AddMonths(-1), until, sharedCost = 0, allocation = "Equal" };
        var preview = await manager.PostAsJsonAsync("/api/v1/billing-runs/preview", body);
        preview.EnsureSuccessStatusCode();
        var first = (await preview.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToArray();
        Assert.All(first, p => Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30),
            p.GetProperty("dueDate").Deserialize<DateOnly>()));
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var update = new { dueDays = 7, version = settings.GetProperty("version").GetString() };
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PutAsJsonAsync(route, update)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync(route, update)).StatusCode);
        (await manager.PutAsJsonAsync(route, update)).EnsureSuccessStatusCode();
        await ReadProblemAsync(await manager.PutAsJsonAsync(route, update), HttpStatusCode.Conflict);
        var stale = await manager.PostAsJsonAsync("/api/v1/billing-runs", new
        {
            body.buildingId,
            body.from,
            body.until,
            body.sharedCost,
            body.allocation,
            expectedFingerprints = first.Select(p => p.GetProperty("fingerprint").GetString()).ToArray()
        });
        Assert.Equal("billing_preview_changed", (await ReadProblemAsync(stale, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        var issued = await manager.PostAsJsonAsync("/api/v1/billing-runs", body);
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        settings = await manager.GetFromJsonAsync<JsonElement>(route);
        (await manager.PutAsJsonAsync(route, new { dueDays = 0, version = settings.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/v1/billing-runs", body)).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7), (await db.BillingRuns.SingleAsync()).DueDate);
        settings = await manager.GetFromJsonAsync<JsonElement>(route);
        var invalid = await manager.PutAsJsonAsync(route, new { dueDays = int.MaxValue, version = settings.GetProperty("version").GetString() });
        Assert.Equal("invalid_due_days", (await ReadProblemAsync(invalid, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task BillingNamedExpensesAllocateIndividuallyAndCannotBeReplacedOnRetry()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        object Body(decimal second) => new
        {
            buildingId = factory.BuildingId,
            from = until.AddMonths(-1),
            until,
            sharedCost = 0.01m,
            allocation = "FloorArea",
            expenses = new[] { new { name = "Cleaning", amount = 0.01m }, new { name = "Repairs", amount = second } }
        };
        using var first = await manager.PostAsJsonAsync("/api/v1/billing-runs/preview", Body(10m));
        using var repeated = await manager.PostAsJsonAsync("/api/v1/billing-runs/preview", Body(10m));
        first.EnsureSuccessStatusCode(); repeated.EnsureSuccessStatusCode();
        Assert.Equal(await first.Content.ReadAsStringAsync(), await repeated.Content.ReadAsStringAsync());
        var items = (await first.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToArray();
        foreach (var (name, expected) in new[] { ("Shared costs", .01m), ("Shared Cleaning", .01m), ("Shared Repairs", 10m) })
            Assert.Equal(expected, items.Sum(p => p.GetProperty("lines").EnumerateArray()
                .Single(l => l.GetProperty("description").GetString() == name).GetProperty("amount").GetDecimal()));
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsJsonAsync("/api/v1/billing-runs", Body(10m))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/v1/billing-runs", Body(10m))).StatusCode);
        Assert.Equal("billing_retry_mismatch", (await ReadProblemAsync(
            await manager.PostAsJsonAsync("/api/v1/billing-runs", Body(9m)), HttpStatusCode.Conflict)).GetProperty("title").GetString());
        await ReadProblemAsync(await manager.PostAsJsonAsync("/api/v1/billing-runs/preview", new
        { buildingId = factory.BuildingId, from = until.AddMonths(-1), until, sharedCost = 0, allocation = "Equal", expenses = new object?[] { null } }),
            HttpStatusCode.BadRequest);
    }

    private async Task<(Guid Id, decimal Total)> AdjustableStatementAsync(HttpClient manager)
    {
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        (await manager.PostAsJsonAsync("/api/v1/billing-runs", new
        { buildingId = factory.BuildingId, from = until.AddMonths(-1), until, sharedCost = 0, allocation = "Equal" })).EnsureSuccessStatusCode();
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var item = (await resident.GetFromJsonAsync<JsonElement>("/api/v1/statements")).GetProperty("items")[0];
        return (item.GetProperty("id").GetGuid(), item.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task BillingAdjustmentsAreScopedReasonedRetrySafeImmutableAndIncludedInEveryBalance()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var (id, total) = await AdjustableStatementAsync(manager);
        var route = $"/api/v1/statements/{id}/adjustments";
        var body = new { idempotencyKey = Guid.NewGuid(), amount = -10m, reason = "Synthetic private adjustment reason" };
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PostAsJsonAsync(route, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(route, body)).StatusCode);
        var dashboard = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/dashboard?buildingId={factory.BuildingId}");
        var results = await Task.WhenAll(manager.PostAsJsonAsync(route, body), manager.PostAsJsonAsync(route, body));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        var detail = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/statements/{id}");
        Assert.Equal(total, detail.GetProperty("statement").GetProperty("total").GetDecimal());
        Assert.Equal(total - 10m, detail.GetProperty("adjustedTotal").GetDecimal());
        Assert.Equal(total - 10m, detail.GetProperty("balance").GetDecimal());
        Assert.Single(detail.GetProperty("adjustments").EnumerateArray());
        var refreshed = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/dashboard?buildingId={factory.BuildingId}");
        Assert.Equal(dashboard.GetProperty("outstandingBalance").GetDecimal() - 10m, refreshed.GetProperty("outstandingBalance").GetDecimal());
        var current = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/dashboard/resident?buildingId={factory.BuildingId}");
        Assert.Equal(total - 10m, current.GetProperty("latestStatement").GetProperty("balance").GetDecimal());
        var unit = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/units/{factory.UnitId}/statements");
        Assert.Equal(total - 10m, unit.GetProperty("items")[0].GetProperty("total").GetDecimal());
        Assert.Equal("adjustment_retry_mismatch", (await ReadProblemAsync(await manager.PostAsJsonAsync(route,
            new { body.idempotencyKey, amount = -9m, body.reason }), HttpStatusCode.Conflict)).GetProperty("title").GetString());
        Assert.Equal("excess_credit", (await ReadProblemAsync(await manager.PostAsJsonAsync(route,
            new { idempotencyKey = Guid.NewGuid(), amount = -total, reason = "Too large" }), HttpStatusCode.Conflict)).GetProperty("title").GetString());
        await ReadProblemAsync(await manager.PostAsJsonAsync(route,
            new { idempotencyKey = Guid.NewGuid(), amount = 0, reason = "No amount" }), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await manager.PostAsJsonAsync(route,
            new { idempotencyKey = Guid.NewGuid(), amount = 1, reason = " " }), HttpStatusCode.BadRequest);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var adjustment = await db.StatementAdjustments.SingleAsync();
        Assert.Equal(total - 10m, await db.Database.SqlQuery<decimal>(
            $"SELECT Balance AS [Value] FROM dbo.StatementBalancesForBuilding({factory.BuildingId}) WHERE StatementId = {id}").SingleAsync());
        var audit = await db.Audit.Where(a => a.ResourceId == adjustment.Id).ToListAsync();
        Assert.Contains(audit, a => a.Action == "statement.adjusted");
        Assert.Contains(audit, a => a.Action == "database.StatementAdjustment.inserted");
        Assert.All(audit, a => Assert.DoesNotContain(body.reason, a.ChangesJson));
        var rejected = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE StatementAdjustments SET Amount = 0 WHERE Id = {adjustment.Id}"));
        Assert.Equal(51001, rejected.Number);
        adjustment.Reason = "Edited";
        var immutable = await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync());
        Assert.Equal("immutable_record", immutable.Code);
    }

    [Fact]
    public async Task BillingStatementListMatchesIssuedDateAndDetailBalancesWithoutAggregateFanout()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var (id, total) = await AdjustableStatementAsync(manager);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var issuedAt = await db.BillingRuns
            .Where(r => db.Statements.Any(s => s.Id == id && s.BillingRunId == r.Id))
            .Select(r => r.IssuedAt).SingleAsync();
        async Task AssertSummary(decimal adjustmentTotal, decimal balance)
        {
            foreach (var client in new[] { manager, resident })
            {
                var list = await client.GetFromJsonAsync<JsonElement>($"/api/v1/statements?buildingId={factory.BuildingId}");
                var item = list.GetProperty("items").EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == id);
                var detail = await client.GetFromJsonAsync<JsonElement>($"/api/v1/statements/{id}");
                Assert.Equal(issuedAt, item.GetProperty("issuedAt").GetDateTimeOffset());
                Assert.Equal(issuedAt, detail.GetProperty("statement").GetProperty("issuedAt").GetDateTimeOffset());
                Assert.Equal(total, item.GetProperty("total").GetDecimal());
                Assert.Equal(adjustmentTotal, item.GetProperty("adjustmentTotal").GetDecimal());
                Assert.Equal(balance, item.GetProperty("balance").GetDecimal());
                Assert.Equal(balance, detail.GetProperty("balance").GetDecimal());
                Assert.Equal(balance, detail.GetProperty("statement").GetProperty("balance").GetDecimal());
            }
        }
        await AssertSummary(0, total);
        foreach (var amount in new[] { 1m, 2m })
            (await resident.PostAsJsonAsync($"/api/v1/statements/{id}/simulated-payments",
                new { idempotencyKey = Guid.NewGuid(), amount })).EnsureSuccessStatusCode();
        foreach (var amount in new[] { -5m, 1m })
            (await manager.PostAsJsonAsync($"/api/v1/statements/{id}/adjustments",
                new { idempotencyKey = Guid.NewGuid(), amount, reason = "Synthetic list-balance validation" })).EnsureSuccessStatusCode();
        await AssertSummary(-4, total - 7);
        (await resident.PostAsJsonAsync($"/api/v1/statements/{id}/simulated-payments",
            new { idempotencyKey = Guid.NewGuid(), amount = total - 7 })).EnsureSuccessStatusCode();
        await AssertSummary(-4, 0);
        (await manager.PostAsJsonAsync($"/api/v1/statements/{id}/adjustments",
            new { idempotencyKey = Guid.NewGuid(), amount = -1m, reason = "Synthetic post-payment credit" })).EnsureSuccessStatusCode();
        await AssertSummary(-5, -1);
    }

    [Fact]
    public async Task BillingCreditsAfterPaymentRemainVisibleWithoutPermittingFurtherOverpayment()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var (id, total) = await AdjustableStatementAsync(manager);
        (await resident.PostAsJsonAsync($"/api/v1/statements/{id}/simulated-payments",
            new { idempotencyKey = Guid.NewGuid(), amount = total })).EnsureSuccessStatusCode();
        (await manager.PostAsJsonAsync($"/api/v1/statements/{id}/adjustments",
            new { idempotencyKey = Guid.NewGuid(), amount = -1m, reason = "Credit after full payment" })).EnsureSuccessStatusCode();
        var detail = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/statements/{id}");
        Assert.Equal(-1m, detail.GetProperty("balance").GetDecimal());
        Assert.Equal("overpayment", (await ReadProblemAsync(await resident.PostAsJsonAsync(
            $"/api/v1/statements/{id}/simulated-payments", new { idempotencyKey = Guid.NewGuid(), amount = .01m }),
            HttpStatusCode.Conflict)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task BillingAdjustmentsAndPaymentsSerializeAndOverdueJobsUseAdjustedCharges()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var (id, total) = await AdjustableStatementAsync(manager);
        (await resident.PostAsJsonAsync($"/api/v1/statements/{id}/simulated-payments",
            new { idempotencyKey = Guid.NewGuid(), amount = total - 10m })).EnsureSuccessStatusCode();
        var credits = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => manager.PostAsJsonAsync(
            $"/api/v1/statements/{id}/adjustments",
            new { idempotencyKey = Guid.NewGuid(), amount = -total, reason = "Concurrent full credit" })));
        Assert.Single(credits, c => c.StatusCode == HttpStatusCode.Created);
        Assert.Single(credits, c => c.StatusCode == HttpStatusCode.Conflict);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await new ScheduledOperations(db, new WorkOrderClock(DateTimeOffset.UtcNow.AddDays(40)),
            scope.ServiceProvider.GetRequiredService<ReadCache>(), scope.ServiceProvider.GetRequiredService<AuditFailureWriter>())
            .RunAsync(default);
        Assert.False((await db.Statements.SingleAsync(s => s.Id == id)).Overdue);
        Assert.Empty(await db.Outbox.Where(o => o.Kind == "statement.overdue" && o.ResourceId == id).ToListAsync());
        Assert.Equal(total - 10m, (await db.Payments.SingleAsync(p => p.StatementId == id)).Amount);
        Assert.Equal(total, (await db.Statements.SingleAsync(s => s.Id == id)).Total);
    }

    [Fact]
    public async Task BillingTermsIgnoreMetersInstalledAfterPeriodAndRequireSplitForMidperiodInstallation()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var meter = new Meter
        {
            BuildingId = factory.BuildingId,
            SerialNumber = "Synthetic installation boundary",
            Utility = "electricity",
            UnitOfMeasure = "kWh",
            InstalledOn = until
        };
        db.Meters.Add(meter);
        await db.SaveChangesAsync();
        var body = new { buildingId = factory.BuildingId, from = until.AddMonths(-1), until, sharedCost = 0, allocation = "Equal" };
        (await manager.PostAsJsonAsync("/api/v1/billing-runs/preview", body)).EnsureSuccessStatusCode();
        meter.InstalledOn = body.from.AddDays(1);
        await db.SaveChangesAsync();
        Assert.Equal("meter_installed_in_period", (await ReadProblemAsync(
            await manager.PostAsJsonAsync("/api/v1/billing-runs/preview", body), HttpStatusCode.Conflict)).GetProperty("title").GetString());
    }
}
