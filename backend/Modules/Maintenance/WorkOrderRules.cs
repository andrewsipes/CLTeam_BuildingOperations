using BuildingOperations.Shared;

namespace BuildingOperations.Modules.Maintenance;

public static class WorkOrderRules
{
    public static readonly TimeSpan ReopenWindow = TimeSpan.FromDays(7);

    public static bool CanReopen(WorkOrder work, DateTimeOffset now) =>
        work.Status == WorkStatus.Resolved && work.ResolvedAt is { } resolved &&
        now >= resolved && now < resolved.Add(ReopenWindow);

    public static bool CanTransition(WorkStatus from, WorkStatus to) => (from, to) switch
    {
        (WorkStatus.Submitted, WorkStatus.Triaged or WorkStatus.Cancelled) => true,
        (WorkStatus.Triaged, WorkStatus.Assigned or WorkStatus.Cancelled) => true,
        (WorkStatus.Assigned, WorkStatus.InProgress or WorkStatus.Cancelled) => true,
        (WorkStatus.InProgress, WorkStatus.Resolved or WorkStatus.OnHold) => true,
        (WorkStatus.OnHold, WorkStatus.InProgress) => true,
        (WorkStatus.Resolved, WorkStatus.Closed or WorkStatus.InProgress) => true,
        _ => false
    };
}
