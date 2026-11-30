using BuildingOperations.Shared;

namespace BuildingOperations.Modules.Billing;

public static class BillingCalculator
{
    public static decimal Money(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static decimal Rent(decimal monthlyRent, DateOnly from, DateOnly until)
    {
        if (until <= from || monthlyRent < 0)
            throw new DomainException(400, "invalid_rent_period", "Rent requires a positive period and nonnegative rate.");
        var total = 0m;
        for (var cursor = from; cursor < until;)
        {
            var nextMonth = new DateOnly(cursor.Year, cursor.Month, 1).AddMonths(1);
            var end = nextMonth < until ? nextMonth : until;
            total += monthlyRent * (end.DayNumber - cursor.DayNumber) / DateTime.DaysInMonth(cursor.Year, cursor.Month);
            cursor = end;
        }
        return Money(total);
    }

    public static IReadOnlyDictionary<Guid, decimal> Allocate(decimal total, IReadOnlyDictionary<Guid, decimal> weights)
    {
        if (total < 0 || Money(total) != total || weights.Count == 0 || weights.Values.Any(w => w <= 0))
            throw new DomainException(400, "invalid_allocation", "Use a nonnegative two-decimal total and positive allocation weights.");
        var sum = weights.Values.Sum();
        var allocations = weights.OrderBy(w => w.Key).Select(w =>
        {
            var raw = total * w.Value / sum;
            var floor = decimal.Floor(raw * 100) / 100;
            return (Id: w.Key, Amount: floor, Remainder: raw - floor);
        }).ToList();
        var cents = decimal.ToInt32((total - allocations.Sum(a => a.Amount)) * 100);
        var extra = allocations.OrderByDescending(a => a.Remainder).ThenBy(a => a.Id).Take(cents).Select(a => a.Id).ToHashSet();
        return allocations.ToDictionary(a => a.Id, a => a.Amount + (extra.Contains(a.Id) ? 0.01m : 0));
    }
}
