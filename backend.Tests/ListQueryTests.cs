using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task Px01InventoryAndDirectoryFilterBeforeCountingAndPaging()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        for (var index = 0; index < 31; index++)
        {
            db.Units.Add(new Unit
            {
                BuildingId = factory.BuildingId,
                FloorId = factory.FloorId,
                Number = $"PX01-{index:D2}",
                Area = 40 + index,
                Type = UnitType.Apartment,
                Rooms = 1,
                Width = 90,
                Height = 90
            });
            db.People.Add(new Person
            {
                DisplayName = $"PX01-{index:D2}",
                Email = $"px01-{30 - index:D2}@example.invalid",
                Phone = SyntheticContacts.Phone
            });
        }
        await db.SaveChangesAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var units = $"/api/v1/buildings/{factory.BuildingId}/units?search=%20PX01%20&floorId={factory.FloorId}&isCommonSpace=false";
        var first = await manager.GetFromJsonAsync<JsonElement>(units);
        var next = await manager.GetFromJsonAsync<JsonElement>(units + "&page=2");
        Assert.Equal(31, first.GetProperty("total").GetInt32());
        Assert.Equal(1, first.GetProperty("pageNumber").GetInt32());
        Assert.Equal(2, next.GetProperty("pageNumber").GetInt32());
        Assert.Equal(25, first.GetProperty("items").GetArrayLength());
        Assert.Equal(6, next.GetProperty("items").GetArrayLength());
        Assert.Equal("PX01-25", next.GetProperty("items")[0].GetProperty("number").GetString());
        foreach (var sort in new[] { "number-desc", "area", "area-desc" })
        {
            var result = await manager.GetFromJsonAsync<JsonElement>(units + $"&sort={sort}&pageSize=1");
            Assert.Equal(sort == "area" ? "PX01-00" : "PX01-30", result.GetProperty("items")[0].GetProperty("number").GetString());
            Assert.Equal(31, result.GetProperty("total").GetInt32());
        }
        var match = await manager.GetFromJsonAsync<JsonElement>(units.Replace("PX01%20", "PX01-30%20"));
        Assert.Equal(1, match.GetProperty("total").GetInt32());
        var people = "/api/v1/people?group=residents&q=%20PX01%20&pageSize=1";
        foreach (var (sort, name) in new[] { ("name", "PX01-00"), ("name-desc", "PX01-30"), ("email", "PX01-30") })
        {
            var result = await admin.GetFromJsonAsync<JsonElement>(people + $"&sort={sort}");
            Assert.Equal(31, result.GetProperty("total").GetInt32());
            Assert.Equal(name, result.GetProperty("items")[0].GetProperty("displayName").GetString());
        }
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        await ReadProblemAsync(await resident.GetAsync(units), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await outsider.GetAsync(units), HttpStatusCode.NotFound);
        await ReadProblemAsync(await manager.GetAsync(people), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Px01BillingQueriesUseSqlFiltersStableSortsAndIndependentBalances()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        await AdjustableStatementAsync(manager);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var originalRun = await db.BillingRuns.SingleAsync();
        var issuedRun = new BillingRun
        {
            BuildingId = factory.BuildingId,
            From = originalRun.From.AddYears(-1),
            Until = originalRun.Until.AddYears(-1),
            DueDate = originalRun.DueDate.AddYears(-1),
            Allocation = AllocationMethod.Equal,
            IssuedAt = new DateTimeOffset(2026, 3, 15, 23, 59, 59, TimeSpan.Zero)
        };
        var rangedStatement = new Statement
        {
            BillingRunId = issuedRun.Id,
            UnitId = factory.UnitId,
            HouseholdId = factory.HouseholdId,
            Total = 100m
        };
        db.BillingRuns.Add(issuedRun);
        db.Statements.Add(rangedStatement);
        for (var index = 0; index < 2; index++)
        {
            db.StatementAdjustments.Add(new StatementAdjustment
            {
                StatementId = rangedStatement.Id,
                ActorId = factory.ResidentId,
                IdempotencyKey = Guid.NewGuid(),
                Amount = 3m,
                Reason = "Synthetic query fixture",
                At = issuedRun.IssuedAt
            });
            db.Payments.Add(new SimulatedPayment
            {
                StatementId = rangedStatement.Id,
                ActorId = factory.ResidentId,
                IdempotencyKey = Guid.NewGuid(),
                Amount = 7.5m,
                At = issuedRun.IssuedAt
            });
        }
        var unit = await db.Units.FirstAsync(u => u.Id != factory.UnitId && u.BuildingId == factory.BuildingId && !u.IsCommonSpace);
        for (var index = 0; index < 3; index++)
        {
            db.Meters.Add(new Meter
            {
                BuildingId = factory.BuildingId,
                UnitId = index == 0 ? factory.UnitId : index == 1 ? unit.Id : null,
                SerialNumber = $"PX01-{index}",
                Utility = index == 0 ? "px01-own" : "px01-other",
                UnitOfMeasure = "m3",
                InstalledOn = new DateOnly(2026, 3, 14 + index),
                RetiredOn = index == 2 ? new DateOnly(2026, 3, 20) : null
            });
            db.Tariffs.Add(new Tariff
            {
                BuildingId = factory.BuildingId,
                Utility = "px01-water",
                EffectiveFrom = new DateOnly(2026, 3, 14 + index),
                Rate = 3 - index
            });
        }
        db.Meters.Add(new Meter { BuildingId = factory.BuildingId, SerialNumber = "Legacy unknown", Utility = "legacy-null" });
        await db.SaveChangesAsync();
        var meters = $"/api/v1/meters?buildingId={factory.BuildingId}&search=PX01&pageSize=1";
        foreach (var (sort, serial) in new[] { ("serial", "PX01-0"), ("serial-desc", "PX01-2"), ("newest", "PX01-2"), ("oldest", "PX01-0") })
        {
            var page = await manager.GetFromJsonAsync<JsonElement>(meters + $"&sort={sort}");
            Assert.Equal(3, page.GetProperty("total").GetInt32());
            Assert.Equal(serial, page.GetProperty("items")[0].GetProperty("serialNumber").GetString());
        }
        var filtered = await manager.GetFromJsonAsync<JsonElement>(meters + "&state=Active&utility=px01-other&from=2026-03-15&until=2026-03-15");
        Assert.Equal(1, filtered.GetProperty("total").GetInt32());
        Assert.Equal("PX01-1", filtered.GetProperty("items")[0].GetProperty("serialNumber").GetString());
        var dated = await manager.GetFromJsonAsync<JsonElement>(
            $"/api/v1/meters?buildingId={factory.BuildingId}&utility=px01-other&from=2026-03-15&until=9999-12-31");
        Assert.Equal(2, dated.GetProperty("total").GetInt32());
        var unknown = await manager.GetFromJsonAsync<JsonElement>(
            $"/api/v1/meters?buildingId={factory.BuildingId}&utility=legacy-null&from=2026-03-15");
        Assert.Equal(0, unknown.GetProperty("total").GetInt32());
        var tariffs = $"/api/v1/tariffs?buildingId={factory.BuildingId}&utility=px01-water&pageSize=1";
        foreach (var (sort, rate) in new[] { ("newest", 1m), ("oldest", 3m), ("rate", 1m), ("rate-desc", 3m) })
        {
            var page = await manager.GetFromJsonAsync<JsonElement>(tariffs + $"&sort={sort}");
            Assert.Equal(3, page.GetProperty("total").GetInt32());
            Assert.Equal(rate, page.GetProperty("items")[0].GetProperty("rate").GetDecimal());
        }
        foreach (var search in new[] { "2026-03-15", "2" })
        {
            var page = await manager.GetFromJsonAsync<JsonElement>(tariffs + $"&search={search}&from=2026-03-15&until=2026-03-15");
            Assert.Equal(1, page.GetProperty("total").GetInt32());
        }
        foreach (var sort in new[] { "id", "newest", "oldest", "balance", "balance-desc" })
        {
            var page = await manager.GetFromJsonAsync<JsonElement>(
                $"/api/v1/statements?unitId={factory.UnitId}&from=2026-03-15&until=2026-03-15&sort={sort}&search=2026-03-15");
            Assert.Equal(rangedStatement.Id, page.GetProperty("items")[0].GetProperty("id").GetGuid());
            Assert.Equal(91m, page.GetProperty("items")[0].GetProperty("balance").GetDecimal());
        }
        var excluded = await manager.GetFromJsonAsync<JsonElement>("/api/v1/statements?from=2026-03-16");
        Assert.DoesNotContain(excluded.GetProperty("items").EnumerateArray(), s => s.GetProperty("id").GetGuid() == rangedStatement.Id);
        foreach (var sort in new[] { "newest", "oldest", "cost", "cost-desc" })
        {
            var page = await manager.GetFromJsonAsync<JsonElement>(
                $"/api/v1/billing-runs?buildingId={factory.BuildingId}&allocation=Equal&from=2026-03-15&until=2026-03-15&sort={sort}&search=Equal");
            Assert.Equal(1, page.GetProperty("total").GetInt32());
        }
        foreach (var path in new[] { meters, tariffs, $"/api/v1/billing-runs?buildingId={factory.BuildingId}", "/api/v1/statements?x=1" })
            (await manager.GetAsync(path + "&until=9999-12-31")).EnsureSuccessStatusCode();

        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        var optionsPath = $"/api/v1/billing/filter-options?buildingId={factory.BuildingId}";
        var options = await resident.GetFromJsonAsync<JsonElement>(optionsPath);
        Assert.Contains(options.GetProperty("units").EnumerateArray(), u => u.GetProperty("id").GetGuid() == factory.UnitId);
        Assert.Equal(new[] { "px01-own" }, options.GetProperty("meterUtilities").EnumerateArray()
            .Select(v => v.GetString()).Where(v => v!.StartsWith("px01-")).ToArray());
        Assert.Empty(options.GetProperty("tariffUtilities").EnumerateArray());
        foreach (var client in new[] { technician, outsider })
        {
            var denied = await client.GetFromJsonAsync<JsonElement>(optionsPath);
            Assert.All(denied.EnumerateObject(), field => Assert.Equal(0, field.Value.GetArrayLength()));
        }
        var managerOptions = await manager.GetFromJsonAsync<JsonElement>(optionsPath);
        Assert.Contains(managerOptions.GetProperty("tariffUtilities").EnumerateArray(), v => v.GetString() == "px01-water");
        var global = await resident.GetFromJsonAsync<JsonElement>("/api/v1/billing/filter-options");
        Assert.Empty(global.GetProperty("meterUtilities").EnumerateArray());
        Assert.Empty(global.GetProperty("tariffUtilities").EnumerateArray());
        var archived = await db.Units.SingleAsync(u => u.Id == factory.UnitId);
        archived.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var history = await resident.GetFromJsonAsync<JsonElement>(optionsPath);
        Assert.Contains(history.GetProperty("units").EnumerateArray(), u => u.GetProperty("id").GetGuid() == factory.UnitId);
        Assert.DoesNotContain(history.GetProperty("meterUtilities").EnumerateArray(), value => value.GetString() == "px01-own");
    }

    [Theory]
    [InlineData("meters", "sort=unknown", 400, "One or more validation errors occurred.")]
    [InlineData("tariffs", "from=2026-03-20&until=2026-03-19", 422, "invalid_date_range")]
    [InlineData("meters", "from=2026-03-20&until=2026-03-19", 422, "invalid_date_range")]
    [InlineData("billing-runs", "from=2026-03-20&until=2026-03-19", 422, "invalid_date_range")]
    [InlineData("statements", "from=2026-03-20&until=2026-03-19", 422, "invalid_date_range")]
    [InlineData("statements", "from=not-a-date", 400, "One or more validation errors occurred.")]
    [InlineData("meters", "state=Unknown", 400, "One or more validation errors occurred.")]
    [InlineData("billing-runs", "allocation=999", 400, "One or more validation errors occurred.")]
    [InlineData("statements", "page=0", 400, "invalid_pagination")]
    [InlineData("tariffs", "pageSize=101", 400, "invalid_pagination")]
    [InlineData("meters", "page=2147483647&pageSize=100", 400, "invalid_pagination")]
    public async Task Px01ListQueriesRejectInvalidRequestsSafely(string resource, string query, int status, string code)
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var problem = await ReadProblemAsync(await manager.GetAsync(
            $"/api/v1/{resource}?buildingId={factory.BuildingId}&{query}"), (HttpStatusCode)status);
        Assert.Equal(code, problem.GetProperty("title").GetString());
        Assert.DoesNotContain("not-a-date", problem.GetRawText());
    }

    [Fact]
    public async Task Px01QueryLengthsAndUnitDirectoryBindingsUseSafeMvcValidation()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        foreach (var path in new[]
        {
            $"/api/v1/buildings/{factory.BuildingId}/units?search={new string('x', 201)}",
            $"/api/v1/buildings/{factory.BuildingId}/units?floorId=invalid-guid",
            $"/api/v1/buildings/{factory.BuildingId}/units?sort=unknown",
            $"/api/v1/people?q={new string('x', 255)}",
            "/api/v1/people?sort=unknown",
            $"/api/v1/meters?buildingId={factory.BuildingId}&utility={new string('x', 31)}",
            $"/api/v1/statements?search={new string('x', 201)}"
        })
        {
            var problem = await ReadProblemAsync(await admin.GetAsync(path), HttpStatusCode.BadRequest);
            Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
            Assert.DoesNotContain(new string('x', 201), problem.GetRawText());
            Assert.DoesNotContain("invalid-guid", problem.GetRawText());
        }
    }
}
