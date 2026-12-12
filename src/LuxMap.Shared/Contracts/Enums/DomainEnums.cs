namespace LuxMap.Shared.Contracts.Enums;

// Contract v1.1 section 1 — FROZEN. Web and mobile already hardcode these values.
// Do not add values, do not rename, do not switch to int.
// The wire strings are produced by LuxMapJsonOptions (SnakeCaseLower) and every single value is
// pinned by DomainEnumSerializationTests.

/// <summary>fixture_status : normal | dim | out | unknown</summary>
public enum FixtureStatus
{
    Normal,
    Dim,
    Out,

    /// <summary>The latest sweep did not cover this pole. NOT a fault — never fold into <see cref="Out"/>.</summary>
    Unknown,
}

/// <summary>power_source : grid</summary>
/// <remarks>
/// ⚠️ <b>One value, on purpose.</b> Solar lighting left the project scope on 22/09/2026, so
/// <c>solar</c> was removed rather than left declared-and-unused: an enum value nothing can produce
/// is a value a later ticket will assume it may write, and the CHECK constraint would have let it.
/// The enum stays as an enum rather than collapsing to a constant because the Contract publishes
/// <c>power_source</c> as a field and the wire shape must not change.
/// <para>
/// The BATTERY side of the project did NOT go with it: IoT still measures runtime and
/// <c>runtime_decline</c> is still a valid <see cref="FaultType"/> — a grid lamp's burn hours can
/// decline too. Only the solar LAMP is gone.
/// </para>
/// </remarks>
public enum PowerSource
{
    Grid,
}

/// <summary>fixture_type : led_road_lamp</summary>
/// <remarks>See <see cref="PowerSource"/> — <c>solar_all_in_one</c> left with the same decision.</remarks>
public enum FixtureType
{
    LedRoadLamp,
}

/// <summary>fault_type : lamp_out | lamp_dim | segment_outage | node_offline | runtime_decline</summary>
public enum FaultType
{
    LampOut,
    LampDim,
    SegmentOutage,
    NodeOffline,
    RuntimeDecline,
    VoltageAnomaly,
    CurrentAnomaly,
    IotHardwareFault,
}

/// <summary>fault_status : detected | confirmed | rejected | in_progress | resolved | verified</summary>
public enum FaultStatus
{
    Detected,
    Confirmed,
    Rejected,
    InProgress,
    Resolved,
    Verified,
}

/// <summary>severity : low | medium | high | critical</summary>
public enum Severity
{
    Low,
    Medium,
    High,
    Critical,
}

/// <summary>
/// source_channel : cv | iot | field_report — <em>which channel detected it</em>.
/// The v1.0 value <c>manual</c> was dropped and must not come back.
/// </summary>
public enum SourceChannel
{
    Cv,
    Iot,
    FieldReport,
}

/// <summary>The source of a pole's current classification, including verified repairs.</summary>
public enum PoleStatusSourceChannel
{
    Cv,
    Iot,
    FieldReport,
    Repair,
}

/// <summary>
/// data_source : field | public_imagery | calibration_rig | simulated — <em>where the data came
/// from</em>. A different axis from <see cref="SourceChannel"/>; one record carries both at once.
/// </summary>
public enum DataSource
{
    /// <summary>Reserved for later — Branch C produces no records with this value.</summary>
    Field,
    PublicImagery,
    CalibrationRig,
    Simulated,
}

/// <summary>wo_status : open | assigned | in_progress | done | verified | cancelled</summary>
public enum WorkOrderStatus
{
    Open,
    Assigned,
    InProgress,
    Done,
    Verified,
    Cancelled,
}

/// <summary>node_role : segment_controller</summary>
/// <remarks>
/// <c>sampled_fixture</c> REMOVED (drift "BE-14 / IoT", I-1, 28/09/2026): the project installs no
/// device on individual poles, only one per main cabinet. The remaining name is kept although the
/// device switches feeders rather than a segment (I-7), so the front end does not change. Same
/// reasoning as <see cref="PowerSource"/> in v1.6: a value nothing produces is removed, not left.
/// </remarks>
public enum NodeRole
{
    SegmentController,
}

/// <summary>node_status : online | offline | never_reported</summary>
public enum NodeStatus
{
    Online,
    Offline,
    NeverReported,
}

/// <summary>road_class : inter_commune | inter_village</summary>
public enum RoadClass
{
    InterCommune,
    InterVillage,
}

/// <summary>topology_source : verified | inferred — drift TOPO-INFER TI-1 (SELF-SIGNED, not yet in Contract section 1).</summary>
/// <remarks>
/// Where an electrical relation came from: a pole on a feeder (<c>pole.feeder_source</c>) or a feeder leaving a cabinet
/// (<c>feeder.cabinet_source</c>). <c>verified</c> = confirmed by the commune / EVN or by dusk video (the lamps switched on
/// together); <c>inferred</c> = deduced from where the cabinet and the poles stand. No relation is <c>null</c>, never a
/// third value. Nothing ever becomes <c>verified</c> by default (TI-2).
/// </remarks>
public enum TopologySource
{
    Verified,
    Inferred,
}

/// <summary>warranty_status : active | expiring | expired | unknown — drift BE-31 W-1 (SELF-SIGNED, not yet in Contract section 1).</summary>
/// <remarks>
/// Worked out when read, from the <c>warranty_expiry</c> of a fixture IN SERVICE, cabinet or IoT node against today's date in the communes' zone —
/// never stored (D-R16). <c>unknown</c> = no expiry on record, or no lamp in service: it must never read as "still covered".
/// The rule itself lives in ONE place, <see cref="LuxMap.Shared.Contracts.Warranty.WarrantyWindow"/>.
/// </remarks>
public enum WarrantyStatus
{
    Active,
    Expiring,
    Expired,
    Unknown,
}
