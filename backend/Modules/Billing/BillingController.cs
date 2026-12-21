using System.ComponentModel.DataAnnotations;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Billing;

[ApiController, Route("api/v1")]
public sealed class BillingController(OperationsDbContext db, Access access, Changes changes, TimeProvider time) : ControllerBase
{
    [HttpPost("meters")]
    [ProducesResponseType<Meter>(StatusCodes.Status201Created)]
    public async Task<IActionResult> AddMeter(MeterRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(request.BuildingId, ct);
        await RequireUtilityAsync(request.Utility, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBuildingAsync(request.BuildingId, ct);
        if (request.UnitId is { } unitId) await LeaseRules.LockUnitAsync(db, unitId, ct);
        if (!await db.Buildings.AnyAsync(b => b.Id == request.BuildingId, ct) ||
            request.UnitId is { } unit && !await db.Units.AnyAsync(u => u.Id == unit && u.BuildingId == request.BuildingId, ct))
            throw DomainException.NotFound();
        var meter = new Meter { BuildingId = request.BuildingId, UnitId = request.UnitId, SerialNumber = request.SerialNumber.Trim(), Utility = request.Utility.Trim().ToLowerInvariant() };
        db.Meters.Add(meter);
        await changes.RecordAsync("meter.created", meter.Id, request.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/meters/{meter.Id}", meter);
    }

    [HttpGet("meters")]
    public async Task<IActionResult> Meters(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var query = db.Meters.AsNoTracking().Where(m => m.BuildingId == buildingId &&
            (m.UnitId == null || db.Units.Any(u => u.Id == m.UnitId && u.DeletedAt == null)));
        if (!await access.IsPropertyEditorAsync(buildingId, ct))
        {
            var units = (await access.ResidentUnitsAsync(ct)).Select(u => u.Id);
            query = query.Where(m => m.UnitId != null && units.Contains(m.UnitId.Value));
        }
        return Ok(await query
            .OrderBy(m => m.SerialNumber).ThenBy(m => m.Id).PageAsync(page, pageSize, ct));
    }

    [HttpPut("meters/{id:guid}")]
    [ProducesResponseType<Meter>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> UpdateMeter(Guid id, MeterUpdateRequest request, CancellationToken ct)
    {
        var meter = await db.Meters.SingleOrDefaultAsync(m => m.Id == id, ct) ?? throw DomainException.NotFound();
        await access.RequireManagerAsync(meter.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBuildingAsync(meter.BuildingId, ct);
        if (request.UnitId is { } unitId) await LeaseRules.LockUnitAsync(db, unitId, ct);
        var utility = request.Utility.Trim().ToLowerInvariant();
        if (request.UnitId is { } unit && !await db.Units.AnyAsync(u => u.Id == unit && u.BuildingId == meter.BuildingId, ct))
            throw DomainException.NotFound();
        if (utility != meter.Utility) await RequireUtilityAsync(utility, ct);
        if ((request.UnitId != meter.UnitId || utility != meter.Utility) && await db.Readings.AnyAsync(r => r.MeterId == id, ct))
            throw DomainException.Conflict("meter_history", "A meter with readings cannot change utility or scope. Retire it and create a replacement.");
        if (request.RetiredOn is { } retired)
        {
            if (retired > access.Today)
                throw DomainException.Unprocessable("future_retirement", "Retirement cannot be future dated.");
            if (await db.Readings.AnyAsync(r => r.MeterId == id && r.Date > retired, ct) ||
                await db.BillingRuns.AnyAsync(r => r.BuildingId == meter.BuildingId && r.Until > retired, ct))
                throw DomainException.Conflict("meter_history", "Retirement cannot precede recorded readings or an issued billing boundary.");
            if (await db.Readings.AnyAsync(r => r.MeterId == id, ct) &&
                !await db.Readings.AnyAsync(r => r.MeterId == id && r.Date == retired, ct))
                throw DomainException.Conflict("final_reading_required", "Record the final reading on the retirement date before retiring this meter.");
        }
        db.Entry(meter).Property(m => m.Version).OriginalValue = request.Version;
        meter.SerialNumber = request.SerialNumber.Trim();
        meter.Utility = utility;
        meter.UnitId = request.UnitId;
        meter.RetiredOn = request.RetiredOn;
        db.Entry(meter).Property(m => m.SerialNumber).IsModified = true;
        await changes.RecordAsync("meter.updated", id, meter.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(meter);
    }

    [HttpPost("meters/{id:guid}/readings")]
    [AuditOperation("meter.reading_recorded", nameof(Meter))]
    [ProducesResponseType<MeterReading>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Read(Guid id, ReadingRequest request, CancellationToken ct)
    {
        var meter = await db.Meters.FindAsync([id], ct) ?? throw DomainException.NotFound();
        await access.RequireMeterReaderAsync(meter, ct, writing: true);
        if (request.Date > access.Today)
            throw DomainException.Unprocessable("future_reading", "Readings cannot be future dated.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBuildingAsync(meter.BuildingId, ct);
        await db.Entry(meter).ReloadAsync(ct);
        if (meter.RetiredOn is { } retired && request.Date > retired)
            throw DomainException.Conflict("meter_retired", "Readings after the meter's retirement date are not allowed.");
        if (await db.BillingRuns.AnyAsync(r => r.BuildingId == meter.BuildingId && r.Until >= request.Date, ct))
            throw DomainException.Conflict("issued_period", "Readings at or before an issued boundary are immutable.");
        var previous = await EffectiveReadings(id).Where(r => r.Date < request.Date)
            .OrderByDescending(r => r.Date).FirstOrDefaultAsync(ct);
        var next = await EffectiveReadings(id).Where(r => r.Date > request.Date)
            .OrderBy(r => r.Date).FirstOrDefaultAsync(ct);
        if (previous?.Value > request.Value || next?.Value < request.Value)
            throw DomainException.Conflict("non_monotonic_reading", "The reading must not decrease across dates.");
        var reading = new MeterReading { MeterId = id, Date = request.Date, Value = request.Value };
        db.Readings.Add(reading);
        await changes.RecordAsync("meter.reading_recorded", reading.Id, meter.BuildingId, ct);
        var actor = await access.AccountAsync(ct);
        await changes.NotifyManagersAsync(meter.BuildingId, $"meter-reading:{reading.Id}",
            "meter.reading_recorded", reading.Id, ct, actor.Id);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/meters/{id}/readings/{reading.Id}", reading);
    }

    [HttpGet("meters/{id:guid}/readings")]
    [ProducesResponseType<Page<ReadingView>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Readings(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var meter = await db.Meters.FindAsync([id], ct) ?? throw DomainException.NotFound();
        await access.RequireMeterReaderAsync(meter, ct);
        return Ok(await EffectiveReadings(id).OrderByDescending(r => r.Date)
            .ThenBy(r => r.Id).PageAsync(page, pageSize, ct));
    }

    [HttpPost("readings/{id:guid}/corrections")]
    [AuditOperation("meter.reading_corrected", nameof(MeterReading))]
    [ProducesResponseType<MeterReadingCorrection>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CorrectReading(Guid id, ReadingCorrectionRequest request, CancellationToken ct)
    {
        var reading = await db.Readings.SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw DomainException.NotFound();
        var meter = await db.Meters.SingleAsync(m => m.Id == reading.MeterId, ct);
        await access.RequireManagerAsync(meter.BuildingId, ct);
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new DomainException(400, "correction_reason_required", "A correction requires a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBuildingAsync(meter.BuildingId, ct);
        if (await db.BillingRuns.AnyAsync(r => r.BuildingId == meter.BuildingId && r.Until >= reading.Date, ct))
            throw DomainException.Conflict("issued_period", "Readings at or before an issued boundary are immutable.");
        var current = await EffectiveReadings(meter.Id).SingleAsync(r => r.Id == id, ct);
        if (current.CorrectionSequence != request.ExpectedSequence)
            throw DomainException.Conflict("concurrent_change", "The reading changed. Reload and retry.");
        var previous = await EffectiveReadings(meter.Id).Where(r => r.Date < reading.Date)
            .OrderByDescending(r => r.Date).FirstOrDefaultAsync(ct);
        var next = await EffectiveReadings(meter.Id).Where(r => r.Date > reading.Date)
            .OrderBy(r => r.Date).FirstOrDefaultAsync(ct);
        if (previous?.Value > request.Value || next?.Value < request.Value)
            throw DomainException.Conflict("non_monotonic_reading", "The reading must not decrease across dates.");
        if (current.Value == request.Value)
            throw DomainException.Conflict("reading_unchanged", "The correction must change the effective reading.");
        var correction = new MeterReadingCorrection
        {
            ReadingId = id,
            Sequence = current.CorrectionSequence + 1,
            PreviousValue = current.Value,
            Value = request.Value,
            Reason = request.Reason.Trim(),
            At = time.GetUtcNow()
        };
        db.ReadingCorrections.Add(correction);
        await changes.RecordAsync("meter.reading_corrected", correction.Id, meter.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/readings/{id}/corrections/{correction.Id}", correction);
    }

    [HttpGet("readings/{id:guid}/corrections")]
    [ProducesResponseType<Page<MeterReadingCorrection>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Corrections(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var reading = await db.Readings.SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw DomainException.NotFound();
        var meter = await db.Meters.SingleAsync(m => m.Id == reading.MeterId, ct);
        await access.RequireManagerAsync(meter.BuildingId, ct);
        return Ok(await db.ReadingCorrections.AsNoTracking().Where(c => c.ReadingId == id)
            .OrderByDescending(c => c.Sequence).PageAsync(page, pageSize, ct));
    }

    private IQueryable<ReadingView> EffectiveReadings(Guid meterId) =>
        db.Readings.AsNoTracking().Where(r => r.MeterId == meterId).Select(r => new ReadingView
        {
            Id = r.Id,
            Version = r.Version,
            MeterId = r.MeterId,
            Date = r.Date,
            Value = db.ReadingCorrections.Where(c => c.ReadingId == r.Id).OrderByDescending(c => c.Sequence)
                .Select(c => (decimal?)c.Value).FirstOrDefault() ?? r.Value,
            OriginalValue = r.Value,
            CorrectionSequence = db.ReadingCorrections.Where(c => c.ReadingId == r.Id).OrderByDescending(c => c.Sequence)
                .Select(c => (int?)c.Sequence).FirstOrDefault() ?? 0
        });

    [HttpPost("tariffs")]
    [ProducesResponseType<Tariff>(StatusCodes.Status201Created)]
    public async Task<IActionResult> AddTariff(TariffRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(request.BuildingId, ct);
        await RequireUtilityAsync(request.Utility, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBuildingAsync(request.BuildingId, ct);
        if (await db.BillingRuns.AnyAsync(r => r.BuildingId == request.BuildingId && r.Until > request.EffectiveFrom, ct))
            throw DomainException.Conflict("issued_period", "Cannot insert a tariff affecting an issued period.");
        var tariff = new Tariff { BuildingId = request.BuildingId, Utility = request.Utility.Trim().ToLowerInvariant(), Rate = request.Rate, EffectiveFrom = request.EffectiveFrom };
        db.Tariffs.Add(tariff);
        await changes.RecordAsync("tariff.created", tariff.Id, tariff.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/tariffs/{tariff.Id}", tariff);
    }

    [HttpGet("tariffs")]
    public async Task<IActionResult> Tariffs(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireBuildingReaderAsync(buildingId, ct);
        return Ok(await db.Tariffs.AsNoTracking().Where(t => t.BuildingId == buildingId)
            .OrderByDescending(t => t.EffectiveFrom).ThenBy(t => t.Id).PageAsync(page, pageSize, ct));
    }

    [HttpPost("billing-runs/preview")]
    public async Task<IActionResult> Preview(BillingRequest request, CancellationToken ct)
    {
        await access.RequireBuildingReaderAsync(request.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await LockBuildingAsync(request.BuildingId, ct);
        var preview = await CalculateAsync(request, ct);
        await tx.CommitAsync(ct);
        return Ok(preview);
    }

    [HttpGet("billing-runs")]
    public async Task<IActionResult> Runs(Guid buildingId, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        await access.RequireBuildingReaderAsync(buildingId, ct);
        return Ok(await db.BillingRuns.AsNoTracking().Where(r => r.BuildingId == buildingId)
            .OrderByDescending(r => r.IssuedAt).ThenBy(r => r.Id).PageAsync(page, pageSize, ct));
    }

    [HttpPost("billing-runs")]
    [AuditOperation("billing_run.issued", nameof(BillingRun))]
    [ProducesResponseType<BillingIssueResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<BillingIssueResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Issue(BillingRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(request.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await LockBuildingAsync(request.BuildingId, ct);
        var existing = await db.BillingRuns.SingleOrDefaultAsync(r => r.BuildingId == request.BuildingId &&
            r.From == request.From && r.Until == request.Until, ct);
        if (existing != null)
        {
            if (existing.SharedCost != request.SharedCost || existing.Allocation != request.Allocation || existing.DueDate != request.DueDate)
                throw DomainException.Conflict("billing_retry_mismatch", "The period was already issued with different inputs.");
            return Ok(new BillingIssueResponse(existing.Id, Replayed: true));
        }
        if (await db.BillingRuns.AnyAsync(r => r.BuildingId == request.BuildingId && r.From < request.Until && r.Until > request.From, ct))
            throw DomainException.Conflict("billing_overlap", "The billing period overlaps an issued period.");
        var preview = await CalculateAsync(request, ct);
        if (request.ExpectedFingerprints is not null &&
            !request.ExpectedFingerprints.SequenceEqual(preview.Select(p => p.Fingerprint)))
            throw DomainException.Conflict("billing_preview_changed", "Charges changed since the preview. Preview again before issuing.");
        var run = new BillingRun
        {
            BuildingId = request.BuildingId,
            From = request.From,
            Until = request.Until,
            SharedCost = request.SharedCost,
            Allocation = request.Allocation,
            DueDate = request.DueDate,
            IssuedAt = time.GetUtcNow()
        };
        db.BillingRuns.Add(run);
        foreach (var item in preview)
        {
            var statement = new Statement { BillingRunId = run.Id, UnitId = item.UnitId, HouseholdId = item.HouseholdId, Total = item.Total };
            db.Statements.Add(statement);
            foreach (var line in item.Lines)
                db.StatementLines.Add(new StatementLine { StatementId = statement.Id, Description = line.Description, Amount = line.Amount });
            await changes.RecordAsync("statement.issued", statement.Id, run.BuildingId, ct);
            var recipients = await (from a in db.Accounts
                                    join m in db.Members on a.PersonId equals m.PersonId
                                    where a.Enabled && m.HouseholdId == item.HouseholdId && m.From <= request.From &&
                                        (m.Until == null || m.Until >= request.Until)
                                    select a.Id).Distinct().ToListAsync(ct);
            foreach (var recipient in recipients) changes.Notify($"statement:{statement.Id}:{recipient}", "statement.issued", statement.Id, recipient);
        }
        await changes.RecordAsync("billing_run.issued", run.Id, run.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/billing-runs/{run.Id}", new BillingIssueResponse(run.Id, Replayed: false));
    }

    [HttpGet("statements")]
    public async Task<IActionResult> Statements(CancellationToken ct, Guid? buildingId = null, int page = 1, int pageSize = 25)
    {
        var query = (await access.StatementsAsync(ct)).AsNoTracking();
        if (buildingId is { } building) query = query.Where(s => db.BillingRuns.Any(r => r.Id == s.BillingRunId && r.BuildingId == building));
        return Ok(await query.OrderBy(s => s.Id).PageAsync(page, pageSize, ct));
    }

    [HttpGet("statements/{id:guid}")]
    public async Task<IActionResult> Statement(Guid id, CancellationToken ct)
    {
        var statement = await (await access.StatementsAsync(ct)).AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct)
            ?? throw DomainException.NotFound();
        return Ok(new
        {
            Statement = statement,
            Lines = await db.StatementLines.AsNoTracking().Where(l => l.StatementId == id).Select(l => new { l.Description, l.Amount }).ToListAsync(ct),
            Paid = await db.Payments.Where(p => p.StatementId == id).SumAsync(p => (decimal?)p.Amount, ct) ?? 0m
        });
    }

    [HttpPost("statements/{id:guid}/simulated-payments")]
    [AuditOperation("payment.simulated", nameof(Statement))]
    [ProducesResponseType<SimulatedPaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<SimulatedPaymentResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Pay(Guid id, PaymentRequest request, CancellationToken ct)
    {
        var statement = await (await access.StatementsAsync(ct)).SingleOrDefaultAsync(s => s.Id == id, ct)
            ?? throw DomainException.NotFound();
        var buildingId = await db.BillingRuns.Where(r => r.Id == statement.BillingRunId).Select(r => r.BuildingId).SingleAsync(ct);
        if (!await access.IsManagerAsync(buildingId, ct) &&
            !await (await access.StatementsAsync(ct, ownOnly: true)).AnyAsync(s => s.Id == id, ct))
            throw DomainException.Forbidden();
        var actor = await access.AccountAsync(ct);
        if (request.Amount != BillingCalculator.Money(request.Amount) || request.IdempotencyKey == Guid.Empty)
            throw new DomainException(400, "invalid_payment", "Use a positive two-decimal amount and a nonempty idempotency key.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Accounts] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {actor.Id}", ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Statements] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id}", ct);
        var existing = await db.Payments.SingleOrDefaultAsync(p => p.ActorId == actor.Id && p.IdempotencyKey == request.IdempotencyKey, ct);
        if (existing != null)
        {
            if (existing.Amount != request.Amount || existing.StatementId != id)
                throw DomainException.Conflict("payment_retry_mismatch", "The idempotency key belongs to a different payment.");
            return Ok(new SimulatedPaymentResponse(existing.Id, Replayed: true, Simulated: true));
        }
        var paid = await db.Payments.Where(p => p.StatementId == id).SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
        if (paid + request.Amount > statement.Total)
            throw DomainException.Conflict("overpayment", "The payment exceeds the outstanding balance.");
        var payment = new SimulatedPayment { StatementId = id, ActorId = actor.Id, Amount = request.Amount, IdempotencyKey = request.IdempotencyKey, At = time.GetUtcNow() };
        db.Payments.Add(payment);
        var run = await db.BillingRuns.SingleAsync(r => r.Id == statement.BillingRunId, ct);
        await changes.RecordAsync("payment.simulated", payment.Id, run.BuildingId, ct);
        changes.Notify($"payment:{payment.Id}", "payment.recorded", id, actor.Id);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/statements/{id}/simulated-payments/{payment.Id}",
            new SimulatedPaymentResponse(payment.Id, Replayed: false, Simulated: true));
    }

    private Task<int> LockBuildingAsync(Guid id, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT [Id] FROM [Buildings] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id}", ct);

    private async Task RequireUtilityAsync(string utility, CancellationToken ct)
    {
        if (!await db.ConfigurationEntries.AnyAsync(c => c.Kind == ConfigurationKind.UtilityType &&
            c.Enabled && c.Name == utility.Trim().ToLowerInvariant(), ct))
            throw new DomainException(400, "invalid_utility", "Choose an enabled utility type from configuration.");
    }

    private async Task<List<StatementPreview>> CalculateAsync(BillingRequest request, CancellationToken ct)
    {
        if (request.Until <= request.From || request.Until > access.Today || request.Until.DayNumber - request.From.DayNumber > 366 ||
            request.DueDate < request.Until ||
            request.SharedCost != BillingCalculator.Money(request.SharedCost) || !Enum.IsDefined(request.Allocation))
            throw new DomainException(400, "invalid_billing_period", "Use a completed period, due date on/after its end, valid allocation and two-decimal shared cost.");
        var units = await db.Units.Where(u => u.BuildingId == request.BuildingId && u.DeletedAt == null && !u.IsCommonSpace).OrderBy(u => u.Id).ToListAsync(ct);
        if (units.Count == 0) throw DomainException.Conflict("no_units", "The building has no residential units.");
        var leases = await db.Leases.Where(l => !l.Cancelled && units.Select(u => u.Id).Contains(l.UnitId) &&
            l.From <= request.From && l.Until >= request.Until).ToListAsync(ct);
        if (units.Any(u => leases.Count(l => l.UnitId == u.Id) != 1))
            throw DomainException.Conflict("partial_occupancy", "Every unit needs exactly one lease covering the entire period. Partial-period billing requires a separately approved policy.");
        var shared = BillingCalculator.Allocate(request.SharedCost,
            units.ToDictionary(u => u.Id, u => request.Allocation == AllocationMethod.Equal ? 1m : u.Area));
        var lines = units.ToDictionary(u => u.Id, u => new List<ChargeLine>
        {
            new("Rent", BillingCalculator.Rent(leases.Single(l => l.UnitId == u.Id).MonthlyRent, request.From, request.Until)),
            new("Shared costs", shared[u.Id])
        });
        var meters = await db.Meters.Where(m => m.BuildingId == request.BuildingId &&
            (m.UnitId == null || db.Units.Any(u => u.Id == m.UnitId && u.DeletedAt == null)) &&
            (m.RetiredOn == null || m.RetiredOn > request.From)).OrderBy(m => m.Id).ToListAsync(ct);
        foreach (var meter in meters)
        {
            if (meter.RetiredOn is { } retired && retired < request.Until)
                throw DomainException.Conflict("meter_retired_in_period", "Split the billing period at the meter's retirement date and supply boundary readings.");
            var readings = await EffectiveReadings(meter.Id).Where(r =>
                r.Date == request.From || r.Date == request.Until).OrderBy(r => r.Date).ToListAsync(ct);
            if (readings.Count != 2)
                throw DomainException.Conflict("missing_readings", "Each meter requires readings on both billing boundaries.");
            var tariffs = await db.Tariffs.Where(t => t.BuildingId == request.BuildingId && t.Utility == meter.Utility &&
                t.EffectiveFrom < request.Until).OrderByDescending(t => t.EffectiveFrom).ToListAsync(ct);
            var tariff = tariffs.FirstOrDefault(t => t.EffectiveFrom <= request.From)
                ?? throw DomainException.Conflict("missing_tariff", "A tariff is required for every metered utility.");
            if (tariffs.Any(t => t.EffectiveFrom > request.From))
                throw DomainException.Conflict("tariff_changed", "Split the period at the tariff change and supply boundary readings.");
            var amount = BillingCalculator.Money((readings[1].Value - readings[0].Value) * tariff.Rate);
            if (meter.UnitId is { } unitId)
            {
                if (!lines.TryGetValue(unitId, out var unitLines))
                    throw DomainException.Conflict("common_space_meter", "Common-space consumption must use a building-level shared meter.");
                unitLines.Add(new ChargeLine(meter.Utility, amount));
            }
            else
            {
                var allocations = BillingCalculator.Allocate(amount,
                    units.ToDictionary(u => u.Id, u => request.Allocation == AllocationMethod.Equal ? 1m : u.Area));
                foreach (var unit in units) lines[unit.Id].Add(new ChargeLine($"Shared {meter.Utility}", allocations[unit.Id]));
            }
        }
        return units.Select(u =>
        {
            var statement = new StatementPreview(u.Id, leases.Single(l => l.UnitId == u.Id).HouseholdId,
                lines[u.Id].Sum(l => l.Amount), lines[u.Id]);
            var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(statement)));
            return statement with { Fingerprint = fingerprint };
        }).ToList();
    }
}

public sealed record MeterRequest(Guid BuildingId, Guid? UnitId, [Required, StringLength(60)] string SerialNumber,
    [Required, StringLength(30)] string Utility);
public sealed record MeterUpdateRequest(Guid? UnitId, [Required, StringLength(60)] string SerialNumber,
    [Required, StringLength(30)] string Utility, DateOnly? RetiredOn,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record ReadingRequest(DateOnly Date, [Range(typeof(decimal), "0", "1000000000")] decimal Value);
public sealed record ReadingCorrectionRequest([Range(typeof(decimal), "0", "1000000000")] decimal Value,
    [Required, StringLength(500)] string Reason, [Range(0, int.MaxValue)] int ExpectedSequence);
public sealed record ReadingView
{
    public required Guid Id { get; init; }
    public required byte[] Version { get; init; }
    public required Guid MeterId { get; init; }
    public required DateOnly Date { get; init; }
    public required decimal Value { get; init; }
    public required decimal OriginalValue { get; init; }
    public required int CorrectionSequence { get; init; }
}
public sealed record TariffRequest(Guid BuildingId, [Required, StringLength(30)] string Utility, DateOnly EffectiveFrom,
    [Range(typeof(decimal), "0", "1000000")] decimal Rate);
public sealed record BillingIssueResponse(Guid Id, bool Replayed);
public sealed record SimulatedPaymentResponse(Guid Id, bool Replayed, bool Simulated);
public sealed record BillingRequest(Guid BuildingId, DateOnly From, DateOnly Until,
    [Range(typeof(decimal), "0", "100000000")] decimal SharedCost, AllocationMethod Allocation, DateOnly DueDate,
    IReadOnlyList<string>? ExpectedFingerprints = null);
public sealed record PaymentRequest(Guid IdempotencyKey, [Range(typeof(decimal), "0.01", "100000000")] decimal Amount);
public sealed record ChargeLine(string Description, decimal Amount);
public sealed record StatementPreview(Guid UnitId, Guid HouseholdId, decimal Total, IReadOnlyList<ChargeLine> Lines,
    string? Fingerprint = null);
