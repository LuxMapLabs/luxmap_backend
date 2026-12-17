using LuxMap.Modules.Assets.Photos;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.Map.Features;

/// <summary>
/// <c>GET /map/poles/{pole_id}</c> — everything the pole screen draws, in ONE request (Contract 5.1,
/// shape of <c>mock-pole-detail.json</c>). BE-20, <b>SELF-SIGNED, provisional until FW</b>: the places
/// where this differs from the Contract are listed in <c>docs/contract-drift.md</c> (BE-20).
/// </summary>
/// <remarks>
/// <c>data_source</c>, <c>external_ref</c> and <c>feeder_id</c> are NOT emitted, same as the map layer.
/// </remarks>
public sealed record PoleMapDetail
{
    public bool IsOwned { get; init; }
    public string? Material { get; init; }
    public string? MaterialOther { get; init; }
    public double? HeightM { get; init; }
    public double? CrossSectionSizeMm { get; init; }
    public string? CrossSectionShape { get; init; }
    public string? CrossSectionShapeOther { get; init; }


    /// <summary>Later of visible completed repair time and recorded pole maintenance time; UTC, or null.</summary>
    public DateTime? LastMaintainedAt { get; init; }

    /// <summary>The repair that supplied LastMaintainedAt; null when maintenance wins or there is no history.</summary>
    public string? LastMaintenanceWorkOrderId { get; init; }

    /// <summary>repair or maintenance according to the winning source; null when neither exists.</summary>
    public LuxMap.Modules.Assets.Maintenance.PoleMaintenanceSource? LastMaintenanceSource { get; init; }


    public FeederPowerState PowerState { get; init; }
    public IReadOnlyList<PoleAssetPhotoItem> AssetPhotos { get; init; } = [];

    public required string PoleId { get; init; }
    public required string? SegmentId { get; init; }
    public required string? SegmentName { get; init; }
    public required string CommuneId { get; init; }
    /// <summary><c>null</c> for a pole known from the books that has no position yet (POLE-GEOM-NULL G-3).</summary>
    public required PoleMapLocation? Location { get; init; }

    /// <summary>The lamp in use; <c>null</c> when the pole has no active fixture.</summary>
    public PoleMapFixture? Fixture { get; init; }

    /// <summary>The fitting in service as a list — at most one since ONE-FIXTURE (drift OF-1); <see cref="Fixture"/> is its first item. Empty when none.</summary>
    public IReadOnlyList<PoleMapFixture> Fixtures { get; init; } = [];

    public required PoleMapStatus CurrentStatus { get; init; }

    /// <summary>
    /// Always <c>null</c>: IoT devices sit at the feeder cabinet, never on a pole (drift I-1/I-8).
    /// Kept so the key the front end already reads still exists.
    /// </summary>
    public PoleMapIotNode? IotNode { get; init; }

    /// <summary>
    /// The newest baseline of the pole's current lamp (the one created last of the per-direction
    /// baselines below), or <c>null</c> when none exists yet. A pole can have two baselines — one per
    /// travel direction — so prefer <see cref="LuminanceBaselines"/>.
    /// </summary>
    public PoleMapBaseline? LuminanceBaseline { get; init; }

    /// <summary>ADDITIVE: the newest baseline of the current lamp for each travel direction.</summary>
    public required IReadOnlyList<PoleMapBaseline> LuminanceBaselines { get; init; }

    /// <summary>Newest 30 published points, oldest first. Includes <c>unknown</c> points (pole not observed).</summary>
    public required IReadOnlyList<PoleMapHistoryPoint> LuminanceHistory { get; init; }

    /// <summary>
    /// ADDITIVE (LUX-BASELINE D-13): the newest STATIONARY baseline of the current lamp (lux measured standing under the lamp),
    /// or null before enough survey nights. Kept apart from <see cref="LuminanceBaselines"/>: the two methods never share a median.
    /// </summary>
    public PoleMapStationaryBaseline? StationaryLuminanceBaseline { get; init; }

    /// <summary>ADDITIVE (LUX-BASELINE D-13): newest 30 verdicts on stationary readings, oldest first.</summary>
    public IReadOnlyList<PoleMapStationaryPoint> StationaryLuminanceHistory { get; init; } = [];

    /// <summary>
    /// Always empty: runtime is measured per feeder, not per pole (drift I-9), and no per-pole series
    /// exists. Kept as an array so the key the front end reads is still a list.
    /// </summary>
    public required IReadOnlyList<PoleMapRuntimePoint> RuntimeHistory { get; init; }

    /// <summary>Open faults (<c>FaultStatusSets.Open</c>), most severe first.</summary>
    public required IReadOnlyList<PoleMapOpenFault> OpenFaults { get; init; }

    public IReadOnlyList<PoleMapRepairPhoto> RepairPhotos { get; init; } = [];

    /// <summary>Representative frames of published passes the caller may open, newest first, at most 10.</summary>
    public required IReadOnlyList<PoleMapFrame> RecentFrames { get; init; }

    /// <summary>The free-text note on this spot (POLE-NOTE), the same text as the inventory's; <c>null</c> when none.</summary>
    public string? Note { get; init; }
}

public sealed record PoleMapLocation(double Lat, double Lng);

public sealed record PoleMapFixture
{
    public double? RatedLifetimeHours { get; init; }
    public double? TotalOnHours { get; init; }
    public double? RemainingLifetimeHours => RatedLifetimeHours - TotalOnHours;
    public DateTime? RuntimeTrackedFrom { get; init; }
    public DateTime? RuntimeUpdatedAt { get; init; }
    public FeederPowerState PowerState { get; init; }
    public required string FixtureId { get; init; }
    public FixtureType FixtureType { get; init; }
    public PowerSource PowerSource { get; init; }
    public string? Manufacturer { get; init; }
    public string? LampModel { get; init; }
    public string? LampCode { get; init; }
    public int LampWatt { get; init; }
    public int LampCount { get; init; }
    public DateOnly InstallDate { get; init; }

    /// <summary><c>null</c> = warranty expiry unknown, which must read differently from "still covered" (D-R16).</summary>
    public DateOnly? WarrantyExpiry { get; init; }

    /// <summary>From <see cref="WarrantyExpiry"/> and today in the communes' zone (BE-31, drift W-1).</summary>
    public WarrantyStatus WarrantyStatus { get; init; } = WarrantyStatus.Unknown;

    /// <summary>The fitting's own note (FIXTURE-NOTE); <c>null</c> when none. The pole's note is the top-level <c>note</c>.</summary>
    public string? Note { get; init; }
}

/// <summary>
/// <c>unknown</c> with no timestamp or source when the pole has no classification.
/// </summary>
public sealed record PoleMapStatus
{
    public FixtureStatus FixtureStatus { get; init; }
    public double? StatusConfidence { get; init; }

    /// <summary>Observation time, including repair completion for a newly published repair.</summary>
    public DateTime? DeterminedAt { get; init; }

    /// <summary>Source of the classification, or null when there is no recorded source.</summary>
    public PoleStatusSourceChannel? SourceChannel { get; init; }

    /// <summary>The repair behind the current classification, if the caller can see the order.</summary>
    public string? WorkOrderId { get; init; }
}

public sealed record PoleMapBaseline
{
    /// <summary>Median relative lux peak of the members (not a ratio, not absolute lux).</summary>
    public double BaselineValue { get; init; }

    /// <summary>Accepted sweeps behind the value — one member per sweep, normally one per night.</summary>
    public int BaselineWindowNights { get; init; }

    /// <summary>The threshold in force NOW (system setting, BE-33): the line to draw. Each history point carries its own.</summary>
    public double DimThresholdRatio { get; init; }

    /// <summary>
    /// <c>null</c>: from Phiếu v1.4 <c>out</c> is decided by the CV ON/OFF call, not by a lux ratio, so
    /// there is no threshold to draw. The key stays so the front end does not break.
    /// </summary>
    public double? OutThresholdRatio { get; init; }

    public DateTime ComputedAt { get; init; }

    /// <summary>ADDITIVE: <c>forward</c> or <c>reverse</c>.</summary>
    public required string Direction { get; init; }
}

public sealed record PoleMapHistoryPoint
{
    public DateTime ObservedAt { get; init; }
    public required string SweepId { get; init; }

    /// <summary>Equal to <see cref="BaselineRatio"/>: the mock's baseline is 1.0, so the two coincide.</summary>
    public double? NormalizedLuminance { get; init; }

    /// <summary>Computed on the backend; <c>null</c> when the pole had no usable baseline or was not observed.</summary>
    public double? BaselineRatio { get; init; }

    public FixtureStatus ClassifiedAs { get; init; }

    /// <summary>
    /// ADDITIVE (BE-33 D-4): the threshold <see cref="ClassifiedAs"/> was decided with — the run's, which may differ from
    /// <c>luminance_baseline.dim_threshold_ratio</c> (the threshold in force now). <c>null</c> when the run recorded none.
    /// </summary>
    public double? DimThresholdRatio { get; init; }

    /// <summary>ADDITIVE: relative lux peak behind the point, <c>null</c> when not observed.</summary>
    public double? PeakLux { get; init; }

    /// <summary>ADDITIVE: why — <c>not_observed</c>, <c>baseline_missing</c>, … .</summary>
    public required IReadOnlyList<string> ReasonCodes { get; init; }
}

public sealed record PoleMapOpenFault
{
    public required string FaultId { get; init; }

    /// <summary>The EFFECTIVE type: the reviewer's override when there is one.</summary>
    public FaultType FaultType { get; init; }

    public Severity Severity { get; init; }
    public FaultStatus FaultStatus { get; init; }
    public double? PriorityScore { get; init; }
}

public sealed record PoleMapRepairPhoto(string FaultId, string WorkOrderId, string EvidenceId,
    DateTime CapturedAt, string ThumbnailUrl, string OriginalUrl);

public sealed record PoleMapFrame
{
    public required string FrameId { get; init; }
    public required string SweepId { get; init; }
    public DateTime CapturedAt { get; init; }

    /// <summary>Relative path through the API, never presigned.</summary>
    public required string ThumbnailUrl { get; init; }

    /// <summary><c>null</c>: frames are not stored with the distance to the pole.</summary>
    public double? DistanceM { get; init; }

    /// <summary><c>null</c>: frames are not stored with a heading.</summary>
    public double? HeadingDeg { get; init; }
}

/// <summary>Contract 5.1 shape of <c>iot_node</c>. Never populated: no device is attached to a pole.</summary>
public sealed record PoleMapIotNode
{
    public required string NodeId { get; init; }
    public NodeStatus NodeStatus { get; init; }
    public DateTime? LastReportAt { get; init; }
}

/// <summary>Contract 5.1 shape of a <c>runtime_history</c> point. Never populated: runtime is per feeder.</summary>
public sealed record PoleMapRuntimePoint
{
    public DateOnly NightOf { get; init; }
    public double RuntimeHours { get; init; }
    public string? OnAt { get; init; }
    public string? OffAt { get; init; }
    public required string Source { get; init; }
}

/// <summary>A pole's stationary baseline (LUX-BASELINE D-9). <c>Stable</c> is false when its members vary more than the NFR allows.</summary>
public sealed record PoleMapStationaryBaseline
{
    public double Value { get; init; }
    public int MemberCount { get; init; }
    public double MemberCv { get; init; }
    public bool Stable { get; init; }
    public DateTime ComputedAt { get; init; }
}

/// <summary>One verdict on a stationary reading, computed on the backend (Contract: clients never derive a ratio).</summary>
public sealed record PoleMapStationaryPoint
{
    public required string LuxId { get; init; }
    public required string PhotoId { get; init; }
    public DateTime MeasuredAt { get; init; }
    public double LuxValue { get; init; }
    public double? BaselineRatio { get; init; }
    public FixtureStatus ClassifiedAs { get; init; }
    public double DimThresholdRatio { get; init; }
    public double? ExpectedRatio { get; init; }
    public required IReadOnlyList<string> ReasonCodes { get; init; }
}
