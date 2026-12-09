using BuildingOperations.Modules.Billing;
using BuildingOperations.Modules.Maintenance;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class DomainTests
{
    [Fact]
    public void AllocationPreservesEveryCentAndUsesStableTieBreaking()
    {
        var a = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var b = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var c = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var result = BillingCalculator.Allocate(10m, new Dictionary<Guid, decimal> { [c] = 1, [b] = 1, [a] = 1 });
        Assert.Equal(10m, result.Values.Sum());
        Assert.Equal(3.34m, result[a]);
        Assert.Equal(3.33m, result[b]);
    }

    [Fact]
    public void WeightedAllocationHandlesSmallTotals()
    {
        var weights = Enumerable.Range(1, 200).ToDictionary(_ => Guid.NewGuid(), i => (decimal)i);
        var result = BillingCalculator.Allocate(0.03m, weights);
        Assert.Equal(0.03m, result.Values.Sum());
        Assert.All(result.Values, value => Assert.Equal(value, decimal.Round(value, 2)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void InvalidAllocationWeightsAreRejected(int weight) =>
        Assert.Throws<DomainException>(() => BillingCalculator.Allocate(10, new Dictionary<Guid, decimal> { [Guid.NewGuid()] = weight }));

    [Theory]
    [InlineData(WorkStatus.Submitted, WorkStatus.Resolved, false)]
    [InlineData(WorkStatus.Submitted, WorkStatus.Triaged, true)]
    [InlineData(WorkStatus.Assigned, WorkStatus.InProgress, true)]
    [InlineData(WorkStatus.InProgress, WorkStatus.OnHold, true)]
    [InlineData(WorkStatus.OnHold, WorkStatus.InProgress, true)]
    [InlineData(WorkStatus.OnHold, WorkStatus.Resolved, false)]
    [InlineData(WorkStatus.Resolved, WorkStatus.InProgress, true)]
    [InlineData(WorkStatus.Closed, WorkStatus.InProgress, false)]
    public void MaintenanceTransitionsFollowLifecycle(WorkStatus from, WorkStatus to, bool allowed) =>
        Assert.Equal(allowed, WorkOrderRules.CanTransition(from, to));

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(604799, true)]
    [InlineData(604800, false)]
    public void ReopeningIsLimitedToSevenDaysAfterResolution(int elapsedSeconds, bool allowed)
    {
        var resolved = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var work = new WorkOrder { Status = WorkStatus.Resolved, ResolvedAt = resolved };
        Assert.Equal(allowed, WorkOrderRules.CanReopen(work, resolved.AddSeconds(elapsedSeconds)));
    }

    [Theory]
    [InlineData(-10, 0, false)]
    [InlineData(10, 20, false)]
    [InlineData(-1, 1, true)]
    [InlineData(9, 11, true)]
    [InlineData(0, 10, true)]
    [InlineData(2, 8, true)]
    [InlineData(-1, 11, true)]
    public void LeaseOverlapUsesHalfOpenIntervals(int start, int end, bool conflicts)
    {
        var from = new DateOnly(2035, 1, 1);
        var lease = new Lease { UnitId = Guid.NewGuid(), From = from, Until = from.AddDays(10) };
        var conflictsWithRequest = LeaseRules.ConflictsWithReservation(
            lease.UnitId, from.AddDays(start), from.AddDays(end)).Compile();

        Assert.Equal(conflicts, conflictsWithRequest(lease));
    }

    [Fact]
    public void LeaseOverlapOnlyConsidersActiveReservationsForTheSameUnit()
    {
        var from = new DateOnly(2035, 1, 1);
        var until = from.AddDays(10);
        var unit = Guid.NewGuid();
        var lease = new Lease { Id = Guid.NewGuid(), UnitId = unit, From = from, Until = until };
        var conflictsWithRequest = LeaseRules.ConflictsWithReservation(unit, from, until).Compile();
        Assert.True(conflictsWithRequest(lease));
        Assert.False(LeaseRules.ConflictsWithReservation(unit, from, until, lease.Id).Compile()(lease));
        Assert.False(conflictsWithRequest(new Lease { UnitId = Guid.NewGuid(), From = from, Until = until }));
        Assert.False(conflictsWithRequest(new Lease { UnitId = unit, From = from, Until = until, Cancelled = true }));
    }

    [Fact]
    public async Task InFlightFillCannotReplaceDataAfterInvalidation()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new ReadCache(memory, NullLogger<ReadCache>.Instance, new Microsoft.AspNetCore.Http.HttpContextAccessor());
        var stale = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = cache.GetAsync(ReadCacheTarget.MapGeometry, "example", () => stale.Task);
        cache.Invalidate();
        stale.SetResult(1);
        Assert.Equal(1, await pending);
        Assert.Equal(2, await cache.GetAsync(ReadCacheTarget.MapGeometry, "example", () => Task.FromResult(2)));
        Assert.Equal(2, await cache.GetAsync(ReadCacheTarget.MapGeometry, "example", () => Task.FromResult(3)));
    }

    [Fact]
    public void RentIsProratedAcrossCalendarMonthsWithoutDoubleCharging()
    {
        Assert.Equal(1000m, BillingCalculator.Rent(1000m, new DateOnly(2026, 2, 1), new DateOnly(2026, 3, 1)));
        Assert.Equal(500m, BillingCalculator.Rent(1000m, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 15)));
        Assert.Equal(2000m, BillingCalculator.Rent(1000m, new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1)));
    }

    [Fact]
    public void RentRoundsTheCombinedProrationRatherThanEachMonth()
    {
        Assert.Equal(0.01m, BillingCalculator.Rent(0.15m,
            new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 2)));
        Assert.Equal(0.01m, BillingCalculator.Rent(0.15m,
            new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 2)));
    }
}
