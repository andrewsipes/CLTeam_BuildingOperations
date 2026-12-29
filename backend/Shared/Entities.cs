using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace BuildingOperations.Shared;

public enum Role { Administrator, BuildingManager, Resident, Technician }
public enum WorkStatus { Submitted, Triaged, Assigned, InProgress, Resolved, Closed, Cancelled, OnHold }
public enum Priority { Low, Normal, High, Urgent }
public enum AllocationMethod { Equal, FloorArea }
public enum UnitType { Apartment, Commercial, Storage, Parking }
public enum BuildingStatus { Active, Inactive }
// Persisted value 2 is retired; existing feature kinds must not be renumbered.
public enum LayoutFeatureKind { Stairwell = 0, Elevator = 1, Corridor = 3, Wall = 4 }

public abstract class Entity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [Timestamp] public byte[] Version { get; set; } = [];
}

public sealed class Person : Entity
{
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid? BuildingId { get; set; }
    [MaxLength(120)] public string DisplayName { get; set; } = "";
    [MaxLength(254)] public string Email { get; set; } = "";
    [MaxLength(50)] public string Phone { get; set; } = "";
}
public sealed class UserAccount : Entity
{
    public Guid ObjectId { get; set; }
    public Guid PersonId { get; set; }
    public bool Enabled { get; set; } = true;
}
public sealed class DashboardPreference
{
    [Key] public Guid UserAccountId { get; set; }
    [MaxLength(50000)] public string LayoutJson { get; set; } = "";
    [Timestamp] public byte[] Version { get; set; } = [];
}
public sealed class LocalCredential : Entity
{
    public Guid UserAccountId { get; set; }
    [MaxLength(64)] public string UserName { get; set; } = "";
    [MaxLength(64)] public string NormalizedUserName { get; set; } = "";
    [MaxLength(512)] public string PasswordHash { get; set; } = "";
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
}
public sealed class UserSession : Entity
{
    public Guid UserAccountId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}
public sealed class RoleAssignment : Entity
{
    public Guid UserAccountId { get; set; }
    public Role Role { get; set; }
    public Guid? BuildingId { get; set; }
}
public sealed class Building : Entity
{
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(300)] public string Address { get; set; } = "";
    [MaxLength(200)] public string Contact { get; set; } = "";
    public BuildingStatus Status { get; set; } = BuildingStatus.Active;
    public int PaymentDueDays { get; set; } = 30;
}
public sealed class Floor : Entity
{
    public Guid BuildingId { get; set; }
    public int Number { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
}
public sealed class Unit : Entity
{
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid BuildingId { get; set; }
    public Guid FloorId { get; set; }
    [MaxLength(30)] public string Number { get; set; } = "";
    public decimal Area { get; set; }
    public UnitType? Type { get; set; }
    public int? Rooms { get; set; }
    public decimal X { get; set; }
    public decimal Y { get; set; }
    public decimal Width { get; set; } = 1;
    public decimal Height { get; set; } = 1;
    public bool IsCommonSpace { get; set; }
    [JsonIgnore, MaxLength(500)] public string? UnavailableReason { get; set; }
}
public sealed class LayoutFeature : Entity
{
    public Guid BuildingId { get; set; }
    public Guid FloorId { get; set; }
    public LayoutFeatureKind Kind { get; set; }
    [MaxLength(100)] public string Label { get; set; } = "";
    public decimal X { get; set; }
    public decimal Y { get; set; }
    public decimal Width { get; set; }
    public decimal Height { get; set; }
    public int QuarterTurns { get; set; }
}
public sealed class Household : Entity
{
    public Guid? BuildingId { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
}
public sealed class HouseholdMember : Entity
{
    public Guid HouseholdId { get; set; }
    public Guid PersonId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly? Until { get; set; }
}
public sealed class UnitOwnership : Entity
{
    public Guid UnitId { get; set; }
    public Guid PersonId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly? Until { get; set; }
}
public sealed class Lease : Entity
{
    public Guid UnitId { get; set; }
    public Guid HouseholdId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly Until { get; set; }
    public decimal MonthlyRent { get; set; }
    public bool Cancelled { get; set; }
    [MaxLength(3)] public string? Currency { get; set; }
    public decimal? Deposit { get; set; }
    [JsonIgnore, MaxLength(1000)] public string? Notes { get; set; }
    public Guid? PreviousLeaseId { get; set; }
    [JsonIgnore] public DateOnly? OriginalUntil { get; set; }
    [JsonIgnore, MaxLength(400)] public string? TerminationReason { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}
public sealed class LeaseDocument : Entity
{
    public Guid LeaseId { get; set; }
    public Guid UploadedBy { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public byte[] Content { get; set; } = [];
}

public sealed class LeaseDraft : Entity
{
    public Guid UnitId { get; set; }
    public Guid HouseholdId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly Until { get; set; }
    public decimal MonthlyRent { get; set; }
    [MaxLength(3)] public string? Currency { get; set; }
    public decimal? Deposit { get; set; }
    [MaxLength(1000)] public string? Notes { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? PreviousLeaseId { get; set; }
    public bool ContinueMemberships { get; set; }
}
public sealed class Occupancy : Entity
{
    public Guid LeaseId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly? Until { get; set; }
}
public sealed class SlaPolicy : Entity
{
    public Priority Priority { get; set; }
    public int Hours { get; set; }
    public int AutoCloseHours { get; set; } = 72;
}
public enum ConfigurationKind { Category, UtilityType }
public sealed class ConfigurationEntry : Entity
{
    public ConfigurationKind Kind { get; set; }
    [MaxLength(30)] public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
}
public sealed class WorkOrder : Entity
{
    public Guid BuildingId { get; set; }
    public Guid UnitId { get; set; }
    public Guid ReportedBy { get; set; }
    public Guid? TechnicianId { get; set; }
    public Guid? CategoryId { get; set; }
    [MaxLength(160)] public string Title { get; set; } = "";
    [MaxLength(4000)] public string Description { get; set; } = "";
    public WorkStatus Status { get; set; } = WorkStatus.Submitted;
    public Priority Priority { get; set; } = Priority.Normal;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? AutoCloseAt { get; set; }
    public bool SlaBreached { get; set; }
}
public sealed class StatusHistory : Entity
{
    public Guid WorkOrderId { get; set; }
    public WorkStatus Status { get; set; }
    public Guid? ActorId { get; set; }
    public DateTimeOffset At { get; set; }
}
public sealed class WorkComment : Entity
{
    public Guid WorkOrderId { get; set; }
    public Guid AuthorId { get; set; }
    [MaxLength(4000)] public string Text { get; set; } = "";
    public DateTimeOffset At { get; set; }
}
public sealed class InternalNote : Entity
{
    public Guid WorkOrderId { get; set; }
    public Guid AuthorId { get; set; }
    [MaxLength(4000)] public string Text { get; set; } = "";
    public DateTimeOffset At { get; set; }
}
public sealed class Attachment : Entity
{
    public Guid WorkOrderId { get; set; }
    public Guid UploadedBy { get; set; }
    [MaxLength(20)] public string ContentType { get; set; } = "";
    public byte[] Content { get; set; } = [];
}
public sealed class Meter : Entity
{
    public Guid BuildingId { get; set; }
    public Guid? UnitId { get; set; }
    [MaxLength(60)] public string SerialNumber { get; set; } = "";
    [MaxLength(30)] public string Utility { get; set; } = "";
    [MaxLength(20)] public string? UnitOfMeasure { get; set; }
    public DateOnly? InstalledOn { get; set; }
    public DateOnly? RetiredOn { get; set; }
}
public sealed class MeterReading : Entity
{
    public Guid MeterId { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly? PeriodFrom { get; set; }
    public DateOnly? PeriodUntil { get; set; }
    public decimal Value { get; set; }
    [JsonIgnore, MaxLength(2_097_152)] public byte[]? Photo { get; set; }
    [JsonIgnore, MaxLength(20)] public string? PhotoContentType { get; set; }
}
public sealed class MeterReadingCorrection : Entity
{
    public Guid ReadingId { get; set; }
    public int Sequence { get; set; }
    public decimal PreviousValue { get; set; }
    public decimal Value { get; set; }
    [MaxLength(500)] public string Reason { get; set; } = "";
    public DateTimeOffset At { get; set; }
}
public sealed class Tariff : Entity
{
    public Guid BuildingId { get; set; }
    [MaxLength(30)] public string Utility { get; set; } = "";
    public DateOnly EffectiveFrom { get; set; }
    public decimal Rate { get; set; }
}
public sealed class BillingRun : Entity
{
    public Guid BuildingId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly Until { get; set; }
    public decimal SharedCost { get; set; }
    public AllocationMethod Allocation { get; set; }
    public DateTimeOffset IssuedAt { get; set; }
    public DateOnly DueDate { get; set; }
    [MaxLength(64)] public string? InputFingerprint { get; set; }
}
public sealed class Statement : Entity
{
    public Guid BillingRunId { get; set; }
    public Guid UnitId { get; set; }
    public Guid HouseholdId { get; set; }
    public decimal Total { get; set; }
    public bool Overdue { get; set; }
}
public sealed class StatementLine : Entity
{
    public Guid StatementId { get; set; }
    [MaxLength(160)] public string Description { get; set; } = "";
    public decimal Amount { get; set; }
}
public sealed class SimulatedPayment : Entity
{
    public Guid StatementId { get; set; }
    public Guid ActorId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public decimal Amount { get; set; }
    public DateTimeOffset At { get; set; }
    public DateOnly? PaymentDate { get; set; }
    [MaxLength(30)] public string? Method { get; set; }
    [MaxLength(120)] public string? Reference { get; set; }
}
public sealed class StatementAdjustment : Entity
{
    public Guid StatementId { get; set; }
    public Guid ActorId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public decimal Amount { get; set; }
    [MaxLength(500)] public string Reason { get; set; } = "";
    public DateTimeOffset At { get; set; }
}
public sealed class Announcement : Entity
{
    public Guid BuildingId { get; set; }
    public Guid? FloorId { get; set; }
    public Role? TargetRole { get; set; }
    [MaxLength(160)] public string Title { get; set; } = "";
    [MaxLength(4000)] public string Body { get; set; } = "";
    public DateTimeOffset PublishAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public bool Published { get; set; }
    public bool Expired { get; set; }
}
public sealed class Notification : Entity
{
    public Guid UserAccountId { get; set; }
    [MaxLength(160)] public string Kind { get; set; } = "";
    public Guid ResourceId { get; set; }
    public DateTimeOffset At { get; set; }
    public bool Read { get; set; }
}
public sealed class AuditEntry : Entity
{
    public Guid? ActorId { get; set; }
    public Guid? BuildingId { get; set; }
    [MaxLength(80)] public string Action { get; set; } = "";
    public Guid ResourceId { get; set; }
    public DateTimeOffset At { get; set; }
    [MaxLength(100)] public string CorrelationId { get; set; } = "";
    [MaxLength(80)] public string EntityType { get; set; } = "Unknown";
    [MaxLength(20)] public string ActorType { get; set; } = "Unknown";
    [MaxLength(20)] public string Outcome { get; set; } = "Unknown";
    public string ChangesJson { get; set; } = "{}";
}
public sealed class OutboxMessage : Entity
{
    [MaxLength(200)] public string Key { get; set; } = "";
    [MaxLength(100)] public string Kind { get; set; } = "";
    public Guid ResourceId { get; set; }
    public Guid RecipientId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
}
