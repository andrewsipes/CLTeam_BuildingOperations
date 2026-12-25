using System.ComponentModel.DataAnnotations;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Billing;

[ApiController, Route("api/v1")]
public sealed class BillingController(OperationsDbContext db, Access access, Changes changes, TimeProvider time,
    ISimulatedPaymentProvider paymentProvider) : ControllerBase
{
    [HttpPost("meters")]
    [ProducesResponseType<MeterResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> AddMeter(MeterRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(request.BuildingId, ct);
        await RequireUtilityAsync(request.Utility, ct);
        ValidateMeterDetails(request.UnitOfMeasure, request.InstalledOn, null);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBuildingAsync(request.BuildingId, ct);
        if (request.UnitId is { } unitId) await LeaseRules.LockUnitAsync(db, unitId, ct);
        if (!await db.Buildings.AnyAsync(b => b.Id == request.BuildingId, ct) ||
            request.UnitId is { } unit && !await db.Units.AnyAsync(u => u.Id == unit &&
                u.BuildingId == request.BuildingId && u.DeletedAt == null, ct))
            throw DomainException.NotFound();
        var meter = new Meter
        {
            BuildingId = request.BuildingId,
            UnitId = request.UnitId,
            SerialNumber = request.SerialNumber.Trim(),
            Utility = request.Utility.Trim().ToLowerInvariant(),
            UnitOfMeasure = request.UnitOfMeasure.Trim(),
            InstalledOn = request.InstalledOn
        };
        db.Meters.Add(meter);
        await changes.RecordAsync("meter.created", meter.Id, request.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/meters/{meter.Id}", meter);
    }

    [HttpGet("meters")]
    [ProducesResponseType<Page<MeterResponse>>(StatusCodes.Status200OK)]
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
            .OrderBy(m => m.SerialNumber).ThenBy(m => m.Id)
            .Select(m => new MeterResponse(m.Id, m.Version, m.BuildingId, m.UnitId,
                m.SerialNumber, m.Utility, m.UnitOfMeasure, m.InstalledOn, m.RetiredOn))
            .PageAsync(page, pageSize, ct));
    }

    [HttpPut("meters/{id:guid}")]
    [ProducesResponseType<MeterResponse>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> UpdateMeter(Guid id, MeterUpdateRequest request, CancellationToken ct)
    {
        var meter = await db.Meters.SingleOrDefaultAsync(m => m.Id == id, ct) ?? throw DomainException.NotFound();
        await access.RequireManagerAsync(meter.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBuildingAsync(meter.BuildingId, ct);
        await db.Entry(meter).ReloadAsync(ct);
        if (request.UnitId is { } unitId) await LeaseRules.LockUnitAsync(db, unitId, ct);
        var utility = request.Utility.Trim().ToLowerInvariant();
        if (request.UnitId is { } unit && !await db.Units.AnyAsync(u => u.Id == unit &&
            u.BuildingId == meter.BuildingId && (u.DeletedAt == null || request.UnitId == meter.UnitId), ct))
            throw DomainException.NotFound();
        if ((request.UnitOfMeasure is null) != (request.InstalledOn is null))
            throw new DomainException(400, "incomplete_meter_details", "Supply the installation date and unit of measure together.");
        var measure = request.UnitOfMeasure?.Trim() ?? meter.UnitOfMeasure;
        var installed = request.InstalledOn ?? meter.InstalledOn;
        ValidateMeterDetails(measure, installed, request.RetiredOn);
        if (utility != meter.Utility) await RequireUtilityAsync(utility, ct);
        if ((request.UnitId != meter.UnitId || utility != meter.Utility ||
            meter.UnitOfMeasure is not null && measure != meter.UnitOfMeasure) &&
            await db.Readings.AnyAsync(r => r.MeterId == id, ct))
            throw DomainException.Conflict("meter_history", "A meter with readings cannot change utility, scope or measurement unit. Retire it and create a replacement.");
        if (installed is { } installation && await db.Readings.AnyAsync(r => r.MeterId == id && r.Date < installation, ct))
            throw DomainException.Conflict("meter_history", "Installation cannot follow an existing reading.");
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
        meter.UnitOfMeasure = measure;
        meter.InstalledOn = installed;
        db.Entry(meter).Property(m => m.SerialNumber).IsModified = true;
        await changes.RecordAsync("meter.updated", id, meter.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(meter);
    }

    [HttpPost("meters/{id:guid}/readings"), RequestSizeLimit(2_900_000)]
    [AuditOperation("meter.reading_recorded", nameof(Meter))]
    [ProducesResponseType<MeterReading>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Read(Guid id, ReadingRequest request, CancellationToken ct)
    {
        var meter = await db.Meters.FindAsync([id], ct) ?? throw DomainException.NotFound();
        await access.RequireMeterReaderAsync(meter, ct, writing: true);
        var photoType = request.Photo is null ? null : ReadingPhoto.ContentType(request.Photo);
        if (request.Date > access.Today)
            throw DomainException.Unprocessable("future_reading", "Readings cannot be future dated.");
        var from = request.PeriodFrom!.Value;
        var until = request.PeriodUntil!.Value;
        if (from >= until || until.DayNumber - from.DayNumber > 366 || request.Date <= from || request.Date > until)
            throw DomainException.Unprocessable("invalid_reading_period", "Use a positive period of at most 366 days with a closing reading after its start and on or before its end.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBuildingAsync(meter.BuildingId, ct);
        await db.Entry(meter).ReloadAsync(ct);
        await access.RequireMeterReaderAsync(meter, ct, writing: true);
        if (meter.InstalledOn is { } installed && request.Date < installed)
            throw DomainException.Unprocessable("reading_before_installation", "A reading cannot precede the meter's installation.");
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
        if (await db.Readings.AnyAsync(r => r.MeterId == id &&
            (r.PeriodFrom != null && r.PeriodFrom < until && r.PeriodUntil > from ||
             r.PeriodFrom == null && r.Date > from && r.Date <= until), ct))
            throw DomainException.Conflict("reading_period_exists", "This meter already has a reading for an overlapping billing period.");
        var reading = new MeterReading
        {
            MeterId = id,
            Date = request.Date,
            Value = request.Value,
            PeriodFrom = from,
            PeriodUntil = until,
            Photo = request.Photo,
            PhotoContentType = photoType
        };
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

    [HttpGet("meters/{id:guid}/readings/{readingId:guid}/photo")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "image/png", "image/jpeg")]
    public async Task<IActionResult> ReadingPhotoDownload(Guid id, Guid readingId, CancellationToken ct)
    {
        var meter = await db.Meters.FindAsync([id], ct) ?? throw DomainException.NotFound();
        await access.RequireMeterReaderAsync(meter, ct);
        var reading = await db.Readings.AsNoTracking()
            .Where(r => r.Id == readingId && r.MeterId == id)
            .Select(r => new { r.Photo, r.PhotoContentType }).SingleOrDefaultAsync(ct);
        if (reading?.Photo is null || reading.PhotoContentType is null)
            throw DomainException.NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(reading.Photo, reading.PhotoContentType,
            $"{readingId}.{(reading.PhotoContentType == "image/png" ? "png" : "jpg")}");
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
        MeterReadQueries.EffectiveReadings(db).Where(r => r.MeterId == meterId);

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
    [ProducesResponseType<List<StatementPreview>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Preview(BillingRequest request, CancellationToken ct)
    {
        await access.RequireBuildingReaderAsync(request.BuildingId, ct);
        ValidateExpenses(request);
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
        ValidateExpenses(request);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await LockBuildingAsync(request.BuildingId, ct);
        var existing = await db.BillingRuns.SingleOrDefaultAsync(r => r.BuildingId == request.BuildingId &&
            r.From == request.From && r.Until == request.Until, ct);
        if (existing != null)
        {
            if (existing.InputFingerprint is { } fingerprint
                ? fingerprint != InputFingerprint(request, request.DueDate ?? existing.DueDate)
                : existing.SharedCost != request.SharedCost || existing.Allocation != request.Allocation ||
                    request.DueDate is { } due && existing.DueDate != due || request.Expenses is { Count: > 0 })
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
            SharedCost = request.SharedCost + (request.Expenses?.Sum(e => e.Amount) ?? 0m),
            Allocation = request.Allocation,
            DueDate = preview[0].DueDate,
            InputFingerprint = InputFingerprint(request, preview[0].DueDate),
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
    [ProducesResponseType<Page<StatementSummary>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Statements(CancellationToken ct, Guid? buildingId = null, int page = 1, int pageSize = 25)
    {
        var query = (await access.StatementsAsync(ct)).AsNoTracking();
        if (buildingId is { } building) query = query.Where(s => db.BillingRuns.Any(r => r.Id == s.BillingRunId && r.BuildingId == building));
        return Ok(await query.OrderBy(s => s.Id).Select(s => new StatementSummary(
            s.Id, s.Version, s.BillingRunId, s.UnitId, s.HouseholdId, s.Total, s.Overdue,
            db.StatementAdjustments.Where(a => a.StatementId == s.Id).Sum(a => (decimal?)a.Amount) ?? 0m,
            db.BillingRuns.Where(r => r.Id == s.BillingRunId).Select(r => r.IssuedAt).Single(),
            s.Total + (db.StatementAdjustments.Where(a => a.StatementId == s.Id).Sum(a => (decimal?)a.Amount) ?? 0m)
                - (db.Payments.Where(p => p.StatementId == s.Id).Sum(p => (decimal?)p.Amount) ?? 0m)))
            .PageAsync(page, pageSize, ct));
    }

    [HttpGet("statements/{id:guid}")]
    [ProducesResponseType<StatementDetail>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Statement(Guid id, CancellationToken ct)
    {
        var statement = await (await access.StatementsAsync(ct)).AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct)
            ?? throw DomainException.NotFound();
        var adjustments = await db.StatementAdjustments.AsNoTracking().Where(a => a.StatementId == id)
            .OrderBy(a => a.At).ThenBy(a => a.Id).ToListAsync(ct);
        var payments = await db.Payments.AsNoTracking().Where(p => p.StatementId == id)
            .OrderBy(p => p.At).ThenBy(p => p.Id)
            .Select(p => new PaymentView(p.Id, p.Amount, p.PaymentDate, p.Method, p.Reference, p.At)).ToListAsync(ct);
        var paid = payments.Sum(p => p.Amount);
        var adjustedTotal = statement.Total + adjustments.Sum(a => a.Amount);
        var run = await db.BillingRuns.Where(r => r.Id == statement.BillingRunId)
            .Select(r => new { r.IssuedAt, r.DueDate }).SingleAsync(ct);
        return Ok(new StatementDetail(new StatementSummary(statement.Id, statement.Version, statement.BillingRunId,
            statement.UnitId, statement.HouseholdId, statement.Total, statement.Overdue, adjustments.Sum(a => a.Amount),
            run.IssuedAt, adjustedTotal - paid),
            await db.StatementLines.AsNoTracking().Where(l => l.StatementId == id)
                .OrderBy(l => l.Id).Select(l => new ChargeLine(l.Description, l.Amount)).ToListAsync(ct),
            paid, adjustments.Select(a => new AdjustmentView(a.Id, a.Amount, a.Reason, a.At)).ToArray(), adjustedTotal, adjustedTotal - paid,
            run.DueDate, payments));
    }

    [HttpGet("buildings/{id:guid}/billing-settings")]
    [ProducesResponseType<BillingSettings>(StatusCodes.Status200OK)]
    public async Task<IActionResult> BillingSettings(Guid id, CancellationToken ct)
    {
        await access.RequireBuildingReaderAsync(id, ct);
        var building = await db.Buildings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == id, ct) ?? throw DomainException.NotFound();
        return Ok(new BillingSettings(building.PaymentDueDays, building.Version));
    }

    [HttpPut("buildings/{id:guid}/billing-settings")]
    [ProducesResponseType<BillingSettings>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateBillingSettings(Guid id, BillingSettingsRequest request, CancellationToken ct)
    {
        await access.RequireManagerAsync(id, ct);
        ValidateDueDays(request.DueDays);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBuildingAsync(id, ct);
        var building = await db.Buildings.SingleOrDefaultAsync(b => b.Id == id, ct) ?? throw DomainException.NotFound();
        db.Entry(building).Property(b => b.Version).OriginalValue = request.Version;
        building.PaymentDueDays = request.DueDays;
        db.Entry(building).Property(b => b.PaymentDueDays).IsModified = true;
        await changes.RecordAsync("building.billing_settings_updated", id, id, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(new BillingSettings(building.PaymentDueDays, building.Version));
    }

    [HttpPost("statements/{id:guid}/adjustments")]
    [AuditOperation("statement.adjusted", nameof(StatementAdjustment))]
    [ProducesResponseType<AdjustmentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<AdjustmentResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Adjust(Guid id, AdjustmentRequest request, CancellationToken ct)
    {
        var statement = await (await access.StatementsAsync(ct)).AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct)
            ?? throw DomainException.NotFound();
        var building = await db.BillingRuns.Where(r => r.Id == statement.BillingRunId).Select(r => r.BuildingId).SingleAsync(ct);
        await access.RequireManagerAsync(building, ct);
        if (request.Amount == 0 || request.Amount != BillingCalculator.Money(request.Amount) || request.IdempotencyKey == Guid.Empty)
            throw new DomainException(400, "invalid_adjustment", "Use a nonzero two-decimal amount and a nonempty retry key.");
        var actor = await access.AccountAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Accounts] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {actor.Id}", ct);
        await BillingLocks.LockStatementAsync(db, id, ct);
        var existing = await db.StatementAdjustments.SingleOrDefaultAsync(a => a.ActorId == actor.Id && a.IdempotencyKey == request.IdempotencyKey, ct);
        if (existing is not null)
        {
            if (existing.StatementId != id || existing.Amount != request.Amount || existing.Reason != request.Reason.Trim())
                throw DomainException.Conflict("adjustment_retry_mismatch", "The retry key belongs to a different adjustment.");
            return Ok(new AdjustmentResponse(existing.Id, true));
        }
        var adjusted = statement.Total + await BillingBalances.AdjustmentsAsync(db, id, ct);
        if (adjusted + request.Amount < 0)
            throw DomainException.Conflict("excess_credit", "A credit cannot exceed the adjusted statement charges.");
        var adjustment = new StatementAdjustment
        {
            StatementId = id,
            ActorId = actor.Id,
            IdempotencyKey = request.IdempotencyKey,
            Amount = request.Amount,
            Reason = request.Reason.Trim(),
            At = time.GetUtcNow()
        };
        db.StatementAdjustments.Add(adjustment);
        await changes.RecordAsync("statement.adjusted", adjustment.Id, building, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/statements/{id}/adjustments/{adjustment.Id}", new AdjustmentResponse(adjustment.Id, false));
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
        var manager = await access.IsManagerAsync(buildingId, ct);
        if (!manager &&
            !await (await access.StatementsAsync(ct, ownOnly: true)).AnyAsync(s => s.Id == id, ct))
            throw DomainException.Forbidden();
        var actor = await access.AccountAsync(ct);
        if (request.Amount != BillingCalculator.Money(request.Amount) || request.IdempotencyKey == Guid.Empty)
            throw new DomainException(400, "invalid_payment", "Use a positive two-decimal amount and a nonempty idempotency key.");
        if (manager && (request.PaymentDate is null || string.IsNullOrWhiteSpace(request.Method) || string.IsNullOrWhiteSpace(request.Reference)))
            throw new DomainException(400, "payment_details_required", "Managers must supply payment date, method and reference.");
        if (!manager && (request.PaymentDate is not null || request.Method is not null || request.Reference is not null))
            throw new DomainException(400, "provider_details_managed", "The simulated provider supplies resident payment details.");
        if (request.PaymentDate > access.Today)
            throw DomainException.Unprocessable("future_payment", "A recorded payment cannot be future dated.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Accounts] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {actor.Id}", ct);
        await BillingLocks.LockStatementAsync(db, id, ct);
        var existing = await db.Payments.SingleOrDefaultAsync(p => p.ActorId == actor.Id && p.IdempotencyKey == request.IdempotencyKey, ct);
        if (existing != null)
        {
            if (existing.Amount != request.Amount || existing.StatementId != id ||
                manager && (existing.PaymentDate != request.PaymentDate || existing.Method != request.Method!.Trim() ||
                    existing.Reference != request.Reference!.Trim()))
                throw DomainException.Conflict("payment_retry_mismatch", "The idempotency key belongs to a different payment.");
            return Ok(new SimulatedPaymentResponse(existing.Id, Replayed: true, Simulated: true));
        }
        var paid = await db.Payments.Where(p => p.StatementId == id).SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
        if (paid + request.Amount > statement.Total + await BillingBalances.AdjustmentsAsync(db, id, ct))
            throw DomainException.Conflict("overpayment", "The payment exceeds the outstanding balance.");
        var receipt = manager
            ? new SimulatedPaymentReceipt(request.PaymentDate!.Value, request.Method!.Trim(), request.Reference!.Trim())
            : paymentProvider.Create(request.IdempotencyKey);
        var payment = new SimulatedPayment
        {
            StatementId = id,
            ActorId = actor.Id,
            Amount = request.Amount,
            IdempotencyKey = request.IdempotencyKey,
            At = time.GetUtcNow(),
            PaymentDate = receipt.Date,
            Method = receipt.Method,
            Reference = receipt.Reference
        };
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

    private void ValidateMeterDetails(string? measure, DateOnly? installed, DateOnly? retired)
    {
        if (measure is null && installed is null) return;
        if (string.IsNullOrWhiteSpace(measure) || installed is null)
            throw new DomainException(400, "incomplete_meter_details", "Supply a nonblank unit of measure and installation date.");
        if (installed > access.Today)
            throw DomainException.Unprocessable("future_installation", "Installation cannot be future dated.");
        if (retired is { } retirement && installed > retirement)
            throw DomainException.Unprocessable("invalid_meter_dates", "Installation cannot follow retirement.");
    }

    private async Task RequireUtilityAsync(string utility, CancellationToken ct)
    {
        if (!await db.ConfigurationEntries.AnyAsync(c => c.Kind == ConfigurationKind.UtilityType &&
            c.Enabled && c.Name == utility.Trim().ToLowerInvariant(), ct))
            throw new DomainException(400, "invalid_utility", "Choose an enabled utility type from configuration.");
    }

    private async Task<List<StatementPreview>> CalculateAsync(BillingRequest request, CancellationToken ct)
    {
        var dueDays = await db.Buildings.Where(b => b.Id == request.BuildingId).Select(b => b.PaymentDueDays).SingleAsync(ct);
        var dueDate = request.DueDate ?? ResolveDueDate(dueDays);
        if (request.Until <= request.From || request.Until > access.Today || request.Until.DayNumber - request.From.DayNumber > 366 ||
            dueDate < request.Until || request.Expenses is { Count: > 100 } ||
            request.SharedCost != BillingCalculator.Money(request.SharedCost) || !Enum.IsDefined(request.Allocation) ||
            request.Expenses?.Any(e => e.Amount != BillingCalculator.Money(e.Amount)) == true ||
            request.SharedCost + (request.Expenses?.Sum(e => e.Amount) ?? 0m) > 100000000m)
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
        foreach (var expense in request.Expenses ?? [])
        {
            var allocation = BillingCalculator.Allocate(expense.Amount,
                units.ToDictionary(u => u.Id, u => request.Allocation == AllocationMethod.Equal ? 1m : u.Area));
            foreach (var unit in units) lines[unit.Id].Add(new ChargeLine($"Shared {expense.Name.Trim()}", allocation[unit.Id]));
        }
        var meters = await db.Meters.Where(m => m.BuildingId == request.BuildingId &&
            (m.UnitId == null || db.Units.Any(u => u.Id == m.UnitId && u.DeletedAt == null)) &&
            (m.InstalledOn == null || m.InstalledOn < request.Until) &&
            (m.RetiredOn == null || m.RetiredOn > request.From)).OrderBy(m => m.Id).ToListAsync(ct);
        foreach (var meter in meters)
        {
            if (meter.InstalledOn is { } installed && installed > request.From)
                throw DomainException.Conflict("meter_installed_in_period", "Split the billing period at the meter's installation date and supply boundary readings.");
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
            var household = leases.Single(l => l.UnitId == u.Id).HouseholdId;
            var total = lines[u.Id].Sum(l => l.Amount);
            var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { u.Id, HouseholdId = household, Total = total, Lines = lines[u.Id], DueDate = dueDate })));
            return new StatementPreview(u.Id, household, total, lines[u.Id], fingerprint, dueDate);
        }).ToList();
    }

    private DateOnly ResolveDueDate(int days)
    {
        ValidateDueDays(days);
        return access.Today.AddDays(days);
    }

    private static void ValidateExpenses(BillingRequest request)
    {
        if (request.Expenses is { Count: > 100 } ||
            request.Expenses?.Any(e => e is null || string.IsNullOrWhiteSpace(e.Name)) == true)
            throw new DomainException(400, "invalid_expenses", "Supply at most 100 named expenses.");
    }

    private void ValidateDueDays(int days)
    {
        if (days < 0 || (long)access.Today.DayNumber + days > DateOnly.MaxValue.DayNumber)
            throw DomainException.Unprocessable("invalid_due_days", "The configured payment interval must produce a valid calendar date.");
    }

    private static string InputFingerprint(BillingRequest request, DateOnly dueDate) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                request.SharedCost,
                request.Allocation,
                DueDate = dueDate,
                Expenses = (request.Expenses ?? []).Select(e => new { Name = e.Name.Trim(), e.Amount }).ToArray()
            })));
}

public sealed record MeterResponse(Guid Id, byte[] Version, Guid BuildingId, Guid? UnitId,
    [property: MaxLength(60)] string SerialNumber, [property: MaxLength(30)] string Utility,
    [property: MaxLength(20)] string? UnitOfMeasure, DateOnly? InstalledOn, DateOnly? RetiredOn);
public sealed record MeterRequest(Guid BuildingId, Guid? UnitId, [Required, StringLength(60)] string SerialNumber,
    [Required, StringLength(30)] string Utility, [Required, StringLength(20)] string UnitOfMeasure,
    [Required] DateOnly? InstalledOn);
public sealed record MeterUpdateRequest(Guid? UnitId, [Required, StringLength(60)] string SerialNumber,
    [Required, StringLength(30)] string Utility, DateOnly? RetiredOn,
    [Required, MinLength(8), MaxLength(8)] byte[] Version,
    [StringLength(20)] string? UnitOfMeasure = null, DateOnly? InstalledOn = null);
public sealed record ReadingRequest(DateOnly Date, [Range(typeof(decimal), "0", "1000000000")] decimal Value,
    [Required] DateOnly? PeriodFrom, [Required] DateOnly? PeriodUntil,
    [MaxLength(2_097_152)] byte[]? Photo = null);
public sealed record ReadingCorrectionRequest([Range(typeof(decimal), "0", "1000000000")] decimal Value,
    [Required, StringLength(500)] string Reason, [Range(0, int.MaxValue)] int ExpectedSequence);
public sealed record ReadingView
{
    public required Guid Id { get; init; }
    public required byte[] Version { get; init; }
    public required Guid MeterId { get; init; }
    public required DateOnly Date { get; init; }
    public DateOnly? PeriodFrom { get; init; }
    public DateOnly? PeriodUntil { get; init; }
    public string? PhotoContentType { get; init; }
    public required decimal Value { get; init; }
    public required decimal OriginalValue { get; init; }
    public required int CorrectionSequence { get; init; }
}
public sealed record TariffRequest(Guid BuildingId, [Required, StringLength(30)] string Utility, DateOnly EffectiveFrom,
    [Range(typeof(decimal), "0", "1000000")] decimal Rate);
public sealed record BillingIssueResponse(Guid Id, bool Replayed);
public sealed record SimulatedPaymentResponse(Guid Id, bool Replayed, bool Simulated);
public sealed record BillingRequest(Guid BuildingId, DateOnly From, DateOnly Until,
    [Range(typeof(decimal), "0", "100000000")] decimal SharedCost, AllocationMethod Allocation, DateOnly? DueDate = null,
    IReadOnlyList<string>? ExpectedFingerprints = null, IReadOnlyList<CommonExpenseInput>? Expenses = null);
public sealed record CommonExpenseInput([Required, StringLength(120)] string Name,
    [Range(typeof(decimal), "0", "100000000")] decimal Amount);
public sealed record BillingSettings(int DueDays, byte[] Version);
public sealed record BillingSettingsRequest([Range(0, int.MaxValue)] int DueDays, [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record AdjustmentRequest(Guid IdempotencyKey, [Range(typeof(decimal), "-100000000", "100000000")] decimal Amount,
    [Required, StringLength(500)] string Reason);
public sealed record AdjustmentResponse(Guid Id, bool Replayed);
public sealed record StatementSummary(Guid Id, byte[] Version, Guid BillingRunId, Guid UnitId, Guid HouseholdId,
    decimal Total, bool Overdue, decimal AdjustmentTotal, DateTimeOffset IssuedAt, decimal Balance);
public sealed record AdjustmentView(Guid Id, decimal Amount, [property: MaxLength(500)] string Reason, DateTimeOffset At);
public sealed record StatementDetail(StatementSummary Statement, IReadOnlyList<ChargeLine> Lines, decimal Paid,
    IReadOnlyList<AdjustmentView> Adjustments, decimal AdjustedTotal, decimal Balance, DateOnly DueDate, IReadOnlyList<PaymentView> Payments);
public sealed record PaymentView(Guid Id, decimal Amount, DateOnly? PaymentDate, [property: MaxLength(30)] string? Method,
    [property: MaxLength(120)] string? Reference, DateTimeOffset At);
public sealed record PaymentRequest(Guid IdempotencyKey, [Range(typeof(decimal), "0.01", "100000000")] decimal Amount,
    DateOnly? PaymentDate = null, [StringLength(30)] string? Method = null, [StringLength(120)] string? Reference = null);
public sealed record ChargeLine([property: MaxLength(160)] string Description, decimal Amount);
public sealed record StatementPreview(Guid UnitId, Guid HouseholdId, decimal Total, IReadOnlyList<ChargeLine> Lines,
    [property: MaxLength(64)] string Fingerprint, DateOnly DueDate);
