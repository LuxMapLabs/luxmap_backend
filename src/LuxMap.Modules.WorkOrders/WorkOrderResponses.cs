using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Modules.Assets.Maintenance;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.WorkOrders;

public sealed record BatchCreateWorkOrdersResponse(int Count, WorkOrderDetail[] CreatedItems);

/// <summary>A record so a richer view (the agenda, BE-25) can extend it through the copy constructor instead of re-listing fields.</summary>
public record WorkOrderItem
{
    public required string WorkOrderId { get; init; }
    public required string Title { get; init; }
    public required string CommuneId { get; init; }
    public TaskKind TaskKind { get; init; }
    public MaintenanceTarget[] AssetTargets { get; init; } = [];
    public string? SegmentId { get; init; }
    public string? ClusterId { get; init; }
    /// <summary>The work order this one followed up; NULL for the first step of a chain (drift FR-2).</summary>
    public string? ParentWorkOrderId { get; init; }
    /// <summary>The ID of the chain's first work order — the same for every step (drift FR-2).</summary>
    public required string CaseId { get; init; }
    public required string[] FaultIds { get; init; }
    /// <summary>The poles of a pole_gps_update order, in the order they were sent; empty for other kinds (WO-POLE-GPS PG-4).</summary>
    public required string[] PoleIds { get; init; }
    public WorkOrderStatus WoStatus { get; init; }
    public CancellationRequestStatus CancellationRequestStatus { get; init; }
    public string? CancellationRequestNote { get; init; }
    public DateTime? CancellationRequestedAt { get; init; }
    public string? CancellationRejectNote { get; init; }
    public DateTime? CancellationRejectedAt { get; init; }
    public string? AssignedTo { get; init; }
    /// <summary>Display name of <see cref="AssignedTo"/> (drift WO-PEOPLE).</summary>
    public string? AssignedToName { get; init; }
    /// <summary>Who created the order — not necessarily who verified it; see <see cref="VerifiedBy"/>.</summary>
    public required string CreatedBy { get; init; }
    public string? CreatedByName { get; init; }
    /// <summary>
    /// The manager who verified the order, from its <c>verified</c> audit event; NULL unless <c>wo_status</c> is verified, and on a
    /// verified order with no such event (seeded data). Never fall back to the creator.
    /// </summary>
    public string? VerifiedBy { get; init; }
    public string? VerifiedByName { get; init; }
    public double? PriorityScore { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public DateOnly? DueDate { get; init; }
    public DateOnly? ScheduledDate { get; init; }
    /// <summary>The last <c>complete</c>; cleared again by <c>return</c>. NULL on an order that was never completed (drift WOS-1).</summary>
    public DateTime? CompletedAt { get; init; }
    /// <summary>When the order reached <c>verified</c> or <c>cancelled</c>.</summary>
    public DateTime? ClosedAt { get; init; }
}

public sealed record WorkOrderDetail : WorkOrderItem
{
    public IotInspectionReportItem[] InspectionReports { get; init; } = [];
    public WorkOrderFixtureChangeItem[] FixtureChanges { get; init; } = [];
    /// <summary>SELF-SIGNED BE-15, pending FW: ordered survey targets.</summary>
    public string[] SegmentIds { get; init; } = [];
    public string[] MaintenanceIds { get; init; } = [];
    public string? Note { get; init; }
    public string? ReviewNote { get; init; }
    /// <summary>Server time of the most recent return for revision, or null. Compare with evidence upload time.</summary>
    public DateTime? LastReturnedAt { get; init; }
    public string? ReportNote { get; init; }
    public string? MaterialsNote { get; init; }
    public string? MaterialsUsed { get; init; }
    public DateTime? AssignedAt { get; init; }
    public DateTime? StartedAt { get; init; }
    public bool? AssigneeEligible { get; init; }
    public required string[] AllowedActions { get; init; }
    public required WorkOrderFaultDetail[] Faults { get; init; }

    /// <summary>
    /// What the engineer reported at the last <c>complete</c> of a pole_gps_update order, in <c>pole_ids</c> order (PG-11). Not yet in
    /// the GIS: <c>verify</c> writes it there (PG-12).
    /// </summary>
    public WorkOrderPoleLocation[] PoleLocations { get; init; } = [];

    /// <summary>
    /// The poles of a pole_gps_update order that may report an <c>observed_lamp_state</c>, in <c>pole_ids</c> order: every pole of the
    /// order since PG-23 (PG-18 limited it to poles without a position). Kept so clients that read it need no change. Empty for other kinds.
    /// </summary>
    public string[] LampStatePoleIds { get; init; } = [];

    /// <summary>
    /// The poles of a pole_gps_update order that had a position when it was created, in <c>pole_ids</c> order: these may be reported with
    /// their lamp state only, no position (PG-24). Empty for other kinds.
    /// </summary>
    public string[] GpsOptionalPoleIds { get; init; } = [];

    /// <summary>
    /// The lamp-only reports of the last <c>complete</c> (PG-24), in <c>pole_ids</c> order. Apart from <see cref="PoleLocations"/>, whose
    /// position stays required, so a client that predates PG-24 still reads the order.
    /// </summary>
    public WorkOrderPoleLampReport[] PoleLampReports { get; init; } = [];

    /// <summary>The PDFs handed to the engineer, oldest first (PG-9).</summary>
    public WorkOrderAttachmentItem[] Attachments { get; init; } = [];
}

/// <param name="AccuracyM">Null when the phone's source gave none, e.g. a gallery photo's EXIF (PG-14) — "unknown", not "exact".</param>
/// <param name="ObservedLampState">Null when the engineer did not observe the lamp (PG-17) — "not recorded", not OFF.</param>
/// <param name="CapturedBeforeOrder">PG-25: <c>captured_at</c> is before the day the order was created (Asia/Ho_Chi_Minh). A flag for the Manager, not a refusal.</param>
public sealed record WorkOrderPoleLocation(string PoleId, double Lat, double Lng, double? AccuracyM, DateTime CapturedAt,
    ObservedLampState? ObservedLampState, bool CapturedBeforeOrder);

/// <summary>PG-24: a pole reported with its lamp state only; its position is the one it already had.</summary>
/// <param name="CapturedBeforeOrder">PG-25, as on <see cref="WorkOrderPoleLocation"/>.</param>
public sealed record WorkOrderPoleLampReport(string PoleId, DateTime CapturedAt, ObservedLampState ObservedLampState, bool CapturedBeforeOrder);

/// <param name="DownloadUrl">Relative path through the API, never presigned (BE-11 rule 1).</param>
public sealed record WorkOrderAttachmentItem(string AttachmentId, string FileName, long ByteCount, DateTime UploadedAt, string DownloadUrl);

public sealed record WorkOrderLocation(double Lat, double Lng);
/// <param name="OriginNodeId">IoT only, like <c>FaultItem</c>: the device, its feeder and cabinet, the anomaly code,
/// and when the device recovered by itself. Null on every CV / field fault.</param>
public sealed record WorkOrderFaultDetail(string FaultId, string? PoleId, string? SegmentId,
    WorkOrderLocation Location, FaultType FaultType, FaultStatus FaultStatus, Severity Severity,
    InspectionOutcome? InspectionOutcome, string? OriginNodeId, string? FeederId, string? CabinetId,
    string? IotAnomalyCode, DateTime? RecoveredAt);
public sealed record WorkOrderAssignee(string UserId, string FullName);
