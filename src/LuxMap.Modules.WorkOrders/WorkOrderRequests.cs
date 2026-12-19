using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using LuxMap.Modules.WorkOrders.Entities;

namespace LuxMap.Modules.WorkOrders;

public sealed class BatchCreateWorkOrdersRequest
{
    // Element validation belongs to CreateCore so business errors retain their batch index.
    [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever]
    public CreateWorkOrderRequest[]? Items { get; init; }
}

public sealed class CreateWorkOrderRequest
{
    [Required] public TaskKind? TaskKind { get; init; }
    [Required, StringLength(200, MinimumLength = 1)] public string Title { get; init; } = null!;
    private string[]? faultIds;
    [JsonIgnore] public bool HasFaultIds { get; private set; }
    public string[]? FaultIds { get => faultIds; init { faultIds = value; HasFaultIds = true; } }
    private string? segmentId;
    [JsonIgnore] public bool HasSegmentId { get; private set; }
    public string? SegmentId { get => segmentId; init { segmentId = value; HasSegmentId = true; } }
    /// <summary>SELF-SIGNED BE-15: ordered survey routes; commune_id is the explicit anchor.</summary>
    private string[]? segmentIds;
    [JsonIgnore] public bool HasSegmentIds { get; private set; }
    public string[]? SegmentIds { get => segmentIds; init { segmentIds = value; HasSegmentIds = true; } }
    /// <summary>WO-POLE-GPS PG-2: the poles of a pole_gps_update order, all on <see cref="SegmentId"/>; forbidden for other kinds.</summary>
    private string[]? poleIds;
    [JsonIgnore] public bool HasPoleIds { get; private set; }
    public string[]? PoleIds { get => poleIds; init { poleIds = value; HasPoleIds = true; } }
    public JsonElement AssetTargets { get; init; }
    public string? AssignedTo { get; init; }
    public DateOnly? DueDate { get; init; }
    public DateOnly? ScheduledDate { get; init; }
    public string? Note { get; init; }
    public string? MaterialsNote { get; init; }
    public JsonElement WorkOrderId { get; init; }
    public JsonElement CommuneId { get; init; }
    public JsonElement WoStatus { get; init; }
    public JsonElement ClusterId { get; init; }
    public JsonElement PriorityScore { get; init; }
}

public sealed class PatchWorkOrderRequest
{
    public JsonElement Title { get; init; }
    public JsonElement DueDate { get; init; }
    public JsonElement ScheduledDate { get; init; }
    public JsonElement MaterialsNote { get; init; }
    public JsonElement CommuneId { get; init; }
    public JsonElement WoStatus { get; init; }
    public JsonElement AssignedTo { get; init; }
    public JsonElement FaultIds { get; init; }
    public JsonElement TaskKind { get; init; }
    public JsonElement SegmentId { get; init; }
    public JsonElement SegmentIds { get; init; }
    public JsonElement PoleIds { get; init; }
    public JsonElement AssetTargets { get; init; }
}

public sealed class AssignWorkOrderRequest
{
    public JsonElement AssignedTo { get; init; }

    /// <summary>Optional new due date, applied with the (re)assignment in one step. Absent keeps it; null clears it (drift CR-7).</summary>
    public JsonElement DueDate { get; init; }

    /// <summary>Optional new working day, applied with the (re)assignment in one step. Absent keeps it; null clears it (drift CR-7).</summary>
    public JsonElement ScheduledDate { get; init; }
}

public sealed class CompleteWorkOrderRequest
{
    public JsonElement FixtureChanges { get; init; }
    [Required] public string ReportNote { get; init; } = null!;
    public string? MaterialsUsed { get; init; }
    public JsonElement FaultOutcomes { get; init; }

    /// <summary>WO-POLE-GPS PG-10: the positions taken on site; required for pole_gps_update, forbidden otherwise.</summary>
    public JsonElement PoleLocations { get; init; }

    /// <summary>When the work was actually finished, for a step sent later from the offline queue (BE-43 D-6). Defaults to now.</summary>
    public DateTime? PerformedAt { get; init; }
}

/// <summary>Optional body of <c>POST /work-orders/{id}/start</c>; sending none starts it now.</summary>
public sealed class StartWorkOrderRequest
{
    /// <summary>When the work actually started, for a step sent later from the offline queue (BE-43 D-6). Defaults to now.</summary>
    public DateTime? PerformedAt { get; init; }
}

/// <summary>Body of <c>POST /work-orders/{id}/follow-up</c>; the targets come from the parent (drift FR-2).</summary>
public sealed class FollowUpWorkOrderRequest
{
    public JsonElement AssetTargets { get; init; }
    [Required] public TaskKind? TaskKind { get; init; }
    /// <summary>Defaults to the parent's title.</summary>
    [StringLength(200, MinimumLength = 1)] public string? Title { get; init; }
    /// <summary>
    /// A subset of the faults the parent carries, to split the next step; defaults to all of them. An inspection carries
    /// its fault_present faults excluding active iot_measurement_fault reports; a survey the open faults on the poles its accepted result found out / dim (drift WSC-2).
    /// </summary>
    public string[]? FaultIds { get; init; }
    public string? AssignedTo { get; init; }
    public DateOnly? DueDate { get; init; }
    public DateOnly? ScheduledDate { get; init; }
    public string? Note { get; init; }
    public string? MaterialsNote { get; init; }
}

public sealed class RequestCancellationRequest
{
    public string? Reason { get; init; }
}

public sealed class RejectCancellationRequest
{
    public string? RejectReason { get; init; }
}

public sealed class ReviewWorkOrderRequest
{
    public string? Note { get; init; }
}

public sealed class FaultOutcomeRequest
{
    public string FaultId { get; init; } = null!;
    public InspectionOutcome? Outcome { get; init; }
    private string? diagnosis;
    private string? diagnosisNote;
    public string? Diagnosis { get => diagnosis; init { diagnosis = value; DiagnosisProvided = true; } }
    public string? DiagnosisNote { get => diagnosisNote; init { diagnosisNote = value; DiagnosisNoteProvided = true; } }
    [JsonIgnore] public bool DiagnosisProvided { get; private set; }
    [JsonIgnore] public bool DiagnosisNoteProvided { get; private set; }
}

/// <summary>One position an engineer took at a pole (WO-POLE-GPS PG-10). Nullable members so an omitted value is missing, not 0.</summary>
/// <param name="ObservedLampState">
/// The lamp at <paramref name="CapturedAt"/> (PG-17): absent or null = not observed. Any pole of the order may carry one (PG-23).
/// A pole in <c>gps_optional_pole_ids</c> may leave out <c>lat</c>, <c>lng</c> and <c>accuracy_m</c> when it carries a state (PG-24).
/// </param>
public sealed record PoleLocationReport(string? PoleId, double? Lat, double? Lng, double? AccuracyM, DateTime? CapturedAt,
    ObservedLampState? ObservedLampState = null);
