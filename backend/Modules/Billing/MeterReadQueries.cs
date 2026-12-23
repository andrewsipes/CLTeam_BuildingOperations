using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Billing;

internal static class MeterReadQueries
{
    public static IQueryable<ReadingView> EffectiveReadings(OperationsDbContext db) =>
        db.Readings.AsNoTracking().Select(r => new ReadingView
        {
            Id = r.Id,
            Version = r.Version,
            MeterId = r.MeterId,
            Date = r.Date,
            PeriodFrom = r.PeriodFrom,
            PeriodUntil = r.PeriodUntil,
            PhotoContentType = r.PhotoContentType,
            Value = db.ReadingCorrections.Where(c => c.ReadingId == r.Id).OrderByDescending(c => c.Sequence)
                .Select(c => (decimal?)c.Value).FirstOrDefault() ?? r.Value,
            OriginalValue = r.Value,
            CorrectionSequence = db.ReadingCorrections.Where(c => c.ReadingId == r.Id).OrderByDescending(c => c.Sequence)
                .Select(c => (int?)c.Sequence).FirstOrDefault() ?? 0
        });
}
