using System.ComponentModel.DataAnnotations;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Modules.Communications;

[ApiController, Route("api/v1")]
public sealed class CommunicationsController(OperationsDbContext db, Access access, Changes changes,
    TimeProvider time, ReadCache cache) : ControllerBase
{
    [HttpPost("announcements")]
    [AuditOperation("announcement.created", nameof(Announcement))]
    [ProducesResponseType<Announcement>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> Create(AnnouncementRequest request, CancellationToken ct)
    {
        await access.RequirePropertyEditorAsync(request.BuildingId, ct);
        ValidateAnnouncement(request.PublishAt, request.ExpiresAt, request.TargetRole);
        if (!await db.Buildings.AnyAsync(b => b.Id == request.BuildingId, ct) ||
            request.FloorId is { } floor && !await db.Floors.AnyAsync(f => f.Id == floor && f.BuildingId == request.BuildingId, ct))
            throw DomainException.NotFound();
        var announcement = new Announcement
        {
            BuildingId = request.BuildingId,
            FloorId = request.FloorId,
            TargetRole = request.TargetRole,
            Title = request.Title.Trim(),
            Body = request.Body.Trim(),
            PublishAt = request.PublishAt,
            ExpiresAt = request.ExpiresAt
        };
        db.Announcements.Add(announcement);
        await changes.RecordAsync("announcement.created", announcement.Id, request.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Created($"/api/v1/announcements/{announcement.Id}", announcement);
    }

    [HttpGet("announcements")]
    public async Task<IActionResult> List(CancellationToken ct, Guid? buildingId = null, int page = 1, int pageSize = 25)
    {
        var user = await access.AccountAsync(ct);
        var admin = await access.IsAdminAsync(ct);
        var now = time.GetUtcNow();
        var units = (await access.ResidentUnitsAsync(ct)).Select(u => u.FloorId);
        var query = db.Announcements.AsNoTracking().Where(a => admin ||
            db.Roles.Any(r => r.UserAccountId == user.Id && r.BuildingId == a.BuildingId &&
                (r.Role == Role.BuildingManager ||
                 (a.Published && !a.Expired && a.PublishAt <= now && a.ExpiresAt > now &&
                  (a.TargetRole == null || a.TargetRole == r.Role) && (a.FloorId == null ||
                   r.Role == Role.Resident && units.Contains(a.FloorId.Value) ||
                   r.Role == Role.Technician && db.WorkOrders.Any(w => w.TechnicianId == user.Id &&
                       w.BuildingId == a.BuildingId && db.Units.Any(u => u.Id == w.UnitId && u.FloorId == a.FloorId)))))));
        if (buildingId is { } building) query = query.Where(a => a.BuildingId == building);
        return Ok(await query.OrderByDescending(a => a.PublishAt).ThenBy(a => a.Id).PageAsync(page, pageSize, ct));
    }

    [HttpPut("announcements/{id:guid}")]
    [AuditOperation("announcement.updated", nameof(Announcement))]
    [ProducesResponseType<Announcement>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> Update(Guid id, AnnouncementUpdateRequest request, CancellationToken ct)
    {
        var announcement = await db.Announcements.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw DomainException.NotFound();
        await access.RequirePropertyEditorAsync(announcement.BuildingId, ct);
        if (announcement.Expired)
            throw DomainException.Conflict("invalid_announcement", "Expired or withdrawn announcements cannot be edited.");
        ValidateAnnouncement(request.PublishAt, request.ExpiresAt, request.TargetRole);
        if (request.FloorId is { } floor && !await db.Floors.AnyAsync(f => f.Id == floor && f.BuildingId == announcement.BuildingId, ct))
            throw DomainException.NotFound();
        if (announcement.Published && (request.FloorId != announcement.FloorId || request.TargetRole != announcement.TargetRole ||
            request.PublishAt != announcement.PublishAt))
            throw DomainException.Conflict("published_audience", "Published audiences cannot be changed. Withdraw the notice and create a new one.");
        db.Entry(announcement).Property(a => a.Version).OriginalValue = request.Version;
        announcement.Title = request.Title.Trim();
        announcement.Body = request.Body.Trim();
        announcement.FloorId = request.FloorId;
        announcement.TargetRole = request.TargetRole;
        announcement.PublishAt = request.PublishAt;
        announcement.ExpiresAt = request.ExpiresAt;
        db.Entry(announcement).Property(a => a.Title).IsModified = true;
        await changes.RecordAsync("announcement.updated", id, announcement.BuildingId, ct);
        await changes.SaveAsync(ct);
        return Ok(announcement);
    }

    private void ValidateAnnouncement(DateTimeOffset publishAt, DateTimeOffset expiresAt, Role? targetRole)
    {
        if (expiresAt <= publishAt || expiresAt <= time.GetUtcNow())
            throw DomainException.Unprocessable("invalid_announcement", "Choose a valid publication and expiry interval.");
        if (targetRole is { } role && !Enum.IsDefined(role))
            throw new DomainException(400, "invalid_announcement", "Choose a valid audience.");
    }

    [HttpDelete("announcements/{id:guid}")]
    [AuditOperation("announcement.withdrawn", nameof(Announcement))]
    public async Task<IActionResult> Withdraw(Guid id, VersionRequest request, CancellationToken ct)
    {
        var announcement = await db.Announcements.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw DomainException.NotFound();
        await access.RequirePropertyEditorAsync(announcement.BuildingId, ct);
        db.Entry(announcement).Property(a => a.Version).OriginalValue = request.Version;
        announcement.Expired = true;
        db.Entry(announcement).Property(a => a.Expired).IsModified = true;
        await changes.RecordAsync("announcement.withdrawn", id, announcement.BuildingId, ct);
        await changes.SaveAsync(ct);
        return NoContent();
    }

    [HttpGet("notifications")]
    [ProducesResponseType<Page<Notification>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Notifications(CancellationToken ct, int page = 1, int pageSize = 25)
    {
        var user = await access.AccountAsync(ct);
        return Ok(await db.Notifications.AsNoTracking().Where(n => n.UserAccountId == user.Id)
            .OrderByDescending(n => n.At).ThenBy(n => n.Id).PageAsync(page, pageSize, ct));
    }

    [HttpGet("notifications/unread-count")]
    [ProducesResponseType(typeof(UnreadNotificationCountResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> UnreadNotificationCount(CancellationToken ct)
    {
        var user = await access.AccountAsync(ct);
        var count = await db.Notifications.CountAsync(n => n.UserAccountId == user.Id && !n.Read, ct);
        return Ok(new UnreadNotificationCountResponse(count));
    }

    [HttpPost("notifications/{id:guid}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct)
    {
        var user = await access.AccountAsync(ct);
        var notification = await db.Notifications.SingleOrDefaultAsync(n => n.Id == id && n.UserAccountId == user.Id, ct)
            ?? throw DomainException.NotFound();
        notification.Read = true;
        await changes.SaveAsync(ct);
        return NoContent();
    }

    [HttpPost("notifications/{id:guid}/unread")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Unread(Guid id, CancellationToken ct)
    {
        var user = await access.AccountAsync(ct);
        var notification = await db.Notifications.SingleOrDefaultAsync(n => n.Id == id && n.UserAccountId == user.Id, ct)
            ?? throw DomainException.NotFound();
        notification.Read = false;
        await changes.SaveAsync(ct);
        return NoContent();
    }

    [HttpPost("notifications/read-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ReadAll(CancellationToken ct)
    {
        var user = await access.AccountAsync(ct);
        await db.Notifications.Where(n => n.UserAccountId == user.Id && !n.Read)
            .ExecuteUpdateAsync(update => update.SetProperty(n => n.Read, true), ct);
        cache.Invalidate();
        return NoContent();
    }

    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard(CancellationToken ct, Guid? buildingId = null)
    {
        var user = await access.AccountAsync(ct);
        var buildings = await access.BuildingsAsync(ct);
        if (buildingId is { } id && !await buildings.AnyAsync(b => b.Id == id, ct)) throw DomainException.NotFound();
        // Authorization runs before every hit; role revocation cannot reuse a formerly authorized response.
        var roles = await db.Roles.Where(r => r.UserAccountId == user.Id).OrderBy(r => r.Id)
            .Select(r => r.Id).ToListAsync(ct);
        var memberships = await db.Members.AsNoTracking().Where(m => m.PersonId == user.PersonId)
            .OrderBy(m => m.Id).Select(m => new { m.Id, m.Version }).ToListAsync(ct);
        var leaseScopes = await db.Leases.AsNoTracking().Where(l => db.Members.Any(m =>
            m.PersonId == user.PersonId && m.HouseholdId == l.HouseholdId))
            .OrderBy(l => l.Id).Select(l => new { l.Id, l.Version }).ToListAsync(ct);
        var membershipKey = string.Join(',', memberships.Select(m => $"{m.Id}:{Convert.ToBase64String(m.Version)}"));
        var leaseKey = string.Join(',', leaseScopes.Select(l => $"{l.Id}:{Convert.ToBase64String(l.Version)}"));
        return Ok(await cache.GetAsync(ReadCacheTarget.LegacyDashboard,
            $"{user.Id}:{buildingId}:{access.Today}:{string.Join(',', roles)}:{membershipKey}:{leaseKey}", async () =>
        {
            var work = await access.WorkOrdersAsync(ct);
            var statements = await access.StatementsAsync(ct);
            if (buildingId is { } building)
            {
                work = work.Where(w => w.BuildingId == building);
                statements = statements.Where(s => db.BillingRuns.Any(r => r.Id == s.BillingRunId && r.BuildingId == building));
            }
            return new
            {
                OpenWorkOrders = await work.CountAsync(w => w.Status != WorkStatus.Closed && w.Status != WorkStatus.Cancelled, ct),
                OverdueWorkOrders = await work.CountAsync(w => w.DueAt < time.GetUtcNow() &&
                    w.Status != WorkStatus.Closed && w.Status != WorkStatus.Cancelled && w.Status != WorkStatus.Resolved, ct),
                OutstandingBalance = await BillingBalances.OutstandingAsync(db, statements, ct),
                UnreadNotifications = await db.Notifications.CountAsync(n => n.UserAccountId == user.Id && !n.Read, ct)
            };
        }));
    }

    private async Task<IQueryable<AuditView>> AuditRecordsAsync(Guid? buildingId, CancellationToken ct)
    {
        var query = db.Audit.AsNoTracking();
        if (buildingId is { } building)
        {
            await access.RequireBuildingReaderAsync(building, ct);
            query = query.Where(a => a.BuildingId == building);
        }
        else await access.RequireAdminAsync(ct);
        return query.Select(a => new AuditView
        {
            Id = a.Id,
            Action = a.Action,
            EntityType = a.EntityType,
            ResourceId = a.ResourceId,
            ActorId = a.ActorId,
            ActorType = a.ActorType,
            BuildingId = a.BuildingId,
            At = a.At,
            CorrelationId = a.CorrelationId,
            Outcome = a.Outcome,
            ChangesJson = a.ChangesJson,
            Version = a.Version,
            ActorName = a.ActorId == null ? a.ActorType :
                (from account in db.Accounts
                 join person in db.People on account.PersonId equals person.Id
                 where account.Id == a.ActorId
                 select person.DisplayName).FirstOrDefault()
        });
    }

    [HttpGet("audit/filter-options")]
    [ProducesResponseType<AuditFilterOptions>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AuditOptions(CancellationToken ct, Guid? buildingId = null)
    {
        var records = await AuditRecordsAsync(buildingId, ct);
        var entities = await records.Select(a => a.EntityType).Distinct().OrderBy(value => value).ToArrayAsync(ct);
        var actions = await records.Select(a => a.Action).Distinct().OrderBy(value => value).ToArrayAsync(ct);
        var actors = await records.Select(a => new { a.ActorId, a.ActorType, a.ActorName }).Distinct()
            .OrderBy(a => a.ActorName).ThenBy(a => a.ActorId).ThenBy(a => a.ActorType)
            .Select(a => new AuditActorOption(a.ActorId, a.ActorType, a.ActorName)).ToArrayAsync(ct);
        return Ok(new AuditFilterOptions(entities, actions, actors));
    }

    [HttpGet("audit")]
    [ProducesResponseType<Page<AuditView>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Audit(CancellationToken ct, Guid? buildingId = null, int page = 1, int pageSize = 25,
        [StringLength(80)] string? entityType = null, Guid? entityId = null,
        [StringLength(200)] string? actor = null, [StringLength(100)] string? action = null,
        DateTimeOffset? from = null, DateTimeOffset? until = null,
        [StringLength(200)] string? search = null, [RegularExpression("^(newest|oldest)$")] string sort = "newest")
    {
        var records = await AuditRecordsAsync(buildingId, ct);
        if (from is { } start && until is { } end && end <= start)
            throw DomainException.Unprocessable("invalid_date_range", "The end of the UTC range must be after its start.");
        if (!string.IsNullOrWhiteSpace(entityType)) records = records.Where(a => a.EntityType == entityType.Trim());
        if (entityId is { } entity) records = records.Where(a => a.ResourceId == entity);
        if (!string.IsNullOrWhiteSpace(action)) records = records.Where(a => a.Action.Contains(action.Trim()));
        if (from is { } since) records = records.Where(a => a.At >= since);
        if (until is { } before) records = records.Where(a => a.At < before);
        if (!string.IsNullOrWhiteSpace(actor))
        {
            var value = actor.Trim();
            if (Guid.TryParse(value, out var actorId)) records = records.Where(a => a.ActorId == actorId);
            else records = records.Where(a => a.ActorType.Contains(value) ||
                (a.ActorName != null && a.ActorName.Contains(value)));
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var value = search.Trim();
            var identifier = Guid.TryParse(value, out var id) ? (Guid?)id : null;
            records = records.Where(a => a.Action.Contains(value) || a.EntityType.Contains(value) ||
                a.ActorType.Contains(value) || (a.ActorName != null && a.ActorName.Contains(value)) ||
                a.CorrelationId.Contains(value) ||
                (identifier != null && (a.ResourceId == identifier || a.ActorId == identifier)));
        }
        var ordered = sort == "oldest" ? records.OrderBy(a => a.At).ThenBy(a => a.Id) :
            records.OrderByDescending(a => a.At).ThenBy(a => a.Id);
        return Ok(await ordered.PageAsync(page, pageSize, ct));
    }

    [HttpGet("buildings/{id:guid}/work-orders.csv")]
    [ProducesResponseType<string>(StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> Export(Guid id, CancellationToken ct)
    {
        await access.RequireBuildingReaderAsync(id, ct);
        if (!await db.Buildings.AnyAsync(b => b.Id == id, ct)) throw DomainException.NotFound();
        var rows = await db.WorkOrders.AsNoTracking().Where(w => w.BuildingId == id)
            .OrderBy(w => w.CreatedAt).Take(10001).Select(w => new { w.Id, w.Title, w.Status, w.Priority, w.CreatedAt }).ToListAsync(ct);
        if (rows.Count > 10000) throw new DomainException(422, "export_too_large", "Export exceeds the 10,000 row limit.");
        var lines = rows.Select(w => $"{w.Id},{Csv(w.Title)},{w.Status},{w.Priority},{w.CreatedAt:O}");
        await changes.RecordAsync("work_orders.exported", id, id, ct);
        await changes.SaveAsync(ct);
        return File(System.Text.Encoding.UTF8.GetBytes("Id,Title,Status,Priority,CreatedAt\r\n" + string.Join("\r\n", lines)),
            "text/csv", "work-orders.csv");
    }

    [HttpGet("settings/sla")]
    public async Task<IActionResult> Sla(CancellationToken ct)
    {
        await access.RequireConfigurationReaderAsync(ct);
        return Ok(await db.SlaPolicies.AsNoTracking().OrderBy(p => p.Priority).ToListAsync(ct));
    }

    [HttpPut("settings/sla/{priority}")]
    public async Task<IActionResult> ConfigureSla(Priority priority, SlaRequest request, CancellationToken ct)
    {
        await access.RequireAdminAsync(ct);
        var policy = await db.SlaPolicies.SingleOrDefaultAsync(p => p.Priority == priority, ct) ?? throw DomainException.NotFound();
        policy.Hours = request.Hours;
        policy.AutoCloseHours = request.AutoCloseHours;
        await changes.RecordAsync("sla.configured", policy.Id, null, ct);
        await changes.SaveAsync(ct);
        return Ok(policy);
    }

    private static string Csv(string value)
    {
        var safe = value.TrimStart();
        if (safe.Length > 0 && "=+-@\t\r\n".Contains(safe[0])) safe = "'" + safe;
        return "\"" + safe.Replace("\"", "\"\"") + "\"";
    }
}

public sealed record AnnouncementRequest(Guid BuildingId, Guid? FloorId, Role? TargetRole,
    [Required, StringLength(160)] string Title, [Required, StringLength(4000)] string Body,
    DateTimeOffset PublishAt, DateTimeOffset ExpiresAt);
public sealed record AnnouncementUpdateRequest(Guid? FloorId, Role? TargetRole,
    [Required, StringLength(160)] string Title, [Required, StringLength(4000)] string Body,
    DateTimeOffset PublishAt, DateTimeOffset ExpiresAt,
    [Required, MinLength(8), MaxLength(8)] byte[] Version);
public sealed record SlaRequest([Range(1, 8760)] int Hours, [Range(1, 8760)] int AutoCloseHours);
public sealed record UnreadNotificationCountResponse(int Count);
