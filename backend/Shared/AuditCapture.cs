using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace BuildingOperations.Shared;

internal static class AuditCapture
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Enrich(OperationsDbContext db)
    {
        var tracked = db.ChangeTracker.Entries<Entity>().ToArray();
        var events = db.ChangeTracker.Entries<AuditEntry>().Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity).ToList();
        var owner = events.FirstOrDefault(e => e.ActorType is "Account" or "System");
        if (owner is not null)
            foreach (var entry in tracked.Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                var action = RequiredAction(entry);
                if (action is null || events.Any(e => e.ResourceId == entry.Entity.Id)) continue;
                var audit = new AuditEntry
                {
                    ActorId = owner.ActorId,
                    ActorType = owner.ActorType,
                    At = owner.At,
                    CorrelationId = owner.CorrelationId,
                    Action = action,
                    ResourceId = entry.Entity.Id,
                    BuildingId = entry.Entity is RoleAssignment role ? role.BuildingId : owner.BuildingId
                };
                db.Audit.Add(audit);
                events.Add(audit);
            }
        foreach (var entry in db.ChangeTracker.Entries<AuditEntry>().Where(e => e.State == EntityState.Added))
        {
            var audit = entry.Entity;
            if (audit.Outcome == "Unknown") audit.Outcome = "Success";
            if (audit.ActorType == "Unknown" && audit.ActorId is not null) audit.ActorType = "Account";
            audit.At = audit.At.ToUniversalTime();
            var entity = tracked.FirstOrDefault(e => e.Entity is not AuditEntry && e.Entity.Id == audit.ResourceId);
            if (audit.EntityType == "Unknown" && entity is not null)
                audit.EntityType = entity.Metadata.ClrType.Name;
            if (audit.ChangesJson != "{}") continue;
            var changes = tracked.Where(e => e.Entity is not AuditEntry &&
                e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted &&
                (e.Entity.Id == audit.ResourceId || Related(e.Entity, audit.ResourceId)))
                .Select(Snapshot).ToArray();
            if (changes.Length == 0 && entity is not null)
                changes = [Snapshot(entity)];
            if (changes.Length == 0)
                throw new InvalidOperationException("An audit event requires explicit structured context or a tracked entity change.");
            audit.ChangesJson = JsonSerializer.Serialize(new { changes }, Json);
        }
    }

    private static string? RequiredAction(EntityEntry<Entity> entry) => entry.Entity switch
    {
        RoleAssignment => entry.State == EntityState.Added ? "role.granted" :
            entry.State == EntityState.Deleted ? "role.revoked" : "role.updated",
        Lease lease => entry.State == EntityState.Added ? "lease.created" :
            lease.Cancelled ? "lease.cancelled" : "lease.updated",
        WorkOrder => entry.State == EntityState.Added ? "work_order.created" : "work_order.updated",
        MeterReading => "meter.reading_recorded",
        MeterReadingCorrection => "meter.reading_corrected",
        BillingRun => "billing_run.issued",
        Statement => entry.State == EntityState.Added ? "statement.issued" : "statement.updated",
        SimulatedPayment => "payment.simulated",
        StatementAdjustment => "statement.adjusted",
        Announcement => entry.State == EntityState.Added ? "announcement.created" : "announcement.updated",
        _ => null
    };

    private static bool Related(Entity entity, Guid id) => entity switch
    {
        WorkComment comment => comment.WorkOrderId == id,
        InternalNote note => note.WorkOrderId == id,
        StatusHistory history => history.WorkOrderId == id,
        StatementLine line => line.StatementId == id,
        _ => false
    };

    private static object Snapshot(EntityEntry<Entity> entry)
    {
        var properties = SafeProperties(entry.Entity);
        var before = new Dictionary<string, object?>();
        var after = new Dictionary<string, object?>();
        foreach (var property in entry.Properties.Where(p => properties.Contains(p.Metadata.Name)))
        {
            if (entry.State == EntityState.Modified && !property.IsModified) continue;
            if (entry.State != EntityState.Added) before[property.Metadata.Name] = property.OriginalValue;
            if (entry.State != EntityState.Deleted) after[property.Metadata.Name] = property.CurrentValue;
        }
        foreach (var name in RedactedProperties(entry.Entity))
        {
            var property = entry.Property(name);
            if (entry.State == EntityState.Modified && !property.IsModified) continue;
            if (entry.State != EntityState.Added) before[name] = "[redacted]";
            if (entry.State != EntityState.Deleted) after[name] = "[redacted]";
        }
        return new
        {
            entityType = entry.Metadata.ClrType.Name,
            entityId = entry.Entity.Id,
            operation = entry.State.ToString(),
            before = entry.State == EntityState.Added ? null : before,
            after = entry.State == EntityState.Deleted ? null : after
        };
    }

    private static string[] SafeProperties(Entity entity) => entity switch
    {
        LayoutFeature => ["BuildingId", "FloorId", "Kind", "X", "Y", "Width", "Height", "QuarterTurns"],
        RoleAssignment => ["UserAccountId", "Role", "BuildingId"],
        Lease => ["UnitId", "HouseholdId", "From", "Until", "MonthlyRent", "Cancelled", "Currency", "Deposit", "PreviousLeaseId", "OriginalUntil", "EndedAt"],
        LeaseDraft => ["UnitId", "HouseholdId", "From", "Until", "MonthlyRent", "Currency", "Deposit", "CancelledAt", "PreviousLeaseId", "ContinueMemberships"],
        WorkOrder => ["BuildingId", "UnitId", "ReportedBy", "TechnicianId", "CategoryId", "Status",
            "Priority", "CreatedAt", "DueAt", "ResolvedAt", "AutoCloseAt", "SlaBreached"],
        StatusHistory => ["WorkOrderId", "Status", "ActorId", "At"],
        WorkComment or InternalNote => ["WorkOrderId", "AuthorId", "At"],
        Attachment => ["WorkOrderId", "UploadedBy", "ContentType"],
        LeaseDocument => ["LeaseId", "UploadedBy", "UploadedAt"],
        MeterReading => ["MeterId", "Date", "PeriodFrom", "PeriodUntil", "Value"],
        MeterReadingCorrection => ["ReadingId", "Sequence", "PreviousValue", "Value", "At"],
        Meter => ["BuildingId", "UnitId", "Utility", "UnitOfMeasure", "InstalledOn", "RetiredOn"],
        Tariff => ["BuildingId", "Utility", "EffectiveFrom", "Rate"],
        BillingRun => ["BuildingId", "From", "Until", "SharedCost", "Allocation", "IssuedAt", "DueDate"],
        Statement => ["BillingRunId", "UnitId", "HouseholdId", "Total", "Overdue"],
        StatementLine => ["StatementId", "Amount"],
        SimulatedPayment => ["StatementId", "ActorId", "Amount", "At", "PaymentDate", "Method"],
        StatementAdjustment => ["StatementId", "ActorId", "Amount", "At"],
        Announcement => ["BuildingId", "FloorId", "TargetRole", "PublishAt", "ExpiresAt", "Published", "Expired"],
        UserAccount => ["PersonId", "Enabled"],
        Person => ["BuildingId", "DeletedAt"],
        Household => ["BuildingId"],
        HouseholdMember => ["HouseholdId", "PersonId", "From", "Until"],
        UnitOwnership => ["UnitId", "PersonId", "From", "Until"],
        Occupancy => ["LeaseId", "From", "Until"],
        Floor => ["BuildingId", "Number"],
        Unit => ["BuildingId", "FloorId", "Area", "Type", "Rooms", "X", "Y", "Width", "Height", "IsCommonSpace"],
        SlaPolicy => ["Priority", "Hours", "AutoCloseHours"],
        ConfigurationEntry => ["Kind", "Enabled"],
        Building => ["PaymentDueDays"],
        _ => throw new InvalidOperationException("Audited entity has no safe field policy.")
    };

    private static string[] RedactedProperties(Entity entity) => entity switch
    {
        Lease => ["Notes", "TerminationReason"],
        LeaseDraft => ["Notes"],
        Person => ["DisplayName", "Email", "Phone"],
        Building => ["Name", "Address", "Contact", "Status"],
        Household or Floor or ConfigurationEntry => ["Name"],
        Unit => ["Number", "UnavailableReason"],
        LayoutFeature => ["Label"],
        Meter => ["SerialNumber"],
        WorkOrder => ["Title", "Description"],
        WorkComment or InternalNote => ["Text"],
        MeterReadingCorrection => ["Reason"],
        StatementAdjustment => ["Reason"],
        SimulatedPayment => ["Reference"],
        Announcement => ["Title", "Body"],
        StatementLine => ["Description"],
        _ => []
    };
}
