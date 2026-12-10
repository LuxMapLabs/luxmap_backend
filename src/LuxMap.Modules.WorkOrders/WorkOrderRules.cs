using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.WorkOrders;

public static class WorkOrderRules
{
    /// <summary>Only inspection and repair carry faults; survey, pole_gps_update and maintenance have none (WO-POLE-GPS PG-1).</summary>
    public static bool Eligible(TaskKind kind, FaultStatus status)
        => kind is TaskKind.Inspection or TaskKind.Repair && FaultStatusSets.IsOpen(status)
            && (kind == TaskKind.Inspection || status != FaultStatus.Detected);

    /// <summary>
    /// Narrower than <see cref="Eligible"/>: the kind scheduling PROPOSES for a fault. An inspection is proposed only while the
    /// fault is detected, so every open fault has exactly one kind and can never be proposed twice.
    /// </summary>
    public static bool Proposes(TaskKind kind, FaultStatus status)
        => Eligible(kind, status) && (kind != TaskKind.Inspection || status == FaultStatus.Detected);

    /// <summary>The longest title an order takes.</summary>
    public const int MaxTitleLength = 200;

    /// <summary>The most poles one pole_gps_update order may name (WO-POLE-GPS PG-2).</summary>
    public const int MaxPoleTargets = 200;

    public static bool Allows(WorkOrderStatus status, string action,
        CancellationRequestStatus cancellation = CancellationRequestStatus.None) => action switch
    {
        "assign" or "reassign" or "unassign" or "edit" or "cancel" =>
            status is WorkOrderStatus.Open or WorkOrderStatus.Assigned or WorkOrderStatus.InProgress,
        "request_cancellation" => status == WorkOrderStatus.Assigned
            && cancellation is CancellationRequestStatus.None or CancellationRequestStatus.Rejected,
        "reject_cancellation" => cancellation == CancellationRequestStatus.Pending,
        "start" => status == WorkOrderStatus.Assigned,
        "complete" => status == WorkOrderStatus.InProgress,
        "verify" or "return" => status == WorkOrderStatus.Done,
        "follow_up" => status == WorkOrderStatus.Verified,
        _ => false,
    };

    /// <summary>Which kinds may follow a verified work order of this kind (drift FR-2, WSC-1).</summary>
    public static TaskKind[] FollowUpKinds(TaskKind parent) => parent switch
    {
        TaskKind.Survey => [TaskKind.Inspection, TaskKind.Repair],
        TaskKind.Inspection => [TaskKind.Repair],
        TaskKind.Maintenance or TaskKind.Repair or TaskKind.PoleGpsUpdate => [],
        _ => throw new ArgumentOutOfRangeException(nameof(parent)),
    };

    public static string[] AllowedActions(WorkOrderStatus status, UserRole? role, bool assigned, TaskKind kind,
        CancellationRequestStatus cancellation = CancellationRequestStatus.None)
    {
        string[] actions = role switch
        {
            UserRole.Manager => FollowUpKinds(kind).Length > 0
                ? ["assign", "unassign", "edit", "verify", "return", "cancel", "follow_up", "reject_cancellation"]
                : ["assign", "unassign", "edit", "verify", "return", "cancel", "reject_cancellation"],
            UserRole.FieldEngineer when assigned => ["start", "complete", "request_cancellation"],
            _ => [],
        };
        return actions.Where(action => Allows(status, action, cancellation)).ToArray();
    }
}
