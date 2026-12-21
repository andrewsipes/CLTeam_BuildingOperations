using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Maintenance;

public sealed record WorkTechnician(Guid Id, string DisplayName);
public sealed record WorkHistoryEntry(WorkStatus Status, DateTimeOffset At, string? ActorName);
public sealed record WorkCommentEntry(Guid Id, string Text, DateTimeOffset At, string? AuthorName);
public sealed record WorkAttachmentEntry(Guid Id, string ContentType);
public sealed record WorkOrderSnapshot(
    Guid Id, byte[] Version, Guid BuildingId, Guid UnitId, Guid ReportedBy,
    Guid? TechnicianId, Guid? CategoryId, string Title, string Description,
    WorkStatus Status, Priority Priority, DateTimeOffset CreatedAt, DateTimeOffset DueAt,
    DateTimeOffset? ResolvedAt, DateTimeOffset? AutoCloseAt, bool SlaBreached);
public sealed record WorkOrderDetail(
    WorkOrderSnapshot WorkOrder, bool UnitArchived, WorkTechnician? AssignedTechnician,
    bool CanReopen, DateTimeOffset? ReopenUntil, List<WorkHistoryEntry> History,
    List<WorkCommentEntry> Comments, List<WorkAttachmentEntry> Attachments);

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
            "oldest" => query.OrderBy(w => w.CreatedAt).ThenBy(w => w.Id),
            "due" => query.OrderBy(w => w.DueAt).ThenBy(w => w.Id),
            _ => throw new DomainException(400, "invalid_sort", "sort must be newest, oldest, or due.")
        };
        return Ok(await query.PageAsync(page, pageSize, ct));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<WorkOrderDetail>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        var unitArchived = await db.Units.AnyAsync(u => u.Id == work.UnitId && u.DeletedAt != null, ct);
        return Ok(new WorkOrderDetail(
            new WorkOrderSnapshot(work.Id, work.Version, work.BuildingId, work.UnitId,
                work.ReportedBy, work.TechnicianId, work.CategoryId, work.Title, work.Description,
                work.Status, work.Priority, work.CreatedAt, work.DueAt, work.ResolvedAt,
                work.AutoCloseAt, work.SlaBreached),
            unitArchived,
            await (from account in db.Accounts.AsNoTracking()
                   join person in db.People on account.PersonId equals person.Id
                   where account.Id == work.TechnicianId
                   select new WorkTechnician(account.Id, person.DisplayName)).FirstOrDefaultAsync(ct),
            !unitArchived && await access.IsOwnRequestAsync(work, ct) && WorkOrderRules.CanReopen(work, time.GetUtcNow()),
            work.Status == WorkStatus.Resolved ? work.ResolvedAt?.Add(WorkOrderRules.ReopenWindow) : null,
            await db.History.AsNoTracking().Where(h => h.WorkOrderId == id).OrderBy(h => h.At)
                .Select(h => new WorkHistoryEntry(h.Status, h.At,
                    h.ActorId == null ? "System" : db.Accounts.Where(a => a.Id == h.ActorId)
                        .Join(db.People, a => a.PersonId, p => p.Id, (a, p) => p.DisplayName).FirstOrDefault())).ToListAsync(ct),
            await db.Comments.AsNoTracking().Where(c => c.WorkOrderId == id).OrderBy(c => c.At)
                .Select(c => new WorkCommentEntry(c.Id, c.Text, c.At,
                    db.Accounts.Where(a => a.Id == c.AuthorId)
                        .Join(db.People, a => a.PersonId, p => p.Id, (a, p) => p.DisplayName).FirstOrDefault())).ToListAsync(ct),
            await db.Attachments.Where(a => a.WorkOrderId == id)
                .Select(a => new WorkAttachmentEntry(a.Id, a.ContentType)).ToListAsync(ct)
        ));
    }

    [HttpPost]
    [ProducesResponseType<WorkOrder>(StatusCodes.Status201Created)]
    [AuditOperation("work_order.created", nameof(WorkOrder))]
    public async Task<IActionResult> Create(CreateWorkOrder request, CancellationToken ct)
    {
        var user = await access.AccountAsync(ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == request.UnitId, ct) ?? throw DomainException.NotFound();
        if (!await access.IsPropertyEditorAsync(unit.BuildingId, ct))
        {
            var own = await access.ResidentUnitsAsync(ct);
            if (unit.IsCommonSpace)
            {
                if (!await own.AnyAsync(u => u.BuildingId == unit.BuildingId, ct)) throw DomainException.Forbidden();
            }
            else if (!await own.AnyAsync(u => u.Id == unit.Id, ct)) throw DomainException.Forbidden();
        }
        var reporter = user.Id;
        if (request.ReportedBy is { } reportedBy && reportedBy != user.Id)
        {
            await access.RequireManagerAsync(unit.BuildingId, ct);
            if (!await db.Accounts.AnyAsync(a => a.Id == reportedBy && a.Enabled &&
                db.Roles.Any(r => r.UserAccountId == a.Id && r.Role == Role.Resident && r.BuildingId == unit.BuildingId) &&
                db.Members.Any(m => m.PersonId == a.PersonId && m.From <= access.Today &&
                    (m.Until == null || m.Until > access.Today) &&
                    db.Leases.Any(l => l.HouseholdId == m.HouseholdId && !l.Cancelled &&
                        l.From <= access.Today && l.Until > access.Today &&
                        db.Units.Any(u => u.Id == l.UnitId && u.BuildingId == unit.BuildingId &&
                            (unit.IsCommonSpace || u.Id == unit.Id)))), ct))
                throw new DomainException(400, "invalid_resident", "Choose a current resident of the requested unit or building.");
            reporter = reportedBy;
        }
        if (request.CategoryId is { } category && !await db.ConfigurationEntries.AnyAsync(c =>
            c.Id == category && c.Kind == ConfigurationKind.Category && c.Enabled, ct))
            throw new DomainException(400, "invalid_category", "Choose an enabled maintenance category.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, unit.Id, ct);
        var policy = await db.SlaPolicies.SingleAsync(p => p.Priority == Priority.Normal, ct);
        var work = new WorkOrder
        {
            UnitId = unit.Id,
            BuildingId = unit.BuildingId,
            ReportedBy = reporter,
            CategoryId = request.CategoryId,
            Title = request.Title.Trim(),
            Description = request.Description.Trim(),
            CreatedAt = time.GetUtcNow(),
            DueAt = time.GetUtcNow().AddHours(policy.Hours)
        };
        db.WorkOrders.Add(work);
        db.History.Add(new StatusHistory { WorkOrderId = work.Id, Status = work.Status, ActorId = user.Id, At = work.CreatedAt });
        await changes.RecordAsync("work_order.created", work.Id, unit.BuildingId, ct);
        await changes.NotifyManagersAsync(unit.BuildingId, $"submitted:{work.Id}", "work_order.submitted", work.Id, ct);
        if (reporter != user.Id)
            changes.Notify($"submitted:{work.Id}:{reporter}", "work_order.submitted", work.Id, reporter);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Created($"/api/v1/work-orders/{work.Id}", work);
    }

    [HttpPost("{id:guid}/transitions")]
    [AuditOperation("work_order.transitioned", nameof(WorkOrder))]
    [ProducesResponseType<WorkOrder>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Transition(Guid id, TransitionRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        var user = await access.AccountAsync(ct);
        var managementOverride = await access.IsManagerAsync(work.BuildingId, ct);
        var manager = await access.IsPropertyEditorAsync(work.BuildingId, ct);
        var staff = await access.IsStaffAsync(work, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, work.UnitId, ct);
        await db.Entry(work).ReloadAsync(ct);
        var technician = staff && work.TechnicianId == user.Id &&
            await db.Roles.AnyAsync(r => r.UserAccountId == user.Id && r.BuildingId == work.BuildingId && r.Role == Role.Technician, ct);
        var target = request.Status;
        if (!Enum.IsDefined(target))
            throw new DomainException(400, "invalid_status", "Choose a valid repair status.");
        var triaging = manager && target is WorkStatus.Triaged or WorkStatus.Assigned or WorkStatus.Cancelled;
        var executing = technician && work.Status != WorkStatus.Resolved &&
            target is WorkStatus.InProgress or WorkStatus.OnHold or WorkStatus.Resolved;
        var confirming = await access.IsOwnRequestAsync(work, ct) && work.Status == WorkStatus.Resolved &&
            target is WorkStatus.Closed or WorkStatus.InProgress;
        if (!managementOverride && !triaging && !executing && !confirming)
            throw DomainException.Forbidden();
        if (work.Status == target || !managementOverride && !WorkOrderRules.CanTransition(work.Status, target))
            throw DomainException.Conflict("invalid_transition", $"Cannot move from {work.Status} to {target}.");
        if (target == WorkStatus.Assigned && work.TechnicianId == null)
            throw DomainException.Conflict("technician_required", "Assign a technician before entering Assigned.");
        if (target == WorkStatus.Assigned && !await EligibleTechnicianAsync(work.TechnicianId, work.BuildingId, ct))
            throw new DomainException(400, "invalid_technician", "Choose an enabled technician assigned to this building.");
        var now = time.GetUtcNow();
        var reopening = work.Status is WorkStatus.Resolved or WorkStatus.Closed or WorkStatus.Cancelled &&
            target is not (WorkStatus.Resolved or WorkStatus.Closed or WorkStatus.Cancelled);
        if (reopening && !managementOverride && !WorkOrderRules.CanReopen(work, now))
            throw DomainException.Conflict("reopen_window_expired", "Repairs can be reopened only within seven days of resolution. Submit a new request if the issue persists.");
        db.Entry(work).Property(w => w.Version).OriginalValue = request.Version;
        var action = target switch
        {
            WorkStatus.Cancelled => "work_order.rejected",
            WorkStatus.Closed => "work_order.closed",
            _ when reopening => "work_order.reopened",
            _ => "work_order.transitioned"
        };
        work.Status = target;
        if (target != WorkStatus.Closed)
            work.ResolvedAt = target == WorkStatus.Resolved ? now : null;
        work.AutoCloseAt = target == WorkStatus.Resolved
            ? now.AddHours(Math.Max((await db.SlaPolicies.SingleAsync(p => p.Priority == work.Priority, ct)).AutoCloseHours,
                WorkOrderRules.ReopenWindow.TotalHours)) : null;
        db.History.Add(new StatusHistory { WorkOrderId = id, Status = work.Status, ActorId = user.Id, At = now });
        await changes.RecordAsync(action, id, work.BuildingId, ct);
        changes.Notify($"transition:{Guid.NewGuid()}:{user.Id}", "work_order.updated", id, work.ReportedBy);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(work);
    }

    [HttpPut("{id:guid}/assignment")]
    [AuditOperation("work_order.assigned", nameof(WorkOrder))]
    public async Task<IActionResult> Assign(Guid id, AssignmentRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        await access.RequirePropertyEditorAsync(work.BuildingId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(db, work.UnitId, ct);
        await db.Entry(work).ReloadAsync(ct);
        if (work.Status is not (WorkStatus.Triaged or WorkStatus.Assigned))
            throw DomainException.Conflict("invalid_assignment", "Only triaged or assigned work orders can be assigned.");
        if (!await EligibleTechnicianAsync(request.TechnicianId, work.BuildingId, ct))
            throw new DomainException(400, "invalid_technician", "Choose an enabled technician assigned to this building.");
        db.Entry(work).Property(w => w.Version).OriginalValue = request.Version;
        work.TechnicianId = request.TechnicianId;
        db.Entry(work).Property(w => w.TechnicianId).IsModified = true;
        if (work.Status == WorkStatus.Triaged)
        {
            var user = await access.AccountAsync(ct);
            work.Status = WorkStatus.Assigned;
            db.History.Add(new StatusHistory
            {
                WorkOrderId = id,
                Status = work.Status,
                ActorId = user.Id,
                At = time.GetUtcNow()
            });
            await changes.RecordAsync("work_order.transitioned", id, work.BuildingId, ct);
            changes.Notify($"transition:{Guid.NewGuid()}:{user.Id}", "work_order.updated", id, work.ReportedBy);
        }
        await changes.RecordAsync("work_order.assigned", id, work.BuildingId, ct);
        changes.Notify($"assignment:{Guid.NewGuid()}", "work_order.assigned", id, request.TechnicianId);
        await changes.SaveAsync(ct);
        await changes.CommitAsync(tx, ct);
        return Ok(work);
    }

    [HttpPut("{id:guid}/priority")]
    [AuditOperation("work_order.priority_changed", nameof(WorkOrder))]
    [ProducesResponseType<WorkOrder>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetPriority(Guid id, PriorityRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        await access.RequirePropertyEditorAsync(work.BuildingId, ct);
        var priority = request.Priority;
        if (!Enum.IsDefined(priority))
            throw new DomainException(400, "invalid_priority", "Unknown priority.");
        if (work.Status is WorkStatus.Closed or WorkStatus.Cancelled or WorkStatus.Resolved &&
            !await access.IsManagerAsync(work.BuildingId, ct))
            throw DomainException.Conflict("terminal_work_order", "Cannot change priority after resolution or cancellation.");
        db.Entry(work).Property(w => w.Version).OriginalValue = request.Version;
        var policy = await db.SlaPolicies.SingleAsync(p => p.Priority == priority, ct);
        work.Priority = priority;
        work.DueAt = work.CreatedAt.AddHours(policy.Hours);
        work.SlaBreached = false;
        if (work.Status == WorkStatus.Resolved && work.ResolvedAt is { } resolved)
            work.AutoCloseAt = resolved.AddHours(Math.Max(policy.AutoCloseHours, WorkOrderRules.ReopenWindow.TotalHours));
        db.Entry(work).Property(w => w.Priority).IsModified = true;
        await changes.RecordAsync("work_order.priority_changed", id, work.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(work);
    }

    [HttpPost("{id:guid}/comments")]
    [AuditOperation("work_order.commented", nameof(WorkOrder))]
    [ProducesResponseType<TextCreatedResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Comment(Guid id, TextRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        var user = await access.AccountAsync(ct);
        if (!await access.IsStaffAsync(work, ct) && !await access.IsOwnRequestAsync(work, ct))
            throw DomainException.Forbidden();
        var comment = new WorkComment { WorkOrderId = id, AuthorId = user.Id, Text = request.Text.Trim(), At = time.GetUtcNow() };
        db.Comments.Add(comment);
        await changes.RecordAsync("work_order.commented", id, work.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/work-orders/{id}/comments/{comment.Id}",
            new TextCreatedResponse(comment.Id, comment.Text, comment.At));
    }

    [HttpGet("{id:guid}/internal-notes")]
    public async Task<IActionResult> Notes(Guid id, CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var work = await VisibleAsync(id, ct);
        if (!await access.IsAdminAsync(ct) && !await access.IsStaffAsync(work, ct)) throw DomainException.Forbidden();
        return Ok(await db.Notes.AsNoTracking().Where(n => n.WorkOrderId == id).OrderBy(n => n.At).ThenBy(n => n.Id)
            .Select(n => new
            {
                n.Id,
                n.Text,
                n.At,
                AuthorName = db.Accounts.Where(a => a.Id == n.AuthorId)
                    .Join(db.People, a => a.PersonId, p => p.Id, (a, p) => p.DisplayName).FirstOrDefault()
            }).PageAsync(page, pageSize, ct));
    }

    [HttpPost("{id:guid}/internal-notes")]
    [AuditOperation("work_order.internal_note_added", nameof(WorkOrder))]
    [ProducesResponseType<TextCreatedResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> AddNote(Guid id, TextRequest request, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        if (!await access.IsStaffAsync(work, ct)) throw DomainException.Forbidden();
        var note = new InternalNote { WorkOrderId = id, AuthorId = (await access.AccountAsync(ct)).Id, Text = request.Text.Trim(), At = time.GetUtcNow() };
        db.Notes.Add(note);
        await changes.RecordAsync("work_order.internal_note_added", id, work.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/work-orders/{id}/internal-notes/{note.Id}",
            new TextCreatedResponse(note.Id, note.Text, note.At));
    }

    [HttpPost("{id:guid}/attachments"), RequestSizeLimit(2_200_000)]
    [AuditOperation("work_order.attachment_added", nameof(WorkOrder))]
    [ProducesResponseType<AttachmentCreatedResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Upload(Guid id, IFormFile file, CancellationToken ct)
    {
        var work = await VisibleAsync(id, ct);
        if (!await access.IsStaffAsync(work, ct) && !await access.IsOwnRequestAsync(work, ct))
            throw DomainException.Forbidden();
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
        return Created($"/api/v1/work-orders/{id}/attachments/{attachment.Id}",
            new AttachmentCreatedResponse(attachment.Id, attachment.ContentType));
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

    private Task<bool> EligibleTechnicianAsync(Guid? accountId, Guid buildingId, CancellationToken ct)
        => db.Accounts.AnyAsync(a => a.Id == accountId && a.Enabled &&
            db.Roles.Any(r => r.UserAccountId == a.Id && r.Role == Role.Technician && r.BuildingId == buildingId), ct);
}

public sealed record CreateWorkOrder(Guid UnitId, [Required, StringLength(160)] string Title,
    [Required, StringLength(4000)] string Description, Guid? ReportedBy = null, Guid? CategoryId = null);
public sealed record TransitionRequest([property: JsonRequired] WorkStatus Status, [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record AssignmentRequest(Guid TechnicianId, [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record PriorityRequest([property: JsonRequired] Priority Priority, [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record TextCreatedResponse(Guid Id, string Text, DateTimeOffset At);
public sealed record AttachmentCreatedResponse(Guid Id, string ContentType);
public sealed record TextRequest([Required, StringLength(4000)] string Text);
