using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.Faults;

/// <summary>
/// One row of <c>GET /faults</c> — the 18 keys of Contract section 5.4, in that order, plus
/// <c>review_note</c> and <c>allowed_actions</c> (BE-19 D-6/D-7) and <c>needs_inspection</c> (WSR-7). Every key always present.
/// </summary>
/// <remarks>
/// <c>commune_id</c> is deliberately absent: section 5.4 does not list it and the mock does not carry
/// it. BE-19 and BE-41 answer with this same shape.
/// </remarks>
public record FaultItem
{
    public required string FaultId { get; init; }
    public string? PoleId { get; init; }
    public string? FixtureId { get; init; }
    public string? SegmentId { get; init; }
    public required FaultLocation Location { get; init; }
    public FaultType FaultType { get; init; }
    public FaultStatus FaultStatus { get; init; }
    public Severity Severity { get; init; }
    public SourceChannel SourceChannel { get; init; }
    public DataSource DataSource { get; init; }
    public double? PriorityScore { get; init; }
    public double? StatusConfidence { get; init; }
    public string? ClusterId { get; init; }
    public DateTime DetectedAt { get; init; }

    /// <summary>
    /// When the fault was accepted as real, i.e. when it started waiting for repair; <c>null</c> until then. <c>detected_at</c> is when
    /// it was seen, which can be days earlier.
    /// </summary>
    public DateTime? ConfirmedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public string? WorkOrderId { get; init; }
    public string? Note { get; init; }
    public string? ReportedBy { get; init; }

    /// <summary>The Manager's latest review note; <c>note</c> stays the reporter's words (BE-19 D-6).</summary>
    public string? ReviewNote { get; init; }

    /// <summary>
    /// What the caller may do now — <c>confirm</c>, <c>reject</c>, <c>reclassify</c>, <c>set_severity</c>,
    /// <c>edit_note</c>. Empty for every role but the Manager. Advisory: a race can still answer 409.
    /// </summary>
    public required string[] AllowedActions { get; init; }

    /// <summary>
    /// The fault is open, comes from a QR report and no verified inspection found it present, so <c>POST /work-orders</c>
    /// refuses a repair with <c>INSPECTION_REQUIRED</c>. A follow-up from a survey that saw the failure is exempt (WSR-5).
    /// </summary>
    public required bool NeedsInspection { get; init; }

    public string? OriginNodeId { get; init; }
    public string? FeederId { get; init; }
    public string? CabinetId { get; init; }
    public string? IotAnomalyCode { get; init; }
    public DateTime? RecoveredAt { get; init; }
    public FaultAdminReportState? AdminReport { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InspectionReportReference[]? InspectionReports { get; init; }

    /// <summary>Code of the lamp named by <c>fixture_id</c>, retired or not; <c>null</c> without a lamp or a code.</summary>
    public string? LampCode { get; init; }
}

/// <summary><c>location{lat,lng}</c> — EPSG:4326 degrees.</summary>
public sealed record FaultLocation(double Lat, double Lng);

/// <summary>
/// <c>POST /faults</c> answer (Contract 5.4): the full item plus the <c>client_op_id</c> it was sent with, so an
/// offline queue can match the reply to the report it sent. 201 when created, 200 for a replay.
/// </summary>
public sealed record ReportedFault : FaultItem
{
    public required string ClientOpId { get; init; }
}
