using System.Net;
using System.Net.Http.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    private async Task<Guid> PeriodMeterAsync(string serial)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var meter = new Meter { BuildingId = factory.BuildingId, UnitId = factory.UnitId, SerialNumber = serial, Utility = "water" };
        db.Meters.Add(meter);
        await db.SaveChangesAsync();
        return meter.Id;
    }

    [Fact]
    public async Task ReadingPeriodsValidateBoundsRejectOverlapsAndPermitAdjacentPeriods()
    {
        var meter = await PeriodMeterAsync("Period bounds");
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var path = $"/api/v1/meters/{meter}/readings";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var until = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var from = until.AddMonths(-1);
        var input = new { date = until.AddDays(-1), value = 10m, periodFrom = from, periodUntil = until };
        using var missing = await resident.PostAsJsonAsync(path, new { date = until, value = 10 });
        await ReadProblemAsync(missing, HttpStatusCode.BadRequest);
        foreach (var invalid in new[]
        {
            input with { periodFrom = until },
            input with { periodUntil = from },
            input with { date = from },
            input with { date = until.AddDays(1) },
            input with { periodFrom = until.AddDays(-367) }
        })
        {
            using var rejected = await resident.PostAsJsonAsync(path, invalid);
            Assert.Equal("invalid_reading_period", (await ReadProblemAsync(rejected, HttpStatusCode.UnprocessableEntity))
                .GetProperty("title").GetString());
        }
        (await resident.PostAsJsonAsync(path, input)).EnsureSuccessStatusCode();
        using var duplicate = await resident.PostAsJsonAsync(path, input with { date = until });
        Assert.Equal("reading_period_exists", (await ReadProblemAsync(duplicate, HttpStatusCode.Conflict))
            .GetProperty("title").GetString());
        using var overlap = await resident.PostAsJsonAsync(path, input with { periodFrom = from.AddDays(1), date = until });
        Assert.Equal("reading_period_exists", (await ReadProblemAsync(overlap, HttpStatusCode.Conflict))
            .GetProperty("title").GetString());
        (await resident.PostAsJsonAsync(path, new
        {
            date = from,
            value = 0,
            periodFrom = from.AddMonths(-1),
            periodUntil = from
        })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task ReadingPeriodsSerializeConcurrentSubmissionsAndAreScopedPerMeter()
    {
        var meter = await PeriodMeterAsync("Concurrent period");
        var other = await PeriodMeterAsync("Independent period");
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var input = new { date = until, value = 10m, periodFrom = until.AddMonths(-1), periodUntil = until };
        var results = await Task.WhenAll(
            resident.PostAsJsonAsync($"/api/v1/meters/{meter}/readings", input),
            manager.PostAsJsonAsync($"/api/v1/meters/{meter}/readings", input with { date = until.AddDays(-1) }));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        var rejected = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("reading_period_exists", (await ReadProblemAsync(rejected, HttpStatusCode.Conflict))
            .GetProperty("title").GetString());
        foreach (var response in results) response.Dispose();
        (await manager.PostAsJsonAsync($"/api/v1/meters/{other}/readings", input)).EnsureSuccessStatusCode();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal(2, await db.Readings.CountAsync(r => r.MeterId == meter || r.MeterId == other));
        var readings = db.Readings.Where(r => r.MeterId == meter || r.MeterId == other).Select(r => r.Id);
        Assert.Equal(2, await db.Audit.CountAsync(a => a.Action == "meter.reading_recorded" && readings.Contains(a.ResourceId)));
    }

    [Fact]
    public async Task ReadingPeriodsRespectLegacyReadingsWithoutInventingTheirPeriods()
    {
        var meter = await PeriodMeterAsync("Historical period");
        var until = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var from = until.AddMonths(-1);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            db.Readings.Add(new MeterReading { MeterId = meter, Date = until.AddDays(-2), Value = 10 });
            await db.SaveChangesAsync();
        }
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var rejected = await manager.PostAsJsonAsync($"/api/v1/meters/{meter}/readings",
            new { date = until, value = 10, periodFrom = from, periodUntil = until });
        Assert.Equal("reading_period_exists", (await ReadProblemAsync(rejected, HttpStatusCode.Conflict))
            .GetProperty("title").GetString());
        await using var verification = factory.Services.CreateAsyncScope();
        var stored = await verification.ServiceProvider.GetRequiredService<OperationsDbContext>().Readings.SingleAsync(r => r.MeterId == meter);
        Assert.Null(stored.PeriodFrom);
        Assert.Null(stored.PeriodUntil);
    }
}
