using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Occupancy;

[ApiController, Route("api/v1/leases/{id:guid}/document")]
public sealed class LeaseDocumentsController(OperationsDbContext db, Access access, Changes changes, TimeProvider time) : ControllerBase
{
    [HttpPost, RequestSizeLimit(2_200_000)]
    [AuditOperation("lease.document_added", nameof(Lease))]
    [ProducesResponseType<LeaseDocumentMetadata>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge, "application/problem+json")]
    public async Task<ActionResult<LeaseDocumentMetadata>> Upload(Guid id, IFormFile file, CancellationToken ct)
    {
        var unit = await LeaseUnitAsync(id, ct);
        await access.RequireManagerAsync(unit.BuildingId, ct);
        if (file.Length is < 1 or > LeasePdf.MaxSize) throw LeasePdf.InvalidFile();
        var bytes = new byte[(int)file.Length];
        await using (var stream = file.OpenReadStream())
            await stream.ReadExactlyAsync(bytes, ct);
        if (!LeasePdf.HasExpectedStructure(bytes)) throw LeasePdf.InvalidFile();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, unit.Id, ct);
        if (!await db.Leases.AnyAsync(l => l.Id == id && !l.Cancelled, ct))
            throw DomainException.Conflict("lease_cancelled", "A document cannot be added to a cancelled lease.");
        if (await db.LeaseDocuments.AnyAsync(d => d.LeaseId == id, ct))
            throw DomainException.Conflict("lease_document_exists", "A signed PDF is already attached to this lease.");
        var document = new LeaseDocument
        {
            LeaseId = id,
            UploadedBy = (await access.AccountAsync(ct)).Id,
            UploadedAt = time.GetUtcNow(),
            Content = bytes
        };
        db.LeaseDocuments.Add(document);
        await changes.RecordAsync("lease.document_added", document.Id, unit.BuildingId, ct);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/leases/{id}/document", new LeaseDocumentMetadata(document.Id, false));
    }

    [HttpGet("metadata")]
    [ProducesResponseType<LeaseDocumentMetadata>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<LeaseDocumentMetadata>> Metadata(Guid id, CancellationToken ct)
    {
        var unit = await LeaseUnitAsync(id, ct);
        var readableLease = await access.ReadableLeasesAsync(unit, ct);
        var manager = await access.IsManagerAsync(unit.BuildingId, ct);
        var metadata = await readableLease.Where(l => l.Id == id).Select(l => new
        {
            l.Cancelled,
            DocumentId = db.LeaseDocuments.Where(d => d.LeaseId == l.Id).Select(d => (Guid?)d.Id).SingleOrDefault()
        }).SingleOrDefaultAsync(ct) ?? throw DomainException.NotFound();
        return Ok(new LeaseDocumentMetadata(metadata.DocumentId,
            manager && unit.DeletedAt == null && !metadata.Cancelled && metadata.DocumentId == null));
    }

    [HttpGet]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var readableLease = await ReadableLeaseAsync(id, ct);
        var document = await db.LeaseDocuments.AsNoTracking()
            .SingleOrDefaultAsync(d => readableLease.Any(l => l.Id == d.LeaseId), ct) ?? throw DomainException.NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(document.Content, "application/pdf", $"lease-{document.Id:D}.pdf");
    }

    private async Task<Unit> LeaseUnitAsync(Guid id, CancellationToken ct) =>
        await db.Units.AsNoTracking().SingleOrDefaultAsync(u =>
            db.Leases.Any(l => l.Id == id && l.UnitId == u.Id), ct) ?? throw DomainException.NotFound();

    private async Task<IQueryable<Lease>> ReadableLeaseAsync(Guid id, CancellationToken ct) =>
        (await access.ReadableLeasesAsync(await LeaseUnitAsync(id, ct), ct)).Where(l => l.Id == id);
}

public sealed record LeaseDocumentMetadata(Guid? DocumentId, bool CanUpload);
