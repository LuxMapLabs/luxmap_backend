namespace LuxMap.Shared.Contracts.Errors;

/// <summary>
/// Error codes named explicitly by Contract v1.1. Only codes the Contract already specifies belong
/// here — a new code goes into the Contract first.
/// </summary>
public static class ErrorCodes
{
    // REPAIR-FIXTURE-CHANGES RFC-1..10, SELF-SIGNED 11/12/2026; all 409.
    public const string FixtureChangesRequired = "FIXTURE_CHANGES_REQUIRED";
    public const string FixtureNotInService = "FIXTURE_NOT_IN_SERVICE";
    public const string FixtureAlreadyInService = "FIXTURE_ALREADY_IN_SERVICE";
    public const string FixtureLabelRequired = "FIXTURE_LABEL_REQUIRED";
    public const string FixtureStateChanged = "FIXTURE_STATE_CHANGED";
    public const string LampCodeTaken = "LAMP_CODE_TAKEN";
    public const string AssetPhotoNotFound = "ASSET_PHOTO_NOT_FOUND";
    public const string AssetPhotoLimitReached = "ASSET_PHOTO_LIMIT_REACHED";
    // SURVEY-SCHED-1, SELF-SIGNED 09/11/2026.
    public const string SurveyScheduleNotFound = "SURVEY_SCHEDULE_NOT_FOUND";
    public const string SurveyScheduleExists = "SURVEY_SCHEDULE_EXISTS";

    /// <summary>413 — the bbox covers more than 2000 poles (section 2.1).</summary>
    public const string BboxTooLarge = "BBOX_TOO_LARGE";

    /// <summary>404 — <c>pole_id</c> does not exist (section 2.8).</summary>
    public const string PoleNotFound = "POLE_NOT_FOUND";

    /// <summary>400 — neither <c>pole_id</c> nor <c>location</c> was supplied (section 2.8).</summary>
    public const string LocationRequired = "LOCATION_REQUIRED";

    /// <summary>400 — <c>fault_type</c> belongs to the engine-only set (section 2.8).</summary>
    public const string FaultTypeNotReportable = "FAULT_TYPE_NOT_REPORTABLE";

    /// <summary>200 (NOT an error) — <c>client_op_id</c> already handled, the existing record is returned (sections 2.8, 5.8).</summary>
    public const string DuplicateOp = "DUPLICATE_OP";

    /// <summary>403 — a <c>commune_id</c> outside the caller's claim was requested (section 7).</summary>
    public const string CommuneForbidden = "COMMUNE_FORBIDDEN";

    // ── Below this line: NOT in Contract v1.1 ────────────────────────────────
    // Infrastructure codes added because every API must share one error shape.
    // They must be folded into the Contract at FW-00 — don't leave the front end guessing.

    /// <summary>400 — the request failed validation. Per-field detail lives in <c>details</c>.</summary>
    public const string ValidationFailed = "VALIDATION_FAILED";

    /// <summary>500 — unhandled failure. The message is deliberately generic; detail lives in the log under the correlation id.</summary>
    public const string InternalError = "INTERNAL_ERROR";

    /// <summary>
    /// 415 — the uploaded bytes are not a JPEG (BE-11). Decided by the magic bytes, never by the file
    /// name or the declared content type, so a renamed PNG is rejected exactly like an honest one.
    /// </summary>
    public const string UnsupportedImageFormat = "UNSUPPORTED_IMAGE_FORMAT";

    /// <summary>
    /// 415 — the upload is not a file type this endpoint reads (BE-12a: <c>.csv</c> or <c>.geojson</c>).
    /// </summary>
    /// <remarks>
    /// The same code the BE-04 status-code page already produces for a bare 415, so a client sees one
    /// code for one meaning whether the rejection came from the framework or from a handler.
    /// </remarks>
    public const string UnsupportedMediaType = "UNSUPPORTED_MEDIA_TYPE";
    public const string SegmentNotAccessible = "SEGMENT_NOT_ACCESSIBLE";
    public const string SegmentNotFound = "SEGMENT_NOT_FOUND";
    public const string ReportDispatchNotFound = "REPORT_DISPATCH_NOT_FOUND";
    public const string NoReportRecipient = "NO_REPORT_RECIPIENT";
    public const string ReportFileTooLarge = "REPORT_FILE_TOO_LARGE";
    public const string MailSendFailed = "MAIL_SEND_FAILED";

    /// <summary>
    /// 404 — the asset does not exist, OR it lies outside the caller's commune scope (BE-12a).
    /// </summary>
    /// <remarks>
    /// ONE code for both, deliberately, and Contract section 7 requires it: answering 403 for an
    /// out-of-scope asset would confirm that the id exists.
    /// </remarks>
    public const string AssetNotFound = "ASSET_NOT_FOUND";

    /// <summary>
    /// 409 — <c>(commune_id, external_ref)</c> is already taken in that commune (BE-12a).
    /// </summary>
    /// <remarks>
    /// The natural key that makes CSV import idempotent. Through CRUD the collision is an explicit
    /// conflict rather than an upsert: a single POST states an intent to CREATE, and quietly
    /// overwriting somebody else's row instead would be a different operation than the one asked for.
    /// </remarks>
    public const string ExternalRefTaken = "EXTERNAL_REF_TAKEN";

    /// <summary>
    /// 409 — the asset cannot be deleted because other rows still reference it (BE-12).
    /// </summary>
    /// <remarks>
    /// Raised when a <c>DELETE</c> is refused by a foreign key, not by a rule in code. <c>fault</c> and
    /// <c>lux_reading</c> point at <c>pole</c> with <c>RESTRICT</c>, so a pole carrying research data
    /// cannot be removed and the database is what says so.
    /// <para>
    /// ⚠️ It also fires one level deeper. <c>fixture</c> CASCADES from <c>pole</c>, so deleting a pole
    /// deletes its lamps — and if a <c>fault</c> references one of those lamps, that cascade hits
    /// <c>fk_fault_fixture_fixture_id</c> and the whole statement aborts. The pole looks unreferenced
    /// and still cannot go. <c>details</c> names what is holding it so the caller is not left guessing.
    /// </para>
    /// <para>
    /// Distinct from <see cref="ExternalRefTaken"/>, which is also 409 but means a UNIQUE collision on
    /// the way IN. This one is a reference collision on the way OUT.
    /// </para>
    /// </remarks>
    public const string AssetInUse = "ASSET_IN_USE";

    /// <summary>
    /// 409 — a write would link two assets that sit in DIFFERENT communes (BE-REVIEW-02, D-5): a
    /// pole to a feeder of another commune, for example.
    /// </summary>
    /// <remarks>
    /// Not <see cref="CommuneForbidden"/>: both communes may well be inside the caller's scope, so
    /// nothing is forbidden to them — the two rows simply may not be joined. It is a consistency
    /// conflict on the way in, the mirror image of <see cref="AssetInUse"/> on the way out, which is
    /// why it is a 409 and not a 403. The composite foreign key planned in
    /// <c>docs/contract-drift.md</c> (D-10) will raise the same refusal from the database.
    /// </remarks>
    /// <summary>Open faults, unfinished orders or pending citizen reports still hold this pole.</summary>
    public const string PoleInUse = "POLE_IN_USE";
    public const string PoleRetired = "POLE_RETIRED";

    /// <summary>A feeder, device or open maintenance order still holds the cabinet, so it cannot be retired.</summary>
    public const string CabinetInUse = "CABINET_IN_USE";

    /// <summary>The cabinet is retired: nothing new may be attached to it (raised by a database trigger).</summary>
    public const string CabinetRetired = "CABINET_RETIRED";

    public const string CrossCommuneReference = "CROSS_COMMUNE_REFERENCE";

    /// <summary>
    /// 403 — the caller is signed in but their ROLE is not admitted by the endpoint's policy
    /// (BE-REVIEW-02, D-4).
    /// </summary>
    /// <remarks>
    /// Split from <see cref="CommuneForbidden"/>, which Contract section 7 reserves for a
    /// <c>commune_id</c> outside the caller's scope. Before this code existed every bare 403 was
    /// reported as a commune problem, so an engineer refused by the Administrator policy was told they
    /// were outside their territory.
    /// </remarks>
    public const string RoleForbidden = "ROLE_FORBIDDEN";

    /// <summary>
    /// 409 — the pole already carries a fitting in service; retire it first (ONE-FIXTURE, drift OF-1, back to D-11
    /// after the MULTI-FIXTURE window that allowed two).
    /// </summary>
    /// <remarks>
    /// Enforced by the partial unique index <c>ux_fixture_pole_slot_active</c>
    /// (<c>(pole_id, slot) WHERE removed_date IS NULL</c>) with <c>ck_fixture_active_slot</c> pinning a fitting in
    /// service to slot 1, so the database says no
    /// however the row arrives. A lamp with <c>removed_date</c> already set is history, holds no slot and is
    /// not refused. The code name is kept — it is published.
    /// </remarks>
    public const string PoleHasActiveFixture = "POLE_HAS_ACTIVE_FIXTURE";

    /// <summary>
    /// 400 — the body carried a field the SERVER owns (BE-42): a display id, or <c>commune_id</c>.
    /// </summary>
    /// <remarks>
    /// Rejected loudly rather than ignored. Silently dropping a field the caller believed in leaves
    /// them thinking they set something they did not — and for <c>commune_id</c> that belief would be
    /// about which commune owns the record.
    /// </remarks>
    public const string ServerOwnedField = "SERVER_OWNED_FIELD";

    /// <summary>404 — the pole photo does not exist, was withdrawn, or is outside the caller's commune scope.</summary>
    public const string PolePhotoNotFound = "POLE_PHOTO_NOT_FOUND";

    /// <summary>400 — <c>POST /lux-readings</c> named a photo of a different pole than its <c>pole_id</c> (LUX-PHOTO).</summary>
    public const string PhotoPoleMismatch = "PHOTO_POLE_MISMATCH";

    /// <summary>
    /// 409 — the photo already has a lux reading (LUX-PHOTO: at most one per photo). Retrying the SAME reading reuses its
    /// <c>client_op_id</c> and gets 200; this code means a different reading.
    /// </summary>
    public const string PhotoLuxAlreadyLinked = "PHOTO_LUX_ALREADY_LINKED";

    /// <summary>409 — the pole photo already has a Manager's decision; a lux reading can no longer be linked to it (LUX-BASELINE D-10).</summary>
    public const string PolePhotoAlreadyDecided = "POLE_PHOTO_ALREADY_DECIDED";

    /// <summary>400 — a protocol reading was taken off the configured setup (sensor height), LUX-BASELINE D-5. Measure again.</summary>
    public const string LuxProtocolMismatch = "LUX_PROTOCOL_MISMATCH";

    /// <summary>400 — a protocol reading's window had too few samples or swung too much, LUX-BASELINE D-5. Measure again on the spot.</summary>
    public const string LuxWindowUnstable = "LUX_WINDOW_UNSTABLE";

    /// <summary>400 — <c>lux_value</c> is not the median of the protocol's samples, LUX-BASELINE D-4.</summary>
    public const string LuxSamplesMismatch = "LUX_SAMPLES_MISMATCH";

    // ── Authentication — Contract v1.2 section 2.10.6, except UNAUTHENTICATED (BE-08) ───

    /// <summary>
    /// 401 — wrong username OR wrong password. Deliberately ONE code for both: splitting them
    /// tells an attacker which accounts exist.
    /// </summary>
    public const string InvalidCredentials = "INVALID_CREDENTIALS";

    /// <summary>403 — correct password but the account is locked.</summary>
    public const string AccountLocked = "ACCOUNT_LOCKED";

    public const string CommuneInactive = "COMMUNE_INACTIVE";

    /// <summary>
    /// 401 — refresh token unknown, expired, revoked, or replayed. Again deliberately ONE code:
    /// distinguishing them helps an attacker probe which tokens once existed.
    /// </summary>
    public const string InvalidRefreshToken = "INVALID_REFRESH_TOKEN";

    /// <summary>
    /// 403 — a <c>/api/v1/auth/web/*</c> request whose <c>Origin</c> is missing, not on the
    /// allowlist, or <c>null</c> (section 2.10.2).
    /// </summary>
    public const string OriginNotAllowed = "ORIGIN_NOT_ALLOWED";

    /// <summary>
    /// 401 — access token missing, badly signed, expired, wrong issuer, or wrong audience.
    /// ONE code for EVERY cause: splitting them helps an attacker probe the configuration.
    /// </summary>
    public const string Unauthenticated = "UNAUTHENTICATED";

    /// <summary>
    /// 409 — the username or email is already taken. Registration is open and internal-only, so a
    /// clear answer is worth more than hiding which identifiers exist; see docs/contract-drift.md.
    /// </summary>
    public const string IdentifierTaken = "IDENTIFIER_TAKEN";

    /// <summary>
    /// 404 — the notification does not exist or belongs to someone else (BE-27). One answer for both, so
    /// nobody learns which notification IDs exist.
    /// </summary>
    public const string NotificationNotFound = "NOTIFICATION_NOT_FOUND";

    /// <summary>
    /// 429 — too many requests from this client address to a rate-limited endpoint (BE-33a:
    /// <c>POST /auth/password/forgot</c>). The <c>Retry-After</c> header says when to try again.
    /// </summary>
    public const string RateLimited = "RATE_LIMITED";

    /// <summary>
    /// 409 — a pole note was changed since the version the caller last saw (BE-43 D-8, offline <c>pole_note</c>
    /// with <c>base_note</c>). Nothing was written; the server's note wins and comes back for the person to merge.
    /// </summary>
    public const string NoteChanged = "NOTE_CHANGED";

    /// <summary>404 — no commune has that id (COMMUNE-BBOX, <c>/admin/communes/{id}</c>).</summary>
    public const string CommuneNotFound = "COMMUNE_NOT_FOUND";

    /// <summary>409 — an existing commune already uses this outline.</summary>
    public const string CommuneBoundaryTaken = "COMMUNE_BOUNDARY_TAKEN";

    /// <summary>404 — no system setting has that key (BE-33, <c>PUT /admin/settings/{key}</c>).</summary>
    public const string SettingNotFound = "SETTING_NOT_FOUND";

    /// <summary>404 — no artifact version has that id (BE-34, <c>/admin/artifact-versions/{id}/usage</c>).</summary>
    public const string ArtifactVersionNotFound = "ARTIFACT_VERSION_NOT_FOUND";

    /// <summary>
    /// 409 — the component already has this version (BE-34, <c>POST /admin/artifact-versions</c>): registered before, or reported by a
    /// device first. Registry rows are immutable, so a device-reported row cannot gain a hash afterwards.
    /// </summary>
    public const string ArtifactVersionExists = "ARTIFACT_VERSION_EXISTS";

    /// <summary>
    /// 409 — the new position of a pole is farther from its own road segment than the survey corridor (POLE-LOCATION).
    /// A survey would never see the pole there again. Nothing was written; moving a pole to another segment is the
    /// full asset edit.
    /// </summary>
    public const string PoleSegmentRequired = "POLE_SEGMENT_REQUIRED";

    public const string PoleOffSegment = "POLE_OFF_SEGMENT";

    /// <summary>
    /// 409 — the pole has no position yet (POLE-GEOM-NULL G-4, GN-1), and the operation needs one: a fault, a citizen
    /// report or a pole photo on it. <c>details</c> carries <c>pole_id</c> and <c>operation</c>. Set the position
    /// with <c>PUT /assets/poles/{poleId}/location</c> first.
    /// </summary>
    public const string PoleLocationRequired = "POLE_LOCATION_REQUIRED";

    /// <summary>
    /// 409 — <c>complete</c> of a <c>pole_gps_update</c> order where a pole in <c>pole_locations</c> has no <c>observation</c> photo tied
    /// to it on this order (POLE-GPS-PHOTO PGP-2). <c>details</c> carries <c>work_order_id</c> and <c>pole_ids</c>, in the order's order.
    /// </summary>
    public const string PoleEvidenceRequired = "POLE_EVIDENCE_REQUIRED";

    /// <summary>
    /// 409 — <c>POST /sweeps</c> on a work order with a road that has no geometry yet (ROAD-SEGMENT-GEOM-NULL RG-7): a night
    /// survey drives a drawn route. <c>details</c> carries <c>work_order_id</c> and <c>segment_ids</c> (the undrawn roads, in
    /// order position). Creating, assigning and scheduling the order are unaffected.
    /// </summary>
    public const string SegmentGeometryRequired = "SEGMENT_GEOMETRY_REQUIRED";

    /// <summary>
    /// <c>POST /sync/push</c> — an operation skipped because an earlier operation of the same batch, on the same
    /// work order or pole, was a conflict or was rejected (BE-43 D-7). <c>details.blocked_by</c> names it.
    /// </summary>
    public const string BlockedByEarlierOp = "BLOCKED_BY_EARLIER_OP";

    /// <summary>
    /// <c>PUT /assets/iot-nodes/{id}/relays/{relay_no}</c> — the feeder does not leave from the device's cabinet, so a relay of that
    /// device cannot switch it (CAB-4, LIGHT-CTRL). 409: both rows exist, they just may not be joined. <c>details</c> names both
    /// cabinets.
    /// </summary>
    public const string FeederNotInCabinet = "FEEDER_NOT_IN_CABINET";

    /// <summary>409 — LIGHT-CTRL: no relay of the target can be switched; <c>details.excluded</c> says why for each feeder.</summary>
    public const string NoControllableRelay = "NO_CONTROLLABLE_RELAY";

    /// <summary>409 — LIGHT-CTRL: the wiring of the target changed while the request was being placed. Preview and send again.</summary>
    public const string LightingTargetChanged = "LIGHTING_TARGET_CHANGED";

    /// <summary>404 — LIGHT-CTRL: no such command for THIS device (another device's command is the same 404).</summary>
    public const string CommandNotFound = "COMMAND_NOT_FOUND";

    /// <summary>
    /// 409 — LIGHT-CTRL: the command already closed (expired or superseded). The report is still kept in the history, and the
    /// reported mode is still written when it is newer — <c>details.mode_recorded</c> says whether it was.
    /// </summary>
    public const string CommandClosed = "COMMAND_CLOSED";

    /// <summary>409 — LIGHT-CTRL: an acknowledgement for a command the device has not fetched yet.</summary>
    public const string CommandNotDelivered = "COMMAND_NOT_DELIVERED";

    /// <summary>413 — BE-31 W-6: a <c>format=csv</c> export would exceed <c>CsvExport.MaxRows</c>; narrow the filter.</summary>
    public const string ExportTooLarge = "EXPORT_TOO_LARGE";

    /// <summary>404 — CITIZEN-QR: no QR code with that id in the caller's communes.</summary>
    public const string QrCodeNotFound = "QR_CODE_NOT_FOUND";

    /// <summary>409 — CITIZEN-QR: the QR code was already revoked; a revoked code never comes back.</summary>
    public const string QrCodeAlreadyRevoked = "QR_CODE_ALREADY_REVOKED";

    /// <summary>
    /// 404 — CITIZEN-QR P2b: the public form's code matches no code in use. Unknown, malformed and revoked codes all get this
    /// one answer, so it cannot tell anyone which codes ever existed (D-4).
    /// </summary>
    public const string PublicQrNotFound = "PUBLIC_QR_NOT_FOUND";

    /// <summary>409 — a <c>client_op_id</c> reused for a different send (CITIZEN-QR P2b); the same send again is a replay, not this.</summary>
    public const string IdempotencyConflict = "IDEMPOTENCY_CONFLICT";

    /// <summary>503 — CITIZEN-QR P2b: too many photos waiting to be cleaned at once; try again shortly (Codex review P2b #2).</summary>
    public const string ServerBusy = "SERVER_BUSY";

    /// <summary>404 — CITIZEN-QR P2c: no such citizen report in the caller's communes.</summary>
    public const string CitizenReportNotFound = "CITIZEN_REPORT_NOT_FOUND";

    /// <summary>404 — no avatar, including an unknown account on the admin route (ACCT-5).</summary>
    public const string AvatarNotFound = "AVATAR_NOT_FOUND";

    /// <summary>404 — CITIZEN-QR P2c: no such photo on that report.</summary>
    public const string CitizenPhotoNotFound = "CITIZEN_PHOTO_NOT_FOUND";

    /// <summary>409 — CITIZEN-QR P2c: the report was already accepted, merged or rejected; a decision is made once.</summary>
    public const string CitizenReportAlreadyDecided = "CITIZEN_REPORT_ALREADY_DECIDED";

    /// <summary>
    /// 409 — CITIZEN-QR P2c: a citizen sent more since the Manager opened the report (<c>submission_count</c> differs). Reload, then decide.
    /// </summary>
    public const string CitizenReportChanged = "CITIZEN_REPORT_CHANGED";

    /// <summary>409 — CITIZEN-QR P2c (D-17): no send in the report says what the chosen fault type says (out → lamp_out, dim → lamp_dim).</summary>
    public const string CitizenReportNotAcceptable = "CITIZEN_REPORT_NOT_ACCEPTABLE";

    /// <summary>409 — CITIZEN-QR P2c: the pole already has an open fault of that type; merge into it instead of opening a second.</summary>
    public const string OpenFaultExists = "OPEN_FAULT_EXISTS";

    /// <summary>409 — CITIZEN-QR P2c: the fault is closed or on another pole, so the report cannot be merged into it.</summary>
    public const string FaultNotMergeable = "FAULT_NOT_MERGEABLE";
}
