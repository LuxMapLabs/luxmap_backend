using System.Net;
using System.Text.Json;
using Asp.Versioning;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LuxMap.Modules.Assets.Crud;

/// <summary>
/// Asset inventory management (BE-12a). NOT in Contract v1.1 — registered as drift.
/// </summary>
/// <remarks>
/// ⚠️ Routed under <c>/assets/</c> ON PURPOSE, and it must stay there. Contract section 2.1 already
/// specifies <c>GET /poles</c> as the map endpoint: a mandatory <c>bbox</c>, a GeoJSON
/// <c>FeatureCollection</c>, 413 past 2000 poles. That is BE-14's, and an inventory list answering
/// the same path would take it. These are two different surfaces for two different jobs.
/// <para>
/// <b>Permissions.</b> Writing is <see cref="LuxMapPolicies.ManageAssets"/> — the Manager only, per
/// registration form v1.2 ("Manage lighting poles and lighting assets"); the System Admin reads but
/// does not write (D-R12). Reading is <see cref="LuxMapPolicies.ReadNetwork"/>, which names all four
/// roles. Contract v1.7 section 2 holds the matrix.
/// </para>
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/assets")]
public sealed class AssetsController(
    AssetCrudService service,
    ICommuneScopeAccessor scopeAccessor) : ControllerBase
{
    /// <summary>Complete inventory in named asset worksheets, including retired fittings (WB-19, SELF-SIGNED).</summary>
    [HttpGet("export/workbook")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, Export.AssetExportWorkbook.ContentType)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> ExportWorkbookAsync(
        [FromServices] Export.AssetExportWorkbook workbook,
        [FromQuery(Name = "commune_id")] string[]? communeId,
        CancellationToken ct)
    {
        var communes = CommuneFilter.Narrow(scopeAccessor.Scope, communeId);
        var bytes = await workbook.WriteAsync(communes, ct);
        var day = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return File(bytes, Export.AssetExportWorkbook.ContentType, $"assets-{day}.xlsx");
    }

    // ── BE-12b reads ──────────────────────────────────────────────────────────────────────────
    //
    // These returned PagedResult<string> — ids only — from BE-12a until 22/09/2026, a placeholder
    // held open while three questions were decided: does the section 5.1 ban on emitting
    // external_ref, data_source and feeder_id bind the INVENTORY surface too? It does not, and
    // docs/review/BE-12b-read-shape.md carries why for each.
    //
    // Every inventory read names ReadNetwork, which admits all four roles (Contract v1.7 section 2).

    /// <summary>Road segments in the caller's communes, paged.</summary>
    /// <remarks>
    /// <c>missing_geometry=true</c> keeps only segments with no drawn route yet (ROAD-SEGMENT-GEOM-NULL RG-5, SELF-SIGNED); <c>false</c> or absent is no
    /// restriction. Applied before the total and the page.
    /// <para>
    /// <c>near_segment_id</c> (repeatable, at most 200; SEGMENT-PROXIMITY, SELF-SIGNED) lists the OTHER segments nearest to the picked ones first,
    /// each with <c>distance_m</c>; segments with no route come last with a null distance. <c>radius_m</c> (more than 0, at most 50000, only with
    /// <c>near_segment_id</c>) keeps those within that many metres. A picked segment that is not visible is 404 <c>ASSET_NOT_FOUND</c>; one with no
    /// route is 409 <c>SEGMENT_GEOMETRY_REQUIRED</c>. <c>commune_id</c> narrows the results, not which segments may be picked.
    /// </para>
    /// </remarks>
    [HttpGet("segments")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<PagedResult<SegmentListItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PagedResult<SegmentListItem>>> ListSegmentsAsync(
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "missing_geometry")] bool missingGeometry,
        [FromQuery(Name = "near_segment_id")] string[]? nearSegmentId,
        [FromQuery(Name = "radius_m")] double? radiusM,
        PageQuery page, CancellationToken ct)
        => Ok(await service.ListSegmentsAsync(
            Narrow(communeId), page.ToPageRequest(), missingGeometry, SegmentNearby.From(nearSegmentId, radiusM), ct));

    /// <summary>One road segment, with its geometry as WKT.</summary>
    [HttpGet("segments/{segmentId}")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<SegmentDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SegmentDetail>> SegmentAsync(string segmentId, CancellationToken ct)
        => Ok(await service.SegmentAsync(segmentId, ct));

    /// <summary>Feeders in the caller's communes, paged.</summary>
    [HttpGet("feeders")]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<PagedResult<FeederListItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<FeederListItem>>> ListFeedersAsync(
        [FromQuery(Name = "commune_id")] string[]? communeId, PageQuery page, CancellationToken ct)
        => Ok(await service.ListFeedersAsync(Narrow(communeId), page.ToPageRequest(), ct));

    /// <summary>One feeder. <c>geom_wkt</c> is null for the usual case of no surveyed cable route.</summary>
    [HttpGet("feeders/{feederId}")]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<FeederDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FeederDetail>> FeederAsync(string feederId, CancellationToken ct)
        => Ok(await service.FeederAsync(feederId, ct));

    // ── CABINET — main electrical cabinets (drift CAB-1…CAB-8) ──────────────────────────────────
    //
    // ⚠️ SELF-SIGNED, not yet in the Contract: stable only once the next FW confirms it. Same rules as the other
    // three asset kinds — ReadNetwork reads, ManageAssets writes, commune_id from the body on create only, PUT is
    // a full replacement, DELETE lets the foreign keys decide.

    /// <summary>Cabinets in the caller's communes, paged, with the device mounted in each (CAB-8).</summary>
    [HttpGet("cabinets")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<PagedResult<CabinetListItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<CabinetListItem>>> ListCabinetsAsync(
        [FromQuery(Name = "commune_id")] string[]? communeId, PageQuery page, CancellationToken ct,
        [FromQuery(Name = "include_retired")] bool includeRetired = false)
        => Ok(await service.ListCabinetsAsync(Narrow(communeId), includeRetired, page.ToPageRequest(), ct));

    /// <summary>One cabinet. Absent and out of scope answer the same 404.</summary>
    [HttpGet("cabinets/{cabinetId}")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<CabinetDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CabinetDetail>> CabinetAsync(string cabinetId, CancellationToken ct)
        => Ok(await service.CabinetAsync(cabinetId, ct));

    [HttpPost("cabinets")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateCabinetAsync(
        [FromBody] CreateCabinetRequest request, CancellationToken ct)
        => CreatedAsset("cabinets", await service.CreateCabinetAsync(request, ct));

    /// <summary>Full replacement of a cabinet. <b>409</b> when a cabinet carrying a device would become <c>field</c>.</summary>
    [HttpPut("cabinets/{cabinetId}")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateCabinetAsync(
        string cabinetId, [FromBody] UpdateCabinetRequest request, CancellationToken ct)
    {
        await service.UpdateCabinetAsync(cabinetId, request, ct);
        return NoContent();
    }

    /// <summary>Takes a cabinet out of use. <b>409</b> while a feeder, a device or an open maintenance order holds it.</summary>
    [HttpPut("cabinets/{cabinetId}/retirement")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RetireCabinetAsync(string cabinetId, CancellationToken ct)
    {
        await service.RetireCabinetAsync(cabinetId, ct);
        return NoContent();
    }

    /// <summary>Puts a retired cabinet back in service.</summary>
    [HttpDelete("cabinets/{cabinetId}/retirement")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RestoreCabinetAsync(string cabinetId, CancellationToken ct)
    {
        await service.RestoreCabinetAsync(cabinetId, ct);
        return NoContent();
    }

    /// <summary>Deletes a cabinet. <b>409</b> while a feeder or a device still points at it.</summary>
    [HttpDelete("cabinets/{cabinetId}")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteCabinetAsync(string cabinetId, CancellationToken ct)
    {
        await service.DeleteCabinetAsync(cabinetId, ct);
        return NoContent();
    }

    /// <summary>
    /// Poles in the caller's communes, paged — the inventory list, NOT the map.
    /// </summary>
    /// <remarks>
    /// ⚠️ Not to be confused with <c>GET /api/v1/map/poles</c> (BE-14), which is the map layer: bbox
    /// required, GeoJSON, operational status. This one is a stocktake, and it carries the fields a
    /// person reconciling a spreadsheet needs — including <c>external_ref</c>, which the map is
    /// forbidden to emit.
    /// </remarks>
    [HttpGet("poles")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<PagedResult<PoleListItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<PoleListItem>>> ListPolesAsync(
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "unassigned_segment")] bool unassignedSegment,
        [FromQuery(Name = "missing_location")] bool missingLocation,
        PageQuery page, CancellationToken ct)
        => Ok(await service.ListPolesAsync(Narrow(communeId), page.ToPageRequest(), unassignedSegment, missingLocation, ct));

    /// <summary>One pole, with its geometry as WKT and its segment's name resolved.</summary>
    /// <remarks>
    /// Outside the caller's commune this is <b>404</b>, not 403 — Contract section 7 wants absence
    /// rather than a refusal that confirms the id exists somewhere else.
    /// </remarks>
    [HttpGet("poles/{poleId}")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<PoleDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PoleDetail>> PoleAsync(string poleId, CancellationToken ct)
        => Ok(await service.PoleAsync(poleId, ct));

    /// <summary>Create a segment with an optional unordered set of pole_ids, atomically.</summary>
    /// <remarks>
    /// <c>geom_wkt</c> is optional: absent or null creates a segment with no drawn route yet (ROAD-SEGMENT-GEOM-NULL RG-2); a blank or malformed WKT is 400.
    /// Poles can be assigned to such a segment; no corridor is measured until a route is drawn (RG-13).
    /// Absent or [] creates no membership; null is 400. Missing/hidden poles are 404;
    /// occupied poles or disallowed cross-commune assignments are 409 (ASSET-SEG-1, SELF-SIGNED).</remarks>
    [HttpPost("segments")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateSegmentAsync(
        [FromBody] CreateSegmentRequest request, CancellationToken ct)
        => CreatedAsset("segments", await service.CreateSegmentAsync(request, ct));

    [HttpPost("feeders")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateFeederAsync(
        [FromBody] CreateFeederRequest request, CancellationToken ct)
        => CreatedAsset("feeders", await service.CreateFeederAsync(request, ct));

    [HttpPost("poles")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreatePoleAsync(
        [FromBody] CreatePoleRequest request, CancellationToken ct)
        => CreatedAsset("poles", await service.CreatePoleAsync(request, ct));

    [HttpPost("fixtures")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateFixtureAsync(
        [FromBody] CreateFixtureRequest request, CancellationToken ct)
        => CreatedAsset("fixtures", await service.CreateFixtureAsync(request, ct));

    /// <summary>
    /// Replaces a road segment. <b>204</b>, never the updated object.
    /// </summary>
    /// <remarks>
    /// A FULL replacement: every writable field is sent every time, and <c>commune_id</c> is not one
    /// of them. The unordered pole_ids set is kept when absent, [] detaches visible poles, null is 400.
    /// Missing/hidden poles are 404; occupied poles or disallowed cross-commune assignments are 409.
    /// Membership and segment changes are atomic (ASSET-SEG-1, SELF-SIGNED).
    /// A changed geom_wkt that leaves a pole of the segment outside the survey corridor is 409 POLE_OFF_SEGMENT, counting
    /// poles the caller cannot see (ASSET-SEG-2, SELF-SIGNED).
    /// geom_wkt is required for a segment that already has a route (absent or null is 400 — a route never goes back to undrawn); for a segment
    /// without one, absent or null keeps it undrawn and a WKT draws it for the first time, which measures the corridor of every pole that has a
    /// position (ROAD-SEGMENT-GEOM-NULL RG-2, SELF-SIGNED).
    /// <para>
    /// 204 with no body, like every other write in this controller. Echoing the updated segment would
    /// publish a read shape, and that decision belongs to <b>BE-12b</b>.
    /// </para>
    /// </remarks>
    [HttpPut("segments/{segmentId}")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateSegmentAsync(
        string segmentId, [FromBody] UpdateSegmentRequest request, CancellationToken ct)
    {
        await service.UpdateSegmentAsync(segmentId, request, ct);
        return NoContent();
    }

    /// <summary>Replaces a feeder. <b>204</b>, never the updated object.</summary>
    /// <remarks>See <see cref="UpdateSegmentRequest"/> for the shared full-replacement rules.</remarks>
    [HttpPut("feeders/{feederId}")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateFeederAsync(
        string feederId, [FromBody] UpdateFeederRequest request, CancellationToken ct)
    {
        await service.UpdateFeederAsync(feederId, request, ct);
        return NoContent();
    }

    /// <summary>
    /// Replaces a pole. <b>204</b>, never the updated object.
    /// </summary>
    /// <remarks>
    /// ⚠️ <b>Omitting <c>feeder_id</c> CLEARS the pole's circuit</b>, because this is a full
    /// replacement rather than a patch. The narrow <c>PUT /assets/poles/{id}/feeder</c> is the
    /// endpoint for changing only the circuit, and it refuses a body that leaves the key out.
    /// </remarks>
    [HttpPut("poles/{poleId}")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdatePoleAsync(
        string poleId, [FromBody] UpdatePoleRequest request, CancellationToken ct)
    {
        await service.UpdatePoleAsync(poleId, request, ct);
        return NoContent();
    }

    /// <summary>
    /// Deletes a road segment. <b>204</b>, or <b>409</b> when a foreign key refuses.
    /// </summary>
    /// <remarks>
    /// Nothing checks in code whether the segment may go. <c>pole</c>, <c>fault</c> and
    /// <c>fault_cluster</c> hold it with RESTRICT — two of those in another module — so the database
    /// answers and the 409 carries the constraint that said no.
    /// </remarks>
    [HttpDelete("segments/{segmentId}")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteSegmentAsync(string segmentId, CancellationToken ct)
    {
        await service.DeleteSegmentAsync(segmentId, ct);
        return NoContent();
    }

    /// <summary>
    /// Deletes a feeder. <b>204</b>, or <b>409</b> when poles are still wired to it.
    /// </summary>
    /// <remarks>
    /// <c>pole.feeder_id</c> is RESTRICT and nullable, so a feeder with poles on it is refused rather
    /// than the poles being quietly unwired. Clearing a circuit is a per-pole decision made through
    /// <c>PUT /assets/poles/{id}/feeder</c>.
    /// </remarks>
    [HttpDelete("feeders/{feederId}")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteFeederAsync(string feederId, CancellationToken ct)
    {
        await service.DeleteFeederAsync(feederId, ct);
        return NoContent();
    }

    /// <summary>Retires a pole; open faults, unfinished orders and pending citizen reports refuse with 409 POLE_IN_USE.</summary>
    [HttpPut("poles/{poleId}/retirement")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RetirePoleAsync(string poleId, CancellationToken ct)
    {
        await service.RetirePoleAsync(poleId, ct);
        return NoContent();
    }

    /// <summary>
    /// Deletes a pole outright. <b>204</b>, or <b>409</b> when a foreign key refuses.
    /// </summary>
    /// <remarks>
    /// Poles are the one asset with a DELETE, and fixtures deliberately still have none: retiring a
    /// lamp is a real event that <c>removed_date</c> records, while a pole row typed in by mistake is
    /// not an event at all. Marking such a row retired would write down something that never happened.
    /// <para>
    /// Nothing checks in code whether the pole may go — <c>fault</c> and <c>lux_reading</c> hold it
    /// with RESTRICT, so the database answers, and the 409 carries the constraint that said no.
    /// </para>
    /// </remarks>
    [HttpDelete("poles/{poleId}")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeletePoleAsync(string poleId, CancellationToken ct)
    {
        await service.DeletePoleAsync(poleId, ct);
        return NoContent();
    }

    /// <summary>
    /// Sets or clears the pole's feeder. <b>204</b>, never the updated object.
    /// </summary>
    /// <remarks>
    /// The topology repair BE-13 and RQ2 both stand on: <c>pole.feeder_id</c> is nullable and the FO-26
    /// mock set carries none, so most poles arrive with no circuit recorded and something has to be
    /// able to fill it in afterwards.
    /// <para>
    /// Answers 204 with no body on purpose. Echoing the updated pole would publish a read shape, and
    /// that decision belongs to <b>BE-12b</b>.
    /// </para>
    /// </remarks>
    [HttpPut("poles/{poleId}/feeder")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetPoleFeederAsync(
        string poleId, [FromBody] SetPoleFeederRequest request, CancellationToken ct)
    {
        await service.SetPoleFeederAsync(
            poleId, request.ReadFeederId(), TopologyLink.Read(request.FeederSource, "feeder_source"), ct);
        return NoContent();
    }

    /// <summary>
    /// Sets or clears the engineer's note on a pole (POLE-NOTE). Body <c>{ "note": "…" }</c>; <c>null</c> or
    /// blank clears it. At most 1000 characters.
    /// </summary>
    /// <remarks>
    /// Its own endpoint and capability: field engineers write notes on site without any other asset write.
    /// Managers can also set it from the create and edit forms; there, an absent key keeps the note.
    /// </remarks>
    [HttpPut("poles/{poleId}/note")]
    [Authorize(Policy = LuxMapPolicies.EditPoleNotes)]
    [ProducesResponseType<PoleNoteResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<PoleNoteResponse> SetPoleNoteAsync(string poleId, [FromBody] SetPoleNoteRequest request, CancellationToken ct)
        => service.SetPoleNoteAsync(poleId, request.ReadNote(), ct);

    /// <summary>
    /// Moves a pole to where it really stands (POLE-LOCATION). Body <c>{ "lat": …, "lng": … }</c>, EPSG:4326.
    /// </summary>
    /// <remarks>
    /// Only the position. The new point must stay within the survey corridor of the pole's own segment
    /// (<c>SurveyProcessing:RouteCorridorM</c>, 25 m), otherwise 409 <c>POLE_OFF_SEGMENT</c> and nothing is written. Every
    /// move is audited with the old and new coordinates; sending the position it already has changes nothing.
    /// </remarks>
    [HttpPut("poles/{poleId}/location")]
    [Authorize(Policy = LuxMapPolicies.EditPoleLocation)]
    [ProducesResponseType<PoleLocationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<PoleLocationResponse> SetPoleLocationAsync(string poleId, [FromBody] SetPoleLocationRequest request, CancellationToken ct)
        => service.SetPoleLocationAsync(poleId, request, ct);

    // ── BE-13 topology ────────────────────────────────────────────────────────────────────────
    //
    // ⚠️ PROVISIONAL — the Contract specifies no topology endpoint at all. Proposed in
    // docs/review/BE-13-topology-shape.md, registered as drift 46, NOT stable until the next FW
    // confirms it. Anything built on top of these routes must say its foundation is temporary.
    //
    // Topology reads use ReadNetwork, with the same four-role access as inventory reads.

    /// <summary>
    /// Every pole hanging off one circuit — the query BE-13 exists for, and CV-15's input.
    /// </summary>
    /// <remarks>
    /// A feeder outside the caller's commune answers <b>404</b>, not 403: the query filter makes the
    /// row not exist for them, and Contract section 7 asks for absence rather than a refusal that
    /// would confirm the id is real somewhere else.
    /// </remarks>
    [HttpGet("feeders/{feederId}/poles")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<PagedResult<TopologyPole>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<TopologyPole>>> ListPolesOnFeederAsync(
        string feederId, PageQuery page, CancellationToken ct)
        => Ok(await service.ListPolesOnFeederAsync(feederId, page.ToPageRequest(), ct));

    /// <summary>Every pole on one road segment — CV-05's input.</summary>
    /// <remarks>
    /// ⚠️ The result may include poles belonging to a DIFFERENT commune than the segment's owner, and
    /// that is correct: <c>road_class = inter_commune</c> means the road runs between communes
    /// (BE-REVIEW-02, constraint 1). Only the electrical circuit has to match its pole's commune.
    /// </remarks>
    [HttpGet("segments/{segmentId}/poles")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<PagedResult<TopologyPole>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<TopologyPole>>> ListPolesOnSegmentAsync(
        string segmentId, PageQuery page, CancellationToken ct)
        => Ok(await service.ListPolesOnSegmentAsync(segmentId, page.ToPageRequest(), ct));

    /// <summary>
    /// Poles on no circuit: what CV-05 still has to place, plus every solar pole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>The weakest part of the proposal, and it is flagged rather than hidden.</b> This path
    /// reads badly — these are not the poles OF any feeder. The alternatives were worse:
    /// <c>/assets/poles?feeder_id=none</c> bolts BE-13 onto the list endpoint whose shape is BE-12b's
    /// open question, and <c>/assets/poles/unassigned</c> takes a name out of the space BE-12b holds.
    /// Section 4 of the proposal asks the reviewer to choose; this route is the placeholder until
    /// they do.
    /// </para>
    /// <para>
    /// The only listing that carries <c>power_source</c>, because it is the only one where "solar, so
    /// no circuit" has to be told apart from "not assigned yet" — identical in the database otherwise.
    /// </para>
    /// </remarks>
    [HttpGet("feeders/poles")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<PagedResult<TopologyPole>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<TopologyPole>>> ListPolesWithoutFeederAsync(
        [FromQuery] bool unassigned,
        [FromQuery(Name = "commune_id")] string[]? communeId,
        PageQuery page,
        CancellationToken ct)
    {
        // Required and must be true. The route has no other meaning today, and refusing the bare path
        // keeps the door open for the reviewer to replace it without silently changing what an
        // existing caller gets back.
        if (!unassigned)
        {
            throw new LuxMapException(
                ErrorCodes.ValidationFailed,
                System.Net.HttpStatusCode.BadRequest,
                "This listing only answers unassigned=true.",
                new Dictionary<string, object?> { ["unassigned"] = "must be true" });
        }

        return Ok(await service.ListPolesWithoutFeederAsync(Narrow(communeId), page.ToPageRequest(), ct));
    }

    /// <summary>
    /// Corrects a fitting in service that was entered wrong (FIXTURE-EDIT, SELF-SIGNED). <b>204</b>, never the object.
    /// </summary>
    /// <remarks>
    /// A FULL replacement of type, power source, wattage, lamp count, install date and warranty; <c>note</c> absent =
    /// keep, <c>null</c> / blank = clear. The pole and <c>data_source</c> do not change. A retired fitting is 400. A
    /// fitting that was physically replaced is NOT edited: retire it and record the new one.
    /// </remarks>
    [HttpPut("fixtures/{fixtureId}")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateFixtureAsync(
        string fixtureId, [FromBody] UpdateFixtureRequest request, CancellationToken ct)
    {
        await service.UpdateFixtureAsync(fixtureId, request, ct);
        return NoContent();
    }

    /// <summary>
    /// Retires a lamp by setting <c>removed_date</c>. There is no DELETE — the equipment history is
    /// the reason the table exists.
    /// </summary>
    [HttpPut("fixtures/{fixtureId}/removal")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RetireFixtureAsync(
        string fixtureId, [FromBody] RetireFixtureRequest request, CancellationToken ct)
    {
        await service.RetireFixtureAsync(fixtureId, request.RemovedDate!.Value, ct);
        return NoContent();
    }

    /// <summary>
    /// 201 with a <c>Location</c> header and NO body.
    /// </summary>
    /// <remarks>
    /// The id is the one thing the caller cannot work out for itself, and the header carries it
    /// without committing to a representation BE-12b has not settled yet.
    /// </remarks>
    private IActionResult CreatedAsset(string collection, string id)
        => Created($"/api/v1/assets/{collection}/{id}", null);

    /// <summary>
    /// The <c>commune_id</c> query parameter NARROWS inside the permitted scope; it never widens it.
    /// Out of scope is 403 <c>COMMUNE_FORBIDDEN</c> (Contract section 7) — the query filter alone
    /// would answer 200 with an empty list, which tells the caller nothing.
    /// </summary>
    private IReadOnlyList<string>? Narrow(string[]? communeId)
        => CommuneFilter.Narrow(scopeAccessor.Scope, communeId);
}

/// <summary>
/// Body of the feeder assignment endpoint: <c>{ "feeder_id": "FDR-001" }</c> or
/// <c>{ "feeder_id": null }</c>.
/// </summary>
/// <remarks>
/// ⚠️ <b>Held as a <see cref="JsonElement"/> so an ABSENT key and an explicit <c>null</c> stay
/// distinguishable.</b> Everywhere else in this module a required field is <c>nullable +
/// [Required]</c>, but that pattern cannot express this endpoint: <c>[Required]</c> rejects
/// <c>null</c>, and <c>null</c> is a legitimate value here — a <c>solar_all_in_one</c> pole is on no
/// circuit at all.
/// <para>
/// Dropping the distinction and reading a missing key as <c>null</c> was the alternative, and it
/// would mean an empty or malformed body silently CLEARS a pole's circuit. This module already
/// decided that question the other way for <c>SERVER_OWNED_FIELD</c>: reject loudly rather than act
/// on a guess about what the caller meant.
/// </para>
/// </remarks>
public sealed record SetPoleFeederRequest
{
    public JsonElement FeederId { get; init; }

    /// <summary>
    /// Provenance of the relation (TOPO-INFER TI-2): <c>verified</c> | <c>inferred</c>. Optional — absent means <c>inferred</c>
    /// for a new or moved feeder, KEEP when the feeder stays; <c>null</c> with a feeder, or a label with <c>feeder_id: null</c>, is 400.
    /// </summary>
    public JsonElement FeederSource { get; init; }

    /// <summary>The feeder id, or <c>null</c> to clear. Throws when the key was not sent at all.</summary>
    public string? ReadFeederId() => FeederId.ValueKind switch
    {
        JsonValueKind.String => FeederId.GetString(),
        JsonValueKind.Null => null,
        JsonValueKind.Undefined => throw new LuxMapException(
            ErrorCodes.ValidationFailed,
            HttpStatusCode.BadRequest,
            "feeder_id is required. Send null to record that the pole is on no circuit.",
            new Dictionary<string, object?> { ["feeder_id"] = "missing" }),
        _ => throw new LuxMapException(
            ErrorCodes.ValidationFailed,
            HttpStatusCode.BadRequest,
            "feeder_id must be a string or null.",
            new Dictionary<string, object?> { ["feeder_id"] = FeederId.ValueKind.ToString().ToLowerInvariant() }),
    };
}

/// <summary>Body of the fixture retirement endpoint.</summary>
public sealed record RetireFixtureRequest
{
    [System.ComponentModel.DataAnnotations.Required]
    public DateOnly? RemovedDate { get; init; }
}
