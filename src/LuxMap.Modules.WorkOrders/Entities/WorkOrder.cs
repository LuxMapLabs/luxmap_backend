using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.WorkOrders.Entities;

public enum CancellationRequestStatus { None, Pending, Rejected }

/// <remarks>
/// <c>PoleGpsUpdate</c> (drift WO-POLE-GPS PG-1): stick QR labels on chosen poles and take their GPS. A single stage — never in a
/// follow-up chain — and it carries no faults. Appended last: the statistics order kinds explicitly, not by declaration.
/// </remarks>
public enum TaskKind { Inspection, Repair, Survey, PoleGpsUpdate, Maintenance }
public enum InspectionOutcome { FaultPresent, FaultAbsent, Inconclusive }

public class WorkOrder : ICommuneScoped, IAssigneeScoped, IAudited
{
    public string WorkOrderId { get; set; } = null!;
    public required string CommuneId { get; set; }
    public TaskKind TaskKind { get; set; }
    public required string Title { get; set; }
    public WorkOrderStatus WoStatus { get; set; }
    public string? SegmentId { get; set; }
    public string? ClusterId { get; set; }

    /// <summary>The work order this one was created from by follow-up; NULL for a root (drift FR-2).</summary>
    public string? ParentWorkOrderId { get; set; }

    /// <summary>
    /// The root of the chain this work order belongs to; NULL when it IS the root (drift FR-2).
    /// </summary>
    /// <remarks>
    /// The API's <c>case_id</c> is <c>root_work_order_id ?? work_order_id</c>. Stored NULL for a root
    /// rather than pointing at itself, so every existing writer — the mock seeder, test fixtures —
    /// keeps creating valid roots without knowing this column exists.
    /// </remarks>
    public string? RootWorkOrderId { get; set; }
    public CancellationRequestStatus CancellationRequestStatus { get; set; }
    public string? CancellationRequestNote { get; set; }
    public DateTime? CancellationRequestedAt { get; set; }
    public string? CancellationRejectNote { get; set; }
    public DateTime? CancellationRejectedAt { get; set; }
    public string? AssignedTo { get; set; }
    public DateTime? AssignedAt { get; set; }
    public required string CreatedBy { get; set; }
    public DateOnly? DueDate { get; set; }
    public DateOnly? ScheduledDate { get; set; }
    public string? Note { get; set; }
    public string? ReviewNote { get; set; }
    public string? ReportNote { get; set; }

    /// <summary>What the Manager plans to bring — free text, set on create and PATCH (drift FR-3).</summary>
    public string? MaterialsNote { get; set; }

    /// <summary>What the assigned engineer actually used — free text, set on complete (drift FR-3).</summary>
    /// <remarks>A separate field from <see cref="MaterialsNote"/> so the report never overwrites the plan.</remarks>
    public string? MaterialsUsed { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public uint Version { get; set; }
}

public class WorkOrderFault : ICommuneScoped, IAudited
{
    public required string WorkOrderId { get; set; }
    public required string FaultId { get; set; }
    public required string CommuneId { get; set; }
    public DateTime LinkedAt { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public InspectionOutcome? InspectionOutcome { get; set; }
}

/// <summary>Ordered survey targets; access through the scoped parent work order.</summary>
public class WorkOrderSegment : ICommuneScoped, IAudited
{
    public required string WorkOrderId { get; set; }
    public int Position { get; set; }
    public required string SegmentId { get; set; }
    public required string CommuneId { get; set; }
}

/// <summary>
/// One pole a <c>pole_gps_update</c> order was created for (drift WO-POLE-GPS PG-2), and what the engineer reported for it.
/// Access through the scoped parent work order.
/// </summary>
/// <remarks>
/// The reported position stays HERE until a manager verifies the order (PG-10…PG-12): only then does it reach <c>pole.geom</c>.
/// A report is latitude, longitude and time together; its accuracy and lamp state may be null. A pole that had a position may instead be
/// reported with time and lamp state only (PG-24). A later <c>complete</c> replaces all of it.
/// </remarks>
public class WorkOrderPoleTarget : ICommuneScoped, IAudited
{
    public required string WorkOrderId { get; set; }

    /// <summary>0-based, the order the manager sent <c>pole_ids</c> in.</summary>
    public int Position { get; set; }

    public required string PoleId { get; set; }
    public required string CommuneId { get; set; }

    /// <summary>
    /// The pole had no position when the order was created: the order places it rather than moves it, so its report needs a position. A
    /// pole that had one may be reported with its lamp state only (PG-24). Until PG-23 this flag also limited the lamp state (PG-18).
    /// </summary>
    public bool WasUnlocated { get; set; }

    public double? ReportedLat { get; set; }
    public double? ReportedLng { get; set; }

    /// <summary>NULL inside a report means the source gave no accuracy (PG-14); the report itself is marked by <c>ReportedCapturedAt</c>.</summary>
    public double? ReportedAccuracyM { get; set; }

    /// <summary>When the phone took the fix, as the client says (UTC, microseconds).</summary>
    public DateTime? ReportedCapturedAt { get; set; }

    /// <summary>What the lamp was doing at <see cref="ReportedCapturedAt"/> (PG-17); NULL means not observed — never OFF.</summary>
    public ObservedLampState? ReportedLampState { get; set; }

    /// <summary>PG-25: the report's <c>captured_at</c> is before 00:00 (Asia/Ho_Chi_Minh) of the day the order was created. Flag only; the Manager decides at verify.</summary>
    public bool ReportedBeforeOrder { get; set; }

    /// <summary>Set when the order is verified or cancelled; while NULL no other open order may target the pole (PG-3).</summary>
    public DateTime? ReleasedAt { get; set; }
}

/// <summary>
/// What an engineer saw at the pole (drift PG-17). Not the feeder's electrical <c>lamp_state</c>, and not a <c>fixture_status</c>:
/// "not observed" is an absent value.
/// </summary>
public enum ObservedLampState { On, Off }
