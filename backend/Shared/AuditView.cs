namespace BuildingOperations.Shared;

public sealed record AuditFilterOptions(string[] EntityTypes, string[] Actions, AuditActorOption[] Actors);
public sealed record AuditActorOption(Guid? ActorId, string ActorType, string? ActorName);

public sealed class AuditView
{
    public required Guid Id { get; init; }
    public required string Action { get; init; }
    public required string EntityType { get; init; }
    public required Guid ResourceId { get; init; }
    public Guid? ActorId { get; init; }
    public required string ActorType { get; init; }
    public string? ActorName { get; init; }
    public Guid? BuildingId { get; init; }
    public required DateTimeOffset At { get; init; }
    public required string CorrelationId { get; init; }
    public required string Outcome { get; init; }
    public required string ChangesJson { get; init; }
    public required byte[] Version { get; init; }
}
