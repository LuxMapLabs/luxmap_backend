using System.ComponentModel.DataAnnotations;
using LuxMap.Modules.Assets.Photos;
using System.Net;
using System.Text.Json;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;

namespace LuxMap.Modules.Assets.Crud;

/// <summary>
/// Request bodies for asset CRUD (BE-12a).
/// </summary>
/// <remarks>
/// ⚠️ REQUEST shapes only. What a GET returns for one asset is <b>BE-12b</b>, still waiting on
/// review, which is why every write here answers <c>201</c> with a <c>Location</c> header or
/// <c>204</c> rather than echoing an entity — publishing a response shape now would pre-empt that
/// decision, and unpublishing one is far harder than publishing it late.
/// <para>
/// Display ids are absent from every body on purpose. Contract section 0.4: the client never invents
/// one, the database sequence does.
/// </para>
/// </remarks>
public sealed class CreateSegmentRequest
{
    /// <summary>The authority's own inventory code. Optional — assets traced from imagery have none.</summary>
    [MaxLength(64)]
    public string? ExternalRef { get; init; }

    [Required]
    [MaxLength(256)]
    public string? SegmentName { get; init; }

    [Required]
    public RoadClass? RoadClass { get; init; }

    /// <summary>
    /// Metres, DECLARED. Never recomputed from the geometry — see <c>RoadSegment.LengthM</c>. Optional only for a segment without a route
    /// (ASSET-SEGMENT-LENGTH-NULL): required (≥ 1) whenever the segment has one. Decided in the service because it depends on the geometry.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int? LengthM { get; init; }

    /// <summary>
    /// WKT <c>LINESTRING</c> in EPSG:4326, longitude first. Optional (ROAD-SEGMENT-GEOM-NULL RG-2): absent or <c>null</c> creates a segment
    /// that has no drawn route yet — the books know it, nobody has walked it. A blank or malformed value is still a 400.
    /// </summary>
    public string? GeomWkt { get; init; }

    [Required]
    [MaxLength(32)]
    public string? CommuneId { get; init; }

    [Required]
    public DataSource? DataSource { get; init; }

    /// <summary>
    /// Unordered set of at most 2000 pole ids. Absent keeps membership on PUT (empty on POST);
    /// [] detaches visible poles on PUT; explicit null is invalid. Array order is never stored.
    /// </summary>
    public JsonElement PoleIds { get; init; }

    /// <summary>Validate before database lookups, retaining whether the key was present.</summary>
    public (bool Present, IReadOnlyList<string> Ids) ReadPoleIds() => SegmentPoleIds.Read(PoleIds);
}

public sealed record CreateFeederRequest
{
    [MaxLength(64)]
    public string? ExternalRef { get; init; }

    [Required]
    [MaxLength(256)]
    public string? FeederName { get; init; }

    [Required]
    [MaxLength(32)]
    public string? CommuneId { get; init; }

    /// <summary>
    /// Optional WKT <c>LINESTRING</c>. Branch C surveyed no cable routes; blank beats invented. Stored only: no map layer or cabinet
    /// diagram draws it (FEEDER-GEOM-1), and the asset workbook does not carry it (WB-21).
    /// </summary>
    public string? GeomWkt { get; init; }

    /// <summary>The cabinet this circuit leaves from (CAB-2), in the feeder's own commune. Optional.</summary>
    [MaxLength(32)]
    public string? CabinetId { get; init; }

    /// <summary>
    /// Provenance of the feeder → cabinet relation (TOPO-INFER D-10): <c>verified</c> | <c>inferred</c>. Same rule as a pole's
    /// <c>feeder_source</c>: absent = <c>inferred</c> for a new or moved cabinet, KEEP when it stays.
    /// </summary>
    public JsonElement CabinetSource { get; init; }
}

/// <summary>A main electrical cabinet (CAB-1). <c>commune_id</c> from the body, checked against scope.</summary>
public sealed class CreateCabinetRequest
{
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement InstallDate { get; init; }
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement ManagingUnit { get; init; }
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement RatedCapacityKva { get; init; }
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement MaintenanceIntervalMonths { get; init; }
    public DateOnly? WarrantyExpiry { get; init; }

    [MaxLength(64)]
    public string? ExternalRef { get; init; }

    [Required]
    [MaxLength(256)]
    public string? CabinetName { get; init; }

    [Required]
    [MaxLength(32)]
    public string? CommuneId { get; init; }

    /// <summary>The road segment the cabinet stands beside; absent or null when not recorded. An unknown or hidden segment is a 404.</summary>
    [MaxLength(32)]
    public string? SegmentId { get; init; }

    /// <summary>The segment id, or <c>null</c>. Blank is a 400 — never silently read as "no segment".</summary>
    public string? ReadSegmentId() => SegmentId is { } id && string.IsNullOrWhiteSpace(id)
        ? throw OptionalJson.Invalid("segment_id")
        : SegmentId;

    /// <summary>WKT <c>POINT</c> in EPSG:4326, longitude first. Required — a cabinet is somewhere.</summary>
    [Required]
    public string? GeomWkt { get; init; }

    [Required]
    public DataSource? DataSource { get; init; }
}

public sealed class CreatePoleRequest
{
    /// <summary>Omission preserves the value on PUT; POST defaults to false. Null is invalid.</summary>
    public JsonElement IsOwned { get; init; }
    /// <summary>Free text, trimmed, max 128 characters. Omitted PUT preserves; null/blank clears.</summary>
    public JsonElement Material { get; init; }
    /// <summary>Positive finite height in metres. Omitted PUT preserves; null clears.</summary>
    public JsonElement HeightM { get; init; }
    /// <summary>Positive finite base-body width in mm: diameter for round, side for square, across flats for polygon.</summary>
    public JsonElement CrossSectionSizeMm { get; init; }
    /// <summary>Free text, trimmed, max 128 characters. Omitted PUT preserves; null/blank clears.</summary>
    public JsonElement CrossSectionShape { get; init; }


    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement InstallDate { get; init; }
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement ManagingUnit { get; init; }

    [MaxLength(64)]
    public string? ExternalRef { get; init; }

    /// <summary>
    /// The pole's road segment. OPTIONAL since POLE-SEGMENT-NULL (D-2): absent or <c>null</c> creates a pole that is on no segment yet
    /// ("chưa phân tuyến"), which surveys do not visit until it is given one. A blank string is a 400, and an id that does not
    /// exist (or is out of the caller's scope) is a 404 as before.
    /// </summary>
    [MaxLength(32)]
    public string? SegmentId { get; init; }

    /// <summary>The segment id, or <c>null</c> when the pole has none. Blank is a 400 — never silently read as "no segment".</summary>
    public string? ReadSegmentId() => SegmentId is { } id && string.IsNullOrWhiteSpace(id)
        ? throw new LuxMapException(
            ErrorCodes.ValidationFailed,
            HttpStatusCode.BadRequest,
            "segment_id must be a segment id, or null / absent for a pole that is on no segment yet.",
            new Dictionary<string, object?> { ["field"] = "segment_id" })
        : SegmentId;

    /// <summary>Null for a <c>solar_all_in_one</c> pole — it is on no circuit at all.</summary>
    [MaxLength(32)]
    public string? FeederId { get; init; }

    /// <summary>
    /// Taken from the BODY, unlike <c>LuxReading</c> where it is read from the pole.
    /// </summary>
    /// <remarks>
    /// There is nothing here to derive it from. A pole's segment is not a reliable source: a road
    /// with <c>road_class = inter_commune</c> runs BETWEEN communes, so its poles legitimately sit in
    /// a different commune from the segment's owner. The value is checked against the caller's scope
    /// on the way in, and <c>CommuneWriteGuard</c> stands behind that.
    /// </remarks>
    [Required]
    [MaxLength(32)]
    public string? CommuneId { get; init; }

    /// <summary>
    /// WKT <c>POINT</c> in EPSG:4326, longitude first. OPTIONAL since POLE-GEOM-NULL: absent or <c>null</c> creates a pole known only
    /// from the commune's books, with no position yet; its first position comes later from <c>PUT /assets/poles/{id}/location</c>.
    /// A blank or malformed string is still a 400.
    /// </summary>
    public string? GeomWkt { get; init; }

    public bool NearSensitivePoi { get; init; }

    [Required]
    public DataSource? DataSource { get; init; }

    /// <summary>Optional engineer's note on the spot (POLE-NOTE); blank means none, at most 1000 characters.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// Provenance of the pole → feeder relation (TOPO-INFER TI-2): <c>verified</c> | <c>inferred</c>. Optional: absent means
    /// <c>inferred</c> for a new or moved relation and KEEP when the feeder stays; <c>null</c> while a feeder is set, or a label without a feeder, is 400.
    /// </summary>
    public JsonElement FeederSource { get; init; }
}

/// <summary>
/// A lamp installation. <c>commune_id</c> is absent by design — it is copied from the pole.
/// </summary>
public sealed class CreateFixtureRequest
{
    [MaxLength(128)] public string? Manufacturer { get; init; }
    [MaxLength(128)] public string? LampModel { get; init; }
    [MaxLength(64)] public string? LampCode { get; init; }
    [Range(0.000001, 10_000_000)]
    public double? RatedLifetimeHours { get; init; }
    [Required]
    [MaxLength(32)]
    public string? PoleId { get; init; }

    [Required]
    public FixtureType? FixtureType { get; init; }

    [Required]
    public PowerSource? PowerSource { get; init; }

    [Required]
    [Range(1, 10_000)]
    public int? LampWatt { get; init; }

    /// <summary>Identical lamps on the pole, fitted together (LAMP-COUNT). Defaults to 1.</summary>
    [Range(1, 4)]
    public int? LampCount { get; init; }

    [Required]
    public DateOnly? InstallDate { get; init; }

    /// <summary>Set this to retire a lamp; a new row records its replacement.</summary>
    public DateOnly? RemovedDate { get; init; }

    public DateOnly? WarrantyExpiry { get; init; }

    [Required]
    public DataSource? DataSource { get; init; }

    /// <summary>
    /// Free text for a special case (FIXTURE-NOTE), e.g. one lamp in the fitting differs. Trimmed, blank = none,
    /// at most 1000 characters. Fittings are insert-only, so the note is written with the fitting.
    /// </summary>
    public string? Note { get; init; }
}

/// <summary>
/// <c>PUT /assets/fixtures/{id}</c> (FIXTURE-EDIT): corrects a fitting in service that was typed in wrong. A FULL
/// replacement of the fields the record form shows; the pole, <c>removed_date</c> and <c>data_source</c> are not
/// part of it. A real replacement is still retire + record a new fitting.
/// </summary>
public sealed class UpdateFixtureRequest
{
    // Added to PUT after clients shipped (REPAIR-FIXTURE-CHANGES): omitted keeps, null clears, as AM-C2 —
    // an older form that never sends these must not wipe them.
    private string? manufacturer, lampModel, lampCode;
    [MaxLength(128)] public string? Manufacturer { get => manufacturer; set { manufacturer = value; ManufacturerSpecified = true; } }
    [MaxLength(128)] public string? LampModel { get => lampModel; set { lampModel = value; LampModelSpecified = true; } }
    [MaxLength(64)] public string? LampCode { get => lampCode; set { lampCode = value; LampCodeSpecified = true; } }
    [System.Text.Json.Serialization.JsonIgnore] public bool ManufacturerSpecified { get; private set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool LampModelSpecified { get; private set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool LampCodeSpecified { get; private set; }
    private double? ratedLifetimeHours;
    [Range(0.000001, 10_000_000)]
    public double? RatedLifetimeHours
    {
        get => ratedLifetimeHours;
        set { ratedLifetimeHours = value; RatedLifetimeHoursSpecified = true; }
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RatedLifetimeHoursSpecified { get; private set; }
    [Required]
    public FixtureType? FixtureType { get; init; }

    [Required]
    public PowerSource? PowerSource { get; init; }

    [Required]
    [Range(1, 10_000)]
    public int? LampWatt { get; init; }

    [Required]
    [Range(1, 4)]
    public int? LampCount { get; init; }

    [Required]
    public DateOnly? InstallDate { get; init; }

    /// <summary>Absent or <c>null</c> = no warranty on record, as on create.</summary>
    public DateOnly? WarrantyExpiry { get; init; }

    /// <summary>Absent = keep the note; <c>null</c> or blank = clear it; otherwise the same rules as <see cref="PoleNoteInput"/>.</summary>
    public JsonElement Note { get; init; }
}

/// <summary>
/// Bodies of the three asset update endpoints (BE-12). Each is a FULL REPLACEMENT.
/// </summary>
/// <remarks>
/// <b>PUT, not PATCH, and the difference bites.</b> Every writable field is sent every time, and a
/// field left out is not "unchanged" — it is the absent value. On <see cref="UpdatePoleRequest"/> that
/// means omitting <c>feeder_id</c> CLEARS the pole's circuit. A caller wanting to touch only the
/// circuit has <c>PUT /assets/poles/{id}/feeder</c>, which exists for exactly that and distinguishes
/// an absent key from an explicit <c>null</c>.
/// <para>
/// PATCH was the alternative and was rejected for this round: telling "not sent" from "set to null"
/// needs a wrapper type on every nullable field, and the one place that genuinely needs the
/// distinction already has it in <c>SetPoleFeederRequest</c>. Two half-expressive verbs would be
/// worse than one honest one.
/// </para>
/// <para>
/// <b><c>commune_id</c> is absent from all three on purpose.</b> Moving an asset between communes is
/// not an edit, it is a transfer: it changes who may see the row, and it would have to be checked
/// against the caller's scope on BOTH sides — the commune losing the asset and the one gaining it.
/// <c>CommuneWriteGuard</c> does check both (<c>OriginalValues</c> and <c>CurrentValues</c>), so the
/// guard would hold, but the request shape would still be inviting an operation nobody has specified.
/// An asset created in the wrong commune is corrected by deleting and recreating it.
/// </para>
/// <para>
/// No response body — <c>204</c>. What a read returns is still <b>BE-12b</b>.
/// </para>
/// </remarks>
public sealed class UpdateSegmentRequest
{
    /// <summary>The authority's own inventory code, or null. Unique per commune when present.</summary>
    [MaxLength(64)]
    public string? ExternalRef { get; init; }

    [Required]
    [MaxLength(256)]
    public string? SegmentName { get; init; }

    [Required]
    public RoadClass? RoadClass { get; init; }

    /// <summary>
    /// Metres, DECLARED. Never recomputed from the geometry — see <c>RoadSegment.LengthM</c>. Optional only for a segment without a route
    /// (ASSET-SEGMENT-LENGTH-NULL): required (≥ 1) whenever the segment has one. Decided in the service because it depends on the geometry.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int? LengthM { get; init; }

    /// <summary>
    /// WKT <c>LINESTRING</c> in EPSG:4326, longitude first. Required for a segment that already has a route (400 if absent or <c>null</c>:
    /// a route never goes back to "undrawn"); for a segment that has none, absent or <c>null</c> leaves it undrawn and a WKT draws it for the
    /// first time (ROAD-SEGMENT-GEOM-NULL RG-2). Decided in the service because it depends on the stored segment.
    /// </summary>
    public string? GeomWkt { get; init; }

    /// <summary>
    /// ⚠️ Rewriting this rewrites PROVENANCE. Branch C keeps three data sources apart from ingest all
    /// the way to the statistics (CLAUDE.md), so relabelling calibration-rig data as field data would
    /// corrupt a research result rather than fix a typo. It stays writable because an import that set
    /// it wrong has no other remedy once faults reference the asset, and the endpoint is
    /// administrator-only.
    /// </summary>
    [Required]
    public DataSource? DataSource { get; init; }

    /// <summary>
    /// Unordered set of at most 2000 pole ids. Absent keeps membership on PUT (empty on POST);
    /// [] detaches visible poles on PUT; explicit null is invalid. Array order is never stored.
    /// </summary>
    public JsonElement PoleIds { get; init; }

    /// <summary>Validate before database lookups, retaining whether the key was present.</summary>
    public (bool Present, IReadOnlyList<string> Ids) ReadPoleIds() => SegmentPoleIds.Read(PoleIds);
}

/// <summary>Full replacement of a feeder. See <see cref="UpdateSegmentRequest"/> for the shared rules.</summary>
/// <remarks><c>data_source</c> is absent because <c>Feeder</c> does not carry one (BE-09).</remarks>
public sealed record UpdateFeederRequest
{
    [MaxLength(64)]
    public string? ExternalRef { get; init; }

    [Required]
    [MaxLength(256)]
    public string? FeederName { get; init; }

    /// <summary>
    /// Optional WKT <c>LINESTRING</c>. Branch C surveyed no cable routes; blank beats invented. Stored only: no map layer or cabinet
    /// diagram draws it (FEEDER-GEOM-1), and the asset workbook does not carry it (WB-21).
    /// </summary>
    public string? GeomWkt { get; init; }

    /// <summary>
    /// The cabinet (CAB-6). The second field of a full replacement that is KEPT when absent, like a pole's
    /// <c>note</c>: leave the key out to keep it, <c>null</c> to detach the feeder, an id to move it.
    /// </summary>
    /// <remarks>
    /// A feeder form written before cabinets existed must not detach every feeder it renames — and while a
    /// device switches the feeder, detaching it is refused (409), so "absent = clear" would turn every such
    /// rename into an error. Read through <see cref="ReadCabinetId"/>.
    /// </remarks>
    public JsonElement CabinetId { get; init; }

    /// <summary><c>Present = false</c> when the key was not sent; otherwise the id, or <c>null</c> to detach.</summary>
    public (bool Present, string? CabinetId) ReadCabinetId() => CabinetId.ValueKind switch
    {
        JsonValueKind.Undefined => (false, null),
        JsonValueKind.Null => (true, null),
        JsonValueKind.String when CabinetId.GetString() is { Length: > 0 and <= 32 } id => (true, id),
        _ => throw new LuxMapException(
            ErrorCodes.ValidationFailed,
            HttpStatusCode.BadRequest,
            "cabinet_id must be a cabinet id (at most 32 characters), or null to detach the feeder from its cabinet.",
            new Dictionary<string, object?> { ["field"] = "cabinet_id" }),
    };

    /// <summary>
    /// Provenance of the feeder → cabinet relation (TOPO-INFER D-10): <c>verified</c> | <c>inferred</c>. Same rule as a pole's
    /// <c>feeder_source</c>: absent = <c>inferred</c> for a new or moved cabinet, KEEP when it stays.
    /// </summary>
    public JsonElement CabinetSource { get; init; }
}

/// <summary>Full replacement of a cabinet. <c>commune_id</c> is not writable — see <see cref="UpdateSegmentRequest"/>.</summary>
public sealed class UpdateCabinetRequest
{
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement InstallDate { get; init; }
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement ManagingUnit { get; init; }
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement RatedCapacityKva { get; init; }
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement MaintenanceIntervalMonths { get; init; }
    /// <summary>Absent keeps the date; null clears it; otherwise YYYY-MM-DD.</summary>
    public JsonElement WarrantyExpiry { get; init; }

    [MaxLength(64)]
    public string? ExternalRef { get; init; }

    [Required]
    [MaxLength(256)]
    public string? CabinetName { get; init; }

    /// <summary>The road segment the cabinet stands beside. An omitted key keeps the stored value; null clears it.</summary>
    public JsonElement SegmentId { get; init; }

    /// <summary>The value to store, given the stored one. A blank, over-long or non-string value is a 400.</summary>
    public string? ReadSegmentId(string? current) => SegmentId.ValueKind switch
    {
        JsonValueKind.Undefined => current,
        JsonValueKind.Null => null,
        JsonValueKind.String when SegmentId.GetString() is { Length: <= 32 } id && !string.IsNullOrWhiteSpace(id) => id,
        _ => throw OptionalJson.Invalid("segment_id"),
    };

    /// <summary>WKT <c>POINT</c> in EPSG:4326, longitude first.</summary>
    [Required]
    public string? GeomWkt { get; init; }

    /// <summary>⚠️ Provenance — see <see cref="UpdateSegmentRequest.DataSource"/>.</summary>
    [Required]
    public DataSource? DataSource { get; init; }
}

/// <summary>Full replacement of a pole. See <see cref="UpdateSegmentRequest"/> for the shared rules.</summary>
public sealed class UpdatePoleRequest
{
    /// <summary>Omission preserves the value on PUT; POST defaults to false. Null is invalid.</summary>
    public JsonElement IsOwned { get; init; }
    /// <summary>Free text, trimmed, max 128 characters. Omitted PUT preserves; null/blank clears.</summary>
    public JsonElement Material { get; init; }
    /// <summary>Positive finite height in metres. Omitted PUT preserves; null clears.</summary>
    public JsonElement HeightM { get; init; }
    /// <summary>Positive finite base-body width in mm: diameter for round, side for square, across flats for polygon.</summary>
    public JsonElement CrossSectionSizeMm { get; init; }
    /// <summary>Free text, trimmed, max 128 characters. Omitted PUT preserves; null/blank clears.</summary>
    public JsonElement CrossSectionShape { get; init; }


    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement InstallDate { get; init; }
    /// <summary>Nullable register value; omitted PUT keys preserve the stored value, explicit null clears.</summary>
    public JsonElement ManagingUnit { get; init; }

    [MaxLength(64)]
    public string? ExternalRef { get; init; }

    /// <summary>
    /// The pole's road segment, or <c>null</c> for a pole that is on no segment (POLE-SEGMENT-NULL D-2). A <see cref="JsonElement"/> like
    /// <c>SetPoleFeederRequest.feeder_id</c>: the KEY is required so a form written before this change cannot silently unassign a pole;
    /// <c>null</c> is the one way to take a pole off its segment. Read through <see cref="ReadSegmentId"/>.
    /// </summary>
    public JsonElement SegmentId { get; init; }

    /// <summary>The segment id, or <c>null</c> to leave the pole on no segment. Throws a 400 when the key was not sent or is not a segment id.</summary>
    public string? ReadSegmentId() => SegmentId.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.String when SegmentId.GetString() is { Length: > 0 and <= 32 } id && !string.IsNullOrWhiteSpace(id) => id,
        JsonValueKind.Undefined => throw new LuxMapException(
            ErrorCodes.ValidationFailed,
            HttpStatusCode.BadRequest,
            "segment_id is required. Send null for a pole that is on no segment yet.",
            new Dictionary<string, object?> { ["field"] = "segment_id", ["reason"] = "missing" }),
        _ => throw new LuxMapException(
            ErrorCodes.ValidationFailed,
            HttpStatusCode.BadRequest,
            "segment_id must be a segment id (at most 32 characters), or null for a pole that is on no segment.",
            new Dictionary<string, object?> { ["field"] = "segment_id" }),
    };

    /// <summary>
    /// Null for a <c>solar_all_in_one</c> pole — it is on no circuit at all.
    /// <b>Omitting the key clears the circuit</b>, because this is a full replacement.
    /// </summary>
    [MaxLength(32)]
    public string? FeederId { get; init; }

    /// <summary>
    /// WKT <c>POINT</c>. Required for a pole that already has a position (400 if absent or <c>null</c>: a pole never goes back to
    /// "no position"); for a pole that has none, absent or <c>null</c> leaves it without one and a WKT gives it its first one
    /// (POLE-GEOM-NULL GN-2). Decided in the service because it depends on the stored pole.
    /// </summary>
    public string? GeomWkt { get; init; }

    public bool NearSensitivePoi { get; init; }

    /// <summary>⚠️ Provenance — see <see cref="UpdateSegmentRequest.DataSource"/>.</summary>
    [Required]
    public DataSource? DataSource { get; init; }

    /// <summary>
    /// The engineer's note (POLE-NOTE). The ONE field of this full replacement that is not replaced when
    /// absent: leaving the key out keeps the note, <c>null</c> or blank clears it, text overwrites it.
    /// </summary>
    /// <remarks>
    /// A form that predates the note must not wipe what an engineer wrote on site. Read through
    /// <see cref="PoleNoteInput.Read"/>.
    /// </remarks>
    public JsonElement Note { get; init; }

    /// <summary>
    /// Provenance of the pole → feeder relation (TOPO-INFER TI-2): <c>verified</c> | <c>inferred</c>. Optional: absent means
    /// <c>inferred</c> for a new or moved relation and KEEP when the feeder stays; <c>null</c> while a feeder is set, or a label without a feeder, is 400.
    /// </summary>
    public JsonElement FeederSource { get; init; }
}

/// <summary>
/// BE-13 — one pole as the topology endpoints report it.
/// </summary>
/// <remarks>
/// <para>
/// ⚠️ <b>PROVISIONAL SHAPE — the Contract specifies no topology endpoint at all.</b> Proposed in
/// <c>docs/review/BE-13-topology-shape.md</c>, registered as drift 46, and not stable until the next
/// FW confirms it. Anything built on top of this must say its foundation is temporary.
/// </para>
/// <para>
/// <b>This is NOT the BE-12b read shape and must not drift into it.</b> The consumer here is CV-15
/// and CV-05 — clustering engines, not a screen — so it carries what clustering needs and nothing
/// else. No <c>fixture_status</c>, no <c>open_fault_count</c>, no <c>install_date</c>. Two endpoints
/// answering the same question with two values is how drift starts, and nothing detects the day they
/// disagree.
/// </para>
/// <para>
/// <c>{lat, lng}</c> rather than GeoJSON, following the precedent <c>GET /faults</c> set in Contract
/// section 2.4: a paginated list for an engine is not a map layer. EPSG:4326 like every other
/// endpoint — 3405 exists only inside the SQL tree (BE-10, rule 3).
/// </para>
/// <para>
/// <c>FeederId</c> is repeated in every item although the route already names it, so that
/// <c>/segments/{id}/poles</c> and <c>/feeders/{id}/poles</c> share one item type and a result set
/// merged from several calls still describes itself.
/// </para>
/// <para>
/// ⚠️ <b>It used to carry <c>power_source</c>, and that field was REMOVED on 22/09/2026.</b> Its only
/// job was to separate "this pole is solar, so it has no circuit" from "nobody has assigned this pole
/// yet" — both being <c>feeder_id = NULL</c>. Solar lighting left the project scope, so there is no
/// longer a pole that legitimately has no circuit, and the distinction it existed to draw no longer
/// exists. Every unassigned pole is now simply unassigned.
/// </para>
/// </remarks>
public sealed record TopologyPole
{
    public required string PoleId { get; init; }

    public required string? SegmentId { get; init; }

    /// <summary>Null for a pole on no circuit — a fact, not a missing value.</summary>
    public string? FeederId { get; init; }

    /// <summary>Provenance of <see cref="FeederId"/> (TOPO-INFER): <c>verified</c> | <c>inferred</c>; <c>null</c> with no feeder.</summary>
    public TopologySource? FeederSource { get; init; }

    /// <summary>Null, together with <see cref="Lng"/>, for a pole that has no position yet (POLE-GEOM-NULL G-3).</summary>
    public required double? Lat { get; init; }

    public required double? Lng { get; init; }
}

// ── BE-12b — the READ shape for asset inventory ───────────────────────────────────────────────
//
// Contract section 5.3, decided 22/09/2026 after review with an independent agent against the WP5
// repository. Replaces the PagedResult<string> placeholder that stood here since BE-12a.

/// <summary>
/// The lamp currently in service on a pole. <c>null</c> when the pole carries none.
/// </summary>
/// <remarks>
/// <para>
/// A pole carries ONE of these in service (ONE-FIXTURE, drift OF-1; two were allowed during MULTI-FIXTURE).
/// <see cref="PoleListItem.ActiveFixtures"/> keeps its published list shape and holds at most that one;
/// <see cref="PoleListItem.ActiveFixture"/> is the same fitting.
/// </para>
/// <para>
/// <b>Nested here, flat in Contract section 5.1 — and that is deliberate, not drift.</b> The map
/// endpoint flattens these onto <c>properties</c> because MapLibre cannot read a nested object in a
/// data expression. An inventory table has no such constraint, and nesting says "a pole may have no
/// lamp" once instead of making five sibling fields separately nullable.
/// </para>
/// <para>
/// Carries its OWN <c>data_source</c>. A lamp's provenance can differ from its pole's — the pole may
/// come from public imagery while the lamp record was typed in from an inventory sheet.
/// </para>
/// </remarks>
public sealed record ActiveFixture
{
    public string? Manufacturer { get; init; }
    public string? LampCode { get; init; }
    public string? LampModel { get; init; }
    public double? RatedLifetimeHours { get; init; }
    public double? TotalOnHours { get; init; }
    public double? RemainingLifetimeHours => RatedLifetimeHours - TotalOnHours;
    public DateTime? RuntimeTrackedFrom { get; init; }
    public DateTime? RuntimeUpdatedAt { get; init; }
    public required string FixtureId { get; init; }

    public required FixtureType FixtureType { get; init; }

    public required PowerSource PowerSource { get; init; }

    public required int LampWatt { get; init; }

    public required int LampCount { get; init; }

    public required DateOnly InstallDate { get; init; }

    public DateOnly? WarrantyExpiry { get; init; }

    /// <summary>The fitting's own note (FIXTURE-NOTE); <c>null</c> when none. Not the pole's <c>note</c>.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// From <see cref="WarrantyExpiry"/> and today in the communes' zone (BE-31, drift W-1). <c>unknown</c> when the expiry is
    /// not on record — never read as "still covered".
    /// </summary>
    public WarrantyStatus WarrantyStatus { get; init; } = WarrantyStatus.Unknown;

    public required DataSource DataSource { get; init; }
}

/// <summary>Where an asset is, as a paginated list reports it.</summary>
/// <remarks>
/// <c>{lat, lng}</c> rather than GeoJSON: this is a paginated list, not a map layer, and Contract
/// section 5.4 already published this exact shape for <c>GET /faults</c>. Reusing it beats inventing
/// a second one. EPSG:4326 like everything that leaves the API.
/// </remarks>
public sealed record AssetLocation
{
    public required double Lat { get; init; }

    public required double Lng { get; init; }
}

/// <summary>
/// One pole in the inventory list.
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>Shares nothing with Contract section 5.1 beyond identity.</b> No <c>fixture_status</c>, no
/// <c>status_confidence</c>, no <c>open_fault_count</c>, no <c>last_seen_at</c>. Those belong to the
/// OPERATIONAL view and asking two endpoints the same question is how they start disagreeing, with
/// nothing to notice the day they do.
/// </para>
/// <para>
/// <c>external_ref</c>, <c>data_source</c> and <c>feeder_id</c> ARE emitted here although section
/// 5.1 forbids them on the map. That prohibition was written for the map; the three questions in
/// <c>docs/review/BE-12b-read-shape.md</c> asked whether it binds the inventory surface too, and the
/// answer was no — <c>external_ref</c> is the code the operator types during import and the only way
/// to match a row on screen to a row in their spreadsheet; <c>data_source</c> is what keeps
/// calibration data distinguishable from real; and <c>feeder_id</c> must be readable because
/// <c>PUT</c> is a full replacement and an editor has to know the value it is preserving.
/// </para>
/// </remarks>
public sealed record PoleListItem
{
    public bool IsOwned { get; init; }
    public string? Material { get; init; }
    public double? HeightM { get; init; }
    public double? CrossSectionSizeMm { get; init; }
    public string? CrossSectionShape { get; init; }


    /// <summary>Structure install date, independent of active_fixture.install_date and the map field.</summary>
    public DateOnly? InstallDate { get; init; }
    public string? ManagingUnit { get; init; }

    /// <summary>Later of visible completed repair time and recorded pole maintenance time; UTC, or null.</summary>
    public DateTime? LastMaintainedAt { get; init; }

    /// <summary>The repair that supplied LastMaintainedAt; null when maintenance wins or there is no history.</summary>
    public string? LastMaintenanceWorkOrderId { get; init; }

    /// <summary>repair or maintenance according to the winning source; null when neither exists.</summary>
    public LuxMap.Modules.Assets.Maintenance.PoleMaintenanceSource? LastMaintenanceSource { get; init; }

    public int PhotoCount { get; init; }
    public AssetPhotoCover? CoverPhoto { get; init; }

    public required string PoleId { get; init; }

    public string? ExternalRef { get; init; }

    public required string? SegmentId { get; init; }

    /// <summary><c>null</c> when the pole is not wired to a circuit yet.</summary>
    public string? FeederId { get; init; }

    /// <summary>
    /// Provenance of <see cref="FeederId"/> (TOPO-INFER): <c>verified</c> | <c>inferred</c>; <c>null</c> with no feeder. A screen
    /// must show an inferred relation as inferred — it is deduced from the field, not confirmed.
    /// </summary>
    public TopologySource? FeederSource { get; init; }

    /// <summary>
    /// The cabinet the pole's feeder leaves from (CAB-1), read through the feeder — <c>null</c> when the pole has no feeder or the
    /// feeder no cabinet. Derived at read time: the pole itself stores no cabinet.
    /// </summary>
    public string? CabinetId { get; init; }

    public string? CabinetName { get; init; }

    /// <summary>
    /// Provenance of the feeder → cabinet link (TOPO-INFER), separate from <see cref="FeederSource"/>: the pole → cabinet chain is
    /// only as confirmed as BOTH labels. <c>null</c> with no cabinet.
    /// </summary>
    public TopologySource? CabinetSource { get; init; }

    public required string CommuneId { get; init; }

    /// <summary>
    /// The commune's name now (ASSET-COMMUNE-NAME), read at request time from <c>administrative_unit</c> — so a renamed commune shows
    /// its new name and an inventory row needs no second call. Never stored on the asset.
    /// </summary>
    public required string CommuneName { get; init; }

    public required DataSource DataSource { get; init; }

    public required bool NearSensitivePoi { get; init; }

    /// <summary>Null for a pole known from the books that has no position yet (POLE-GEOM-NULL G-3).</summary>
    public required AssetLocation? Location { get; init; }

    /// <summary>
    /// Carried in the LIST, not only the detail, because the inventory table shows lamp type and
    /// wattage per row — a boolean would force one request per pole to fill a visible column.
    /// </summary>
    public ActiveFixture? ActiveFixture { get; init; }

    /// <summary>The fitting in service as a list — at most one since ONE-FIXTURE (drift OF-1). Empty when none; <see cref="ActiveFixture"/> is its first item.</summary>
    public IReadOnlyList<ActiveFixture> ActiveFixtures { get; init; } = [];

    /// <summary>The free-text note on this spot (POLE-NOTE); <c>null</c> when there is none.</summary>
    public string? Note { get; init; }

    public required DateTime UpdatedAt { get; init; }

    /// <summary>Who last changed the row by form, note or import (e.g. <c>USR-004</c>); <c>null</c> for system-loaded rows.</summary>
    public string? UpdatedBy { get; init; }

    /// <summary>That account's display name now, so a screen can say who without another call.</summary>
    public string? UpdatedByName { get; init; }
}

/// <summary>
/// The one set of rules for a pole note, whichever request carries it: trimmed, blank means none, at most
/// <see cref="MaxLength"/> characters (POLE-NOTE). A fitting's note follows the same rules (FIXTURE-NOTE).
/// </summary>
public static class PoleNoteInput
{
    public const int MaxLength = 1000;

    /// <summary>The trimmed note, or <c>null</c> when it is null or blank. 400 when it is too long.</summary>
    public static string? Normalize(string? note)
    {
        var text = note?.Trim();
        if (text is { Length: > MaxLength })
        {
            throw Invalid($"note is at most {MaxLength} characters; this one has {text.Length}.");
        }

        return string.IsNullOrEmpty(text) ? null : text;
    }

    /// <summary>
    /// Reads a <c>note</c> key that may be absent: <c>Present = false</c> when the body did not send it,
    /// otherwise the normalized text (<c>null</c> = clear). 400 when the value is neither text nor null.
    /// </summary>
    public static (bool Present, string? Text) Read(JsonElement note) => note.ValueKind switch
    {
        JsonValueKind.Undefined => (false, null),
        JsonValueKind.Null => (true, null),
        JsonValueKind.String => (true, Normalize(note.GetString())),
        _ => throw Invalid("note must be text, or null to clear the note."),
    };

    internal static LuxMapException Invalid(string message)
        => new(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest, message, new Dictionary<string, object?> { ["field"] = "note" });
}

/// <summary>
/// The note a caller last saw on a pole (BE-43 D-8), already normalized like any note: <c>null</c> = it saw none.
/// </summary>
public sealed record ExpectedNote(string? Text);

/// <summary><c>PUT /assets/poles/{id}/note</c>: the new note, or <c>null</c> / blank to clear it.</summary>
/// <remarks>
/// A JSON element, like <see cref="SetPoleFeederRequest"/>, so a body WITHOUT the key is a 400 rather than
/// a silent clear: wiping an engineer's note must be something the caller said.
/// </remarks>
public sealed record SetPoleNoteRequest
{
    public JsonElement Note { get; init; }

    /// <summary>The trimmed note, or <c>null</c> to clear. 400 when the key is missing, not text, or too long.</summary>
    public string? ReadNote()
    {
        var (present, text) = PoleNoteInput.Read(Note);
        return present ? text : throw PoleNoteInput.Invalid("note is required. Send null or \"\" to clear the note.");
    }
}

/// <summary>What <c>PUT /assets/poles/{id}/note</c> answers: the pole's note as stored and who last changed the pole.</summary>
public sealed record PoleNoteResponse(string PoleId, string? Note, DateTime UpdatedAt, string? UpdatedBy, string? UpdatedByName);

/// <summary><c>PUT /assets/poles/{id}/location</c>: where the pole really stands, EPSG:4326.</summary>
/// <remarks>Nullable members so an omitted coordinate is seen as missing, not as 0 — same as a fault report's <c>location</c>.</remarks>
public sealed record SetPoleLocationRequest(double? Lat, double? Lng);

/// <summary>
/// What <c>PUT /assets/poles/{id}/location</c> answers: the position as stored, how far it moved (0 when it was already
/// there), and who last changed the pole.
/// </summary>
public sealed record PoleLocationResponse(
    string PoleId, double Lat, double Lng, double? MovedM, DateTime UpdatedAt, string? UpdatedBy, string? UpdatedByName);

/// <summary>One pole read on its own — the list row plus what only a detail view needs.</summary>
public sealed record PoleDetail
{
    public DateTime? RetiredAt { get; init; }
    public IReadOnlyList<PoleAssetPhotoItem> AssetPhotos { get; init; } = [];

    public required PoleListItem Pole { get; init; }

    /// <summary>Resolved for display. The list omits it: one join per row for a label.</summary>
    public required string? SegmentName { get; init; }

    /// <summary>WKT <c>POINT</c> in EPSG:4326, longitude first — what a <c>PUT</c> body wants back. Null with no position yet.</summary>
    public required string? GeomWkt { get; init; }

    public required DateTime CreatedAt { get; init; }
}

/// <summary>One road segment in the inventory list.</summary>
public sealed record SegmentListItem
{
    public required string SegmentId { get; init; }

    public string? ExternalRef { get; init; }

    public required string SegmentName { get; init; }

    public required RoadClass RoadClass { get; init; }

    /// <summary>The DECLARED length, never <c>ST_Length</c> of the geometry (BE-10, rule 4). Null while the segment has no route.</summary>
    public required double? LengthM { get; init; }

    public required string CommuneId { get; init; }

    /// <summary>
    /// The commune's name now (ASSET-COMMUNE-NAME), read at request time from <c>administrative_unit</c> — so a renamed commune shows
    /// its new name and an inventory row needs no second call. Never stored on the asset.
    /// </summary>
    public required string CommuneName { get; init; }

    public required DataSource DataSource { get; init; }

    /// <summary>⚠️ Counted within the CALLER'S commune scope, like every other read.</summary>
    public required int PoleCount { get; init; }

    /// <summary>
    /// Whether the segment has been drawn (ROAD-SEGMENT-GEOM-NULL RG-5) — computed on read from <c>geom IS NOT NULL</c>, never stored,
    /// so there is no second truth to drift from the column. <c>false</c> = on the books only: not on the map, not surveyable.
    /// </summary>
    public required bool HasGeometry { get; init; }

    /// <summary>
    /// Metres from this road to the nearest of the <c>near_segment_id</c> roads, closest point to closest point, in a straight line
    /// (SEGMENT-PROXIMITY, SELF-SIGNED). <c>null</c> without <c>near_segment_id</c> and for a road not drawn yet.
    /// </summary>
    public double? DistanceM { get; init; }

    public required DateTime UpdatedAt { get; init; }

    /// <summary>Who last changed the row by form, note or import (e.g. <c>USR-004</c>); <c>null</c> for system-loaded rows.</summary>
    public string? UpdatedBy { get; init; }

    /// <summary>That account's display name now, so a screen can say who without another call.</summary>
    public string? UpdatedByName { get; init; }
}

/// <summary>One road segment read on its own.</summary>
public sealed record SegmentDetail
{
    public required SegmentListItem Segment { get; init; }

    /// <summary>WKT <c>LINESTRING</c> in EPSG:4326. <c>null</c> for a segment not drawn yet (ROAD-SEGMENT-GEOM-NULL RG-5).</summary>
    public required string? GeomWkt { get; init; }

    public required DateTime CreatedAt { get; init; }
}

/// <summary>One feeder in the inventory list.</summary>
/// <remarks>
/// 🔴 <b>No <c>data_source</c>, and that is not an oversight.</b> Contract section 1.6 puts the field
/// on eight entities and <c>Feeder</c> is not one of them. Inventing provenance for an entity that
/// has none would make the API answer a question the database cannot.
/// </remarks>
public sealed record FeederListItem
{
    public string? NodeId { get; init; }

    /// <summary>Inventory health: unknown/normal/warning/incident/offline. Not the ON/OFF output.</summary>
    public FeederHealthState PowerState { get; init; }

    /// <summary>Observed lamp output: on/off/unknown; independent of inventory health.</summary>
    public FeederPowerState LampState { get; init; }

    public required string FeederId { get; init; }

    public string? ExternalRef { get; init; }

    public required string FeederName { get; init; }

    public required string CommuneId { get; init; }

    /// <summary>
    /// The commune's name now (ASSET-COMMUNE-NAME), read at request time from <c>administrative_unit</c> — so a renamed commune shows
    /// its new name and an inventory row needs no second call. Never stored on the asset.
    /// </summary>
    public required string CommuneName { get; init; }

    /// <summary>
    /// Whether a cable route was recorded, rather than the route itself. The route is stored only: no map layer or cabinet diagram
    /// draws it (FEEDER-GEOM-1).
    /// </summary>
    /// <remarks>
    /// Branch C surveyed no cable routes, so this is <c>false</c> for almost every feeder. Shipping a
    /// WKT column that is nearly always null in every list row costs bandwidth for nothing; the
    /// detail endpoint carries the geometry for the one feeder a caller actually opened.
    /// </remarks>
    public required bool HasGeometry { get; init; }

    public required int PoleCount { get; init; }

    /// <summary>
    /// The cabinet this circuit leaves from, with its point (CAB-6) — <c>null</c> when none is recorded. In the
    /// LIST, like a pole's <c>active_fixture</c>: an inventory row shows where the cabinet is, and a bare id would
    /// cost one request per row.
    /// </summary>
    public FeederCabinet? Cabinet { get; init; }

    public required DateTime UpdatedAt { get; init; }

    /// <summary>Who last changed the row by form, note or import (e.g. <c>USR-004</c>); <c>null</c> for system-loaded rows.</summary>
    public string? UpdatedBy { get; init; }

    /// <summary>That account's display name now, so a screen can say who without another call.</summary>
    public string? UpdatedByName { get; init; }
}

/// <summary>One feeder read on its own.</summary>
public sealed record FeederDetail
{
    public required FeederListItem Feeder { get; init; }

    /// <summary>
    /// WKT <c>LINESTRING</c>, or <c>null</c> — most feeders have no surveyed route. Stored only: no map layer or cabinet diagram
    /// draws it (FEEDER-GEOM-1).
    /// </summary>
    public string? GeomWkt { get; init; }

    public required DateTime CreatedAt { get; init; }
}

/// <summary>A feeder's cabinet as a feeder row shows it (CAB-6).</summary>
public sealed record FeederCabinet
{
    public required string CabinetId { get; init; }

    public required string CabinetName { get; init; }

    public required AssetLocation Location { get; init; }

    /// <summary>Provenance of the feeder → cabinet relation (TOPO-INFER D-10): <c>verified</c> | <c>inferred</c>.</summary>
    public required TopologySource CabinetSource { get; init; }
}

/// <summary>One cabinet in the inventory list (CAB-8).</summary>
/// <remarks>
/// <para>
/// 🔴 <b>Device ids only — no device state.</b> <c>node_status</c>, <c>last_report_at</c> and
/// <c>supports_remote_control</c> belong to <c>GET /map/iot-nodes</c>; two endpoints answering the same
/// question is how they start disagreeing (Contract section 5.3.1).
/// </para>
/// <para>
/// <c>data_source</c> IS emitted, unlike on a feeder: a cabinet has real provenance, and the testbed cabinet
/// must stay apart from field cabinets all the way to the statistics.
/// </para>
/// </remarks>
public sealed record CabinetListItem
{
    /// <summary>When the cabinet was taken out of use; null while in service.</summary>
    public DateTime? RetiredAt { get; init; }

    public DateOnly? InstallDate { get; init; }
    public string? ManagingUnit { get; init; }
    public double? RatedCapacityKva { get; init; }
    public int? MaintenanceIntervalMonths { get; init; }
    public DateTime? LastMaintainedAt { get; init; }
    public DateOnly? NextMaintenanceDue { get; init; }
    public Entities.MaintenanceStatus MaintenanceStatus { get; init; }
    /// <summary>The unreleased maintenance order holding this cabinet (done and returned included); null when none.</summary>
    public string? ActiveMaintenanceWorkOrderId { get; init; }
    public DateOnly? WarrantyExpiry { get; init; }
    public WarrantyStatus WarrantyStatus { get; init; } = WarrantyStatus.Unknown;
    public int FeederCount => FeederIds.Count;
    public int PhotoCount { get; init; }
    public AssetPhotoCover? CoverPhoto { get; init; }

    public required string CabinetId { get; init; }

    public string? ExternalRef { get; init; }

    public required string CabinetName { get; init; }

    public required string CommuneId { get; init; }

    /// <summary>The road segment the cabinet stands beside (CABINET-SEGMENT); null when not recorded.</summary>
    public string? SegmentId { get; init; }

    /// <summary>Null without a segment, and for an inter-commune road outside the caller's scope.</summary>
    public string? SegmentName { get; init; }

    /// <summary>
    /// The commune's name now (ASSET-COMMUNE-NAME), read at request time from <c>administrative_unit</c> — so a renamed commune shows
    /// its new name and an inventory row needs no second call. Never stored on the asset.
    /// </summary>
    public required string CommuneName { get; init; }

    public required DataSource DataSource { get; init; }

    public required AssetLocation Location { get; init; }

    /// <summary>
    /// Feeders leaving from this cabinet, in id order; <c>[]</c> when none. ⚠️ Within the CALLER'S commune
    /// scope, like every count on this surface.
    /// </summary>
    public required IReadOnlyList<string> FeederIds { get; init; }

    /// <summary>All devices mounted in the cabinet, ordered by creation time, id length, then id; empty when none.</summary>
    public required IReadOnlyList<string> IotNodeIds { get; init; }

    /// <summary>Legacy compatibility: the first of <c>iot_node_ids</c>, or <c>null</c>. Use the array for all devices.</summary>
    public string? IotNodeId => IotNodeIds.FirstOrDefault();

    public required DateTime UpdatedAt { get; init; }

    /// <summary>Who last changed the row by form or import; <c>null</c> for system-loaded rows.</summary>
    public string? UpdatedBy { get; init; }

    /// <summary>That account's display name now, so a screen can say who without another call.</summary>
    public string? UpdatedByName { get; init; }
}

/// <summary>One cabinet read on its own.</summary>
public sealed record CabinetDetail
{
    public IReadOnlyList<CabinetAssetPhotoItem> AssetPhotos { get; init; } = [];

    public required CabinetListItem Cabinet { get; init; }

    /// <summary>WKT <c>POINT</c> in EPSG:4326 — what a <c>PUT</c> body wants back.</summary>
    public required string GeomWkt { get; init; }

    public required DateTime CreatedAt { get; init; }
}

/// <summary>Shared validation, before either segment write performs any database lookup.</summary>
internal static class SegmentPoleIds
{
    public static (bool Present, IReadOnlyList<string> Ids) Read(JsonElement value)
    {
        if (!OptionalJson.Present(value)) return (false, Array.Empty<string>());
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 2000)
            throw OptionalJson.Invalid("pole_ids");

        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } id
                || !System.Text.RegularExpressions.Regex.IsMatch(id, @"\APOLE-[0-9]{4,}\z") || !seen.Add(id))
                throw OptionalJson.Invalid("pole_ids");
            ids.Add(id);
        }
        return (true, ids);
    }
}
