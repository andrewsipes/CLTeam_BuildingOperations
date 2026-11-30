using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Maintenance;

[ApiController, Route("api/v1/work-orders")]
public sealed class WorkOrdersController(OperationsDbContext db, Access access, Changes changes, TimeProvider time)
    : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct, Guid? buildingId = null, WorkStatus? status = null,
        string? search = null, string sort = "newest", int page = 1, int pageSize = 25)
    {
        var query = (await access.WorkOrdersAsync(ct)).AsNoTracking();
        if (buildingId is { } building) query = query.Where(w => w.BuildingId == building);
        if (status is { } state) query = query.Where(w => w.Status == state);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(w => w.Title.Contains(search));
        query = sort switch
        {
            "newest" => query.OrderByDescending(w => w.CreatedAt).ThenBy(w => w.Id),
            "due" => query.OrderBy(w => w.DueAt).ThenBy(w => w.Id),
            _ => throw new DomainException(400, "invalid_sort", "sort must be newest or due.")
        };
        return Ok(await query.PageAsync(page, pageSize, ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        return Ok(new
        {
            WorkOrder = work,
            History = await db.History.AsNoTracking().Where(h => h.WorkOrderId == id).OrderBy(h => h.At)
                .Select(h => new { h.Status, h.At }).ToListAsync(ct),
            Comments = await db.Comments.AsNoTracking().Where(c => c.WorkOrderId == id).OrderBy(c => c.At)
                .Select(c => new { c.Id, c.Text, c.At }).ToListAsync(ct),
            Attachments = await db.Attachments.Where(a => a.WorkOrderId == id)
                .Select(a => new { a.Id, a.ContentType }).ToListAsync(ct)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateWorkOrder request, CancellationToken ct)
    {
        var user = await access.AccountAsync(ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == request.UnitId, ct) ?? throw DomainException.NotFound();
        if (!await access.IsManagerAsync(unit.BuildingId, ct))
        {
            var own = await access.ResidentUnitsAsync(ct);
            if (unit.IsCommonSpace)
            {
                if (!await own.AnyAsync(u => u.BuildingId == unit.BuildingId, ct)) throw DomainException.Forbidden();
            }
            else if (!await own.AnyAsync(u => u.Id == unit.Id, ct)) throw DomainException.Forbidden();
        }
        var policy = await db.SlaPolicies.SingleAsync(p => p.Priority == Priority.Normal, ct);
        var work = new WorkOrder
        {
            UnitId = unit.Id,
            BuildingId = unit.BuildingId,
            ReportedBy = user.Id,
            Title = request.Title.Trim(),
            Description = request.Description.Trim(),
            CreatedAt = time.GetUtcNow(),
            DueAt = time.GetUtcNow().AddHours(policy.Hours)
        };
        db.WorkOrders.Add(work);
        db.History.Add(new StatusHistory { WorkOrderId = work.Id, Status = work.Status, ActorId = user.Id, At = work.CreatedAt });
        await changes.RecordAsync("work_order.created", work.Id, unit.BuildingId, ct);
        await changes.NotifyManagersAsync(unit.BuildingId, $"submitted:{work.Id}", "work_order.submitted", work.Id, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/work-orders/{work.Id}", work);
    }

    [HttpPost("{id:guid}/transitions")]
    public async Task<IActionResult> Transition(Guid id, TransitionRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        var user = await access.AccountAsync(ct);
        var manager = await access.IsManagerAsync(work.BuildingId, ct);
        var staff = await access.IsStaffAsync(work, ct);
        var residentClosing = work.ReportedBy == user.Id && request.Status == WorkStatus.Closed;
        if (!manager && !(staff && request.Status is WorkStatus.InProgress or WorkStatus.Resolved) && !residentClosing)
            throw DomainException.Forbidden();
        if (!WorkOrderRules.CanTransition(work.Status, request.Status))
            throw DomainException.Conflict("invalid_transition", $"Cannot move from {work.Status} to {request.Status}.");
        if (request.Status == WorkStatus.Assigned && work.TechnicianId == null)
            throw DomainException.Conflict("technician_required", "Assign a technician before entering Assigned.");
        db.Entry(work).Property(w => w.Version).OriginalValue = request.Version;
        var now = time.GetUtcNow();
        work.Status = request.Status;
        work.ResolvedAt = request.Status == WorkStatus.Resolved ? now : null;
        work.AutoCloseAt = request.Status == WorkStatus.Resolved
            ? now.AddHours((await db.SlaPolicies.SingleAsync(p => p.Priority == work.Priority, ct)).AutoCloseHours) : null;
        db.History.Add(new StatusHistory { WorkOrderId = id, Status = work.Status, ActorId = user.Id, At = now });
        await changes.RecordAsync("work_order.transitioned", id, work.BuildingId, ct);
        changes.Notify($"transition:{Guid.NewGuid()}:{user.Id}", "work_order.updated", id, work.ReportedBy);
        await changes.SaveAsync(ct);
        return Ok(work);
    }

    [HttpPut("{id:guid}/assignment")]
    public async Task<IActionResult> Assign(Guid id, AssignmentRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        await access.RequireManagerAsync(work.BuildingId, ct);
        if (work.Status is not (WorkStatus.Triaged or WorkStatus.Assigned))
            throw DomainException.Conflict("invalid_assignment", "Only triaged or assigned work orders can be assigned.");
        if (!await db.Accounts.AnyAsync(a => a.Id == request.TechnicianId && a.Enabled, ct) ||
            !await db.Roles.AnyAsync(r => r.UserAccountId == request.TechnicianId &&
                r.BuildingId == work.BuildingId && r.Role == Role.Technician, ct))
            throw new DomainException(400, "invalid_technician", "Choose an enabled technician assigned to this building.");
        db.Entry(work).Property(w => w.Version).OriginalValue = request.Version;
        work.TechnicianId = request.TechnicianId;
        await changes.RecordAsync("work_order.assigned", id, work.BuildingId, ct);
        changes.Notify($"assignment:{Guid.NewGuid()}", "work_order.assigned", id, request.TechnicianId);
        await changes.SaveAsync(ct);
        return Ok(work);
    }

    [HttpPut("{id:guid}/priority")]
    public async Task<IActionResult> SetPriority(Guid id, PriorityRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        await access.RequireManagerAsync(work.BuildingId, ct);
        if (!Enum.IsDefined(request.Priority)) throw new DomainException(400, "invalid_priority", "Unknown priority.");
        if (work.Status is WorkStatus.Closed or WorkStatus.Cancelled or WorkStatus.Resolved)
            throw DomainException.Conflict("terminal_work_order", "Cannot change priority after resolution or cancellation.");
        db.Entry(work).Property(w => w.Version).OriginalValue = request.Version;
        var policy = await db.SlaPolicies.SingleAsync(p => p.Priority == request.Priority, ct);
        work.Priority = request.Priority;
        work.DueAt = work.CreatedAt.AddHours(policy.Hours);
        work.SlaBreached = false;
        await changes.RecordAsync("work_order.priority_changed", id, work.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(work);
    }

    [HttpPost("{id:guid}/comments")]
    public async Task<IActionResult> Comment(Guid id, TextRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        var user = await access.AccountAsync(ct);
        var comment = new WorkComment { WorkOrderId = id, AuthorId = user.Id, Text = request.Text.Trim(), At = time.GetUtcNow() };
        db.Comments.Add(comment);
        await changes.RecordAsync("work_order.commented", id, work.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(new { comment.Id, comment.Text, comment.At });
    }

    [HttpGet("{id:guid}/internal-notes")]
    public async Task<IActionResult> Notes(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var work = await VisibleAsync(id, ct);
        if (!await access.IsStaffAsync(work, ct)) throw DomainException.Forbidden();
        return Ok(await db.Notes.AsNoTracking().Where(n => n.WorkOrderId == id).OrderBy(n => n.At).ThenBy(n => n.Id)
            .Select(n => new { n.Id, n.Text, n.At }).PageAsync(page, pageSize, ct));
    }

    [HttpPost("{id:guid}/internal-notes")]
    public async Task<IActionResult> AddNote(Guid id, TextRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        if (!await access.IsStaffAsync(work, ct)) throw DomainException.Forbidden();
        var note = new InternalNote { WorkOrderId = id, AuthorId = (await access.AccountAsync(ct)).Id, Text = request.Text.Trim(), At = time.GetUtcNow() };
        db.Notes.Add(note);
        await changes.RecordAsync("work_order.internal_note_added", id, work.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(new { note.Id, note.Text, note.At });
    }

    [HttpPost("{id:guid}/attachments"), RequestSizeLimit(2_200_000)]
    public async Task<IActionResult> Upload(Guid id, IFormFile file, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        if (file.Length is < 1 or > 2_097_152)
            throw new DomainException(400, "invalid_file", "Upload a PNG or JPEG up to 2 MiB.");
        await using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        var png = bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var jpg = bytes.AsSpan().StartsWith(new byte[] { 255, 216, 255 });
        if (!png && !jpg) throw new DomainException(400, "invalid_file", "Only PNG and JPEG signatures are accepted.");
        var attachment = new Attachment
        {
            WorkOrderId = id,
            UploadedBy = (await access.AccountAsync(ct)).Id,
            ContentType = png ? "image/png" : "image/jpeg",
            Content = bytes
        };
        db.Attachments.Add(attachment);
        await changes.RecordAsync("work_order.attachment_added", attachment.Id, work.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(new { attachment.Id, attachment.ContentType });
    }

    [HttpGet("{id:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> Download(Guid id, Guid attachmentId, CancellationToken ct)
    {
        await VisibleAsync(id, ct);
        var file = await db.Attachments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == attachmentId && a.WorkOrderId == id, ct)
            ?? throw DomainException.NotFound();
        return File(file.Content, file.ContentType, $"{file.Id}.{(file.ContentType == "image/png" ? "png" : "jpg")}");
    }

    private async Task<WorkOrder> VisibleAsync(Guid id, CancellationToken ct)
        => await (await access.WorkOrdersAsync(ct)).SingleOrDefaultAsync(w => w.Id == id, ct)
            ?? throw DomainException.NotFound();
}

public sealed record CreateWorkOrder(Guid UnitId, [Required, StringLength(160)] string Title,
    [Required, StringLength(4000)] string Description);
public sealed record TransitionRequest(WorkStatus Status, [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record AssignmentRequest(Guid TechnicianId, [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record PriorityRequest(Priority Priority, [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record TextRequest([Required, StringLength(4000)] string Text);
