using BuildingOperations.Shared;

namespace BuildingOperations.Modules.Maintenance;

public static class WorkOrderRules
{
    public static bool CanTransition(WorkStatus from, WorkStatus to) => (from, to) switch
    {
        (WorkStatus.Submitted, WorkStatus.Triaged or WorkStatus.Cancelled) => true,
        (WorkStatus.Triaged, WorkStatus.Assigned or WorkStatus.Cancelled) => true,
        (WorkStatus.Assigned, WorkStatus.InProgress or WorkStatus.Cancelled) => true,
        (WorkStatus.InProgress, WorkStatus.Resolved) => true,
        (WorkStatus.Resolved, WorkStatus.Closed or WorkStatus.InProgress) => true,
        _ => false
    };
}
