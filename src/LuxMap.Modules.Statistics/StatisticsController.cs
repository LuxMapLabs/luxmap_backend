using System.Net;
using Asp.Versioning;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Csv;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LuxMap.Modules.Statistics;

/// <summary>Dashboard figures for the Superior and the Manager (BE-28, BE-31). <b>SELF-SIGNED</b> — drift "BE-28" / "BE-31", provisional until FW.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/statistics")]
public sealed class StatisticsController(StatisticsService service, ICommuneScopeAccessor scopeAccessor) : ControllerBase
{
    /// <summary>Send a dashboard PDF to the commune's active Superiors or to the signed-in Manager.</summary>
    [HttpPost("report-email")]
    [Authorize(Policy = LuxMapPolicies.SendStatisticsReport)]
    [EnableRateLimiting(LuxMapRateLimits.ReportMail)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ReportEmailService.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ReportEmailService.MaxRequestBytes,
        MemoryBufferThreshold = ReportEmailService.MaxRequestBytes)]
    [UploadBodyLimit(ReportEmailService.MaxRequestBytes, ErrorCodes.ReportFileTooLarge)]
    [ProducesResponseType<ReportEmailResult>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ReportEmailResult>> SendReportEmailAsync(IFormFile? file, [FromForm] string? target,
        [FromForm(Name = "segment_id")] string? segmentId, [FromForm] string? note,
        [FromForm] string? from, [FromForm] string? to,
        [FromServices] ReportEmailService reports, CancellationToken ct)
    {
        if (Request.Form.ContainsKey("recipients") || Request.Form.Files.GetFiles("recipients").Count > 0)
            throw ReportEmailService.Invalid("recipients", "Người nhận do LuxMap xác định.");
        if (Request.Form.Files.GetFiles("file").Count > 1)
            throw ReportEmailService.Invalid("file", "Chỉ được gửi một file PDF.");
        return Accepted(await reports.SendAsync(file, target, segmentId, note, from, to, ct));
    }

    /// <summary>Delivery status of a queued report mail.</summary>
    [HttpGet("report-email/{dispatchId:guid}")]
    [Authorize(Policy = LuxMapPolicies.SendStatisticsReport)]
    [ProducesResponseType<ReportEmailResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<ReportEmailResult> GetReportEmailAsync(Guid dispatchId, [FromServices] ReportEmailService reports, CancellationToken ct)
        => reports.GetAsync(dispatchId, ct);

    /// <summary>The commune's automatic report mails: switches, next runs, recipients and the latest dispatches.</summary>
    [HttpGet("report-schedule")]
    [Authorize(Policy = LuxMapPolicies.SendStatisticsReport)]
    [ProducesResponseType<ReportScheduleView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public Task<ReportScheduleView> GetReportScheduleAsync([FromServices] ReportScheduleService schedules, CancellationToken ct)
        => schedules.GetAsync(ct);

    /// <summary>Switch the weekly and monthly report mails to the commune's Superiors on or off.</summary>
    [HttpPut("report-schedule")]
    [Authorize(Policy = LuxMapPolicies.SendStatisticsReport)]
    [ProducesResponseType<ReportScheduleView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public Task<ReportScheduleView> PutReportScheduleAsync([FromBody] ReportScheduleRequest request,
        [FromServices] ReportScheduleService schedules, CancellationToken ct)
        => schedules.SetAsync(request, ct);

    /// <summary>Poles by fixture status, one row per group; <c>data_source</c> is always a group.</summary>
    /// <remarks>
    /// <c>group_by</c> adds <c>commune</c> and/or <c>segment</c>. <c>data_source</c> defaults to everything except
    /// <c>calibration_rig</c>, as on the map. A pole no sweep has covered counts as <c>unknown</c> AND in
    /// <c>never_surveyed</c>. Only groups that have poles come back. <c>as_of=YYYY-MM-DD</c> gives the figures at the end of
    /// that night, rebuilt from the recorded observations: the poles standing then, each at its latest observation by then.
    /// </remarks>
    [HttpGet("fixture-status")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<FixtureStatusStatistics>(StatusCodes.Status200OK, "application/json")]
    [CsvExport]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<FixtureStatusStatistics>> FixtureStatusAsync(
        [FromQuery(Name = "group_by")] string? groupBy,
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "segment_id")] string? segmentId,
        [FromQuery(Name = "data_source")] string? dataSource,
        [FromQuery(Name = "as_of")] DateOnly? asOf,
        [FromQuery] string? format,
        CancellationToken ct)
    {
        var csv = CsvExport.IsRequested(format);
        var body = await service.FixtureStatusAsync(
            new FixtureStatusQuery(
                WireEnum.ParseCsv<StatisticsDimension>(groupBy, "group_by") ?? [],
                CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
                string.IsNullOrWhiteSpace(segmentId) ? null : segmentId.Trim(),
                WireEnum.ParseCsv<DataSource>(dataSource, "data_source"),
                asOf),
            ct);
        if (!csv) return body;
        return body.AsOfNight is { } night ? Csv(body.Rows, "fixture-status", night) : Csv(body.Rows, "fixture-status", body.AsOf);
    }

    /// <summary>Citizen feedback queue items by status (ST-13).</summary>
    /// <remarks>
    /// Optional inclusive from/to bounds filter night_of, with no default window. data_source is the pole's
    /// provenance recorded on CitizenReport; calibration_rig is excluded unless explicitly requested.
    /// data_source always groups first, followed by group_by=commune,segment in request order.
    /// segment_id is null when not grouping by segment, or means unassigned poles when grouping by segment.
    /// resolution_rate = (accepted + merged + rejected) / total, rounded to 4 decimals away from zero.
    /// Counts CitizenReport items, never individual submissions; format=csv exports rows only.
    /// </remarks>
    [HttpGet("citizen-feedback")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<CitizenFeedbackStatistics>(StatusCodes.Status200OK, "application/json")]
    [CsvExport]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<CitizenFeedbackStatistics>> CitizenFeedbackAsync(
        [FromQuery(Name = "group_by")] string? groupBy,
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "segment_id")] string? segmentId,
        [FromQuery(Name = "data_source")] string? dataSource,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? format,
        CancellationToken ct)
    {
        var csv = CsvExport.IsRequested(format);
        var body = await service.CitizenFeedbackAsync(
            new CitizenFeedbackQuery(
                WireEnum.ParseCsv<CitizenFeedbackDimension>(groupBy, "group_by") ?? [],
                CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
                string.IsNullOrWhiteSpace(segmentId) ? null : segmentId.Trim(),
                WireEnum.ParseCsv<DataSource>(dataSource, "data_source"), from, to), ct);
        return csv ? Csv(body.Rows, "citizen-feedback", body.AsOf) : body;
    }

    /// <summary>How the ON / OFF model's photo hints screen citizen QR reports (ST-14) — for the Manager's dashboard.</summary>
    /// <remarks>
    /// Reads the hints already stored; never runs the model (hints run when a Manager first opens a report, so unopened
    /// reports are <c>not_analyzed</c>). One block per <c>data_source</c> of the pole, <c>calibration_rig</c> excluded unless
    /// asked for. Optional inclusive <c>from</c>/<c>to</c> filter <c>night_of</c>, no default window. Verdict per report:
    /// <c>cv_off</c> = a photo dark and none lit; <c>cv_on</c> = a photo lit and none dark; <c>inconclusive</c> = analyzed
    /// but neither (or both); <c>not_analyzed</c>; <c>no_photo</c>. <c>contradicted</c> = citizens said the lamp is out
    /// and the model saw it lit. <c>pending</c> repeats <c>by_verdict</c> and <c>contradicted</c> over reports still
    /// <c>pending</c> only (CCA-7). <c>agreement</c> compares the verdict with the Manager's decision on decided
    /// <c>lamp_out</c> reports — a match rate, not precision / recall. JSON only: <c>format=csv</c> is 400.
    /// </remarks>
    [HttpGet("citizen-screening")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<CitizenScreeningStatistics>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<CitizenScreeningStatistics> CitizenScreeningAsync(
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "segment_id")] string? segmentId,
        [FromQuery(Name = "data_source")] string? dataSource,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? format,
        CancellationToken ct)
    {
        // Nested blocks have no flat CSV form (ST-14 / D-11); citizen-feedback exports the queue counts.
        if (CsvExport.IsRequested(format))
            throw new LuxMapException(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest,
                "citizen-screening is JSON only; use citizen-feedback for CSV.",
                new Dictionary<string, object?> { ["field"] = "format" });
        return await service.CitizenScreeningAsync(
            new CitizenScreeningQuery(
                CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
                string.IsNullOrWhiteSpace(segmentId) ? null : segmentId.Trim(),
                WireEnum.ParseCsv<DataSource>(dataSource, "data_source"), from, to), ct);
    }

    /// <summary>Repair work orders finished in the nights <c>from</c>..<c>to</c>, on time or late, plus those overdue at the end of <c>to</c>.</summary>
    /// <remarks>
    /// Nights, not calendar days: a repair finished at 01:00 belongs to the night before, like the agenda. Both
    /// bounds are optional — the last 30 nights by default. <c>group_by=commune</c> splits by commune;
    /// <c>group_by=segment</c> is not supported. Optional <c>task_kind</c> (CSV) counts other kinds of order too; with it,
    /// an order without a due date is judged against its scheduled date. Absent: repair orders on their due date. Optional <c>segment_id</c> filters by the work order's single
    /// assigned segment, including <c>open_overdue</c>. Blank values mean no filter; only groups with data return.
    /// </remarks>
    [HttpGet("repair-timeliness")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<RepairTimelinessStatistics>(StatusCodes.Status200OK, "application/json")]
    [CsvExport]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<RepairTimelinessStatistics>> RepairTimelinessAsync(
        [FromQuery(Name = "group_by")] string? groupBy,
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "segment_id")] string? segmentId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? format,
        [FromQuery(Name = "task_kind")] string? taskKind,
        CancellationToken ct)
    {
        var csv = CsvExport.IsRequested(format);
        var body = await service.RepairTimelinessAsync(
            new RepairTimelinessQuery(
                WireEnum.ParseCsv<StatisticsDimension>(groupBy, "group_by") ?? [],
                CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
                string.IsNullOrWhiteSpace(segmentId) ? null : segmentId.Trim(),
                from,
                to,
                WireEnum.ParseCsv<TaskKind>(taskKind, "task_kind")),
            ct);
        return csv ? Csv(body.Rows, "repair-timeliness", body.AsOf) : body;
    }

    /// <summary>Work orders by raw status, optionally grouped by commune and task kind (SELF-SIGNED, ST-12).</summary>
    /// <remarks>
    /// Optional inclusive <c>from</c>/<c>to</c> bounds filter <c>scheduled_date</c>; either bound excludes
    /// unscheduled orders. Without bounds, all orders count, including unscheduled ones; there is no default window.
    /// <c>segment_id</c> matches the order's segment OR a work_order_segment target. A survey with several targets
    /// counts once for each matching segment query, so adding figures across segment queries can count it repeatedly.
    /// <c>group_by</c> accepts commune and task_kind, in input order. Only populated groups are returned.
    /// </remarks>
    [HttpGet("work-orders")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<WorkOrderStatusStatistics>(StatusCodes.Status200OK, "application/json")]
    [CsvExport]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<WorkOrderStatusStatistics>> WorkOrdersAsync(
        [FromQuery(Name = "group_by")] string? groupBy,
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "segment_id")] string? segmentId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? format,
        CancellationToken ct)
    {
        var csv = CsvExport.IsRequested(format);
        var body = await service.WorkOrdersAsync(
            new WorkOrderStatusQuery(
                WireEnum.ParseCsv<WorkOrderStatisticsDimension>(groupBy, "group_by") ?? [],
                CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
                string.IsNullOrWhiteSpace(segmentId) ? null : segmentId.Trim(),
                from,
                to),
            ct);
        return csv ? Csv(body.Rows, "work-orders", body.AsOf) : body;
    }

    /// <summary>Poles with the warranty of their lamp in service, soonest expiry first (BE-31, drift W-4).</summary>
    /// <remarks>
    /// <c>warranty_status</c> is worked out against today in the communes' zone: <c>expired</c> before today, <c>expiring</c>
    /// from today through <c>today + within_days</c> (default 90), <c>active</c> after, <c>unknown</c> when no expiry is on
    /// record or no lamp is in service. <c>data_source</c> is the pole's and defaults to everything except
    /// <c>calibration_rig</c>. <c>format=csv</c> returns every matching row (no paging, at most 10 000 — else 413).
    /// <c>as_of=YYYY-MM-DD</c> reads that calendar day as today, over the poles and fittings in place at its end.
    /// </remarks>
    [HttpGet("warranty")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<WarrantyList>(StatusCodes.Status200OK, "application/json")]
    [CsvExport]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<WarrantyList>> WarrantyAsync(
        [FromQuery] string? status,
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "segment_id")] string? segmentId,
        [FromQuery(Name = "data_source")] string? dataSource,
        [FromQuery(Name = "within_days")] int? withinDays,
        [FromQuery(Name = "as_of")] DateOnly? asOf,
        [FromQuery] string? format,
        PageQuery page,
        CancellationToken ct)
    {
        var csv = CsvExport.IsRequested(format);
        var body = await service.WarrantyAsync(
            new WarrantyQuery(
                WireEnum.ParseCsv<WarrantyStatus>(status, "status"),
                CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
                string.IsNullOrWhiteSpace(segmentId) ? null : segmentId.Trim(),
                WireEnum.ParseCsv<DataSource>(dataSource, "data_source"),
                withinDays,
                asOf),
            csv ? null : page.ToPageRequest(),
            ct);
        return csv ? Csv(body.Items, "warranty", body.Today) : body;
    }

    /// <summary>Warranty inventory of fixtures in service, cabinets and IoT nodes, with counts split by source.</summary>
    /// <remarks>
    /// Includes every data source by default. Counts ignore asset_kind and status. within_days changes the expiring window
    /// (default 90). status accepts no_warranty for in-service fixtures whose expiry equals their install date.
    /// </remarks>
    [HttpGet("asset-warranty")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<AssetWarrantyList>(StatusCodes.Status200OK, "application/json")]
    [CsvExport]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<AssetWarrantyList>> AssetWarrantyAsync(
        [FromQuery(Name = "asset_kind")] string? assetKind,
        [FromQuery] string? status,
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "data_source")] string? dataSource,
        [FromQuery(Name = "within_days")] int? withinDays,
        [FromQuery] string? format, PageQuery page, CancellationToken ct)
    {
        var csv = CsvExport.IsRequested(format);
        var body = await service.AssetWarrantyAsync(new AssetWarrantyQuery(
            WireEnum.ParseCsv<WarrantyAssetKind>(assetKind, "asset_kind"),
            WireEnum.ParseCsv<AssetWarrantyStatus>(status, "status"),
            CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
            WireEnum.ParseCsv<DataSource>(dataSource, "data_source"), withinDays), csv ? null : page.ToPageRequest(), ct);
        return csv ? Csv(body.Items, "asset-warranty", body.Today) : body;
    }

    /// <summary>Faults detected and resolved in the nights <c>from</c>..<c>to</c>, and those still open at their end.</summary>
    /// <remarks>
    /// The last 30 nights by default. One row per <c>data_source</c> (default: all but <c>calibration_rig</c>) and fault type.
    /// <c>segment_id</c> matches the fault's segment, as on <c>GET /faults</c>.
    /// </remarks>
    [HttpGet("faults")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<FaultPeriodStatistics>(StatusCodes.Status200OK, "application/json")]
    [CsvExport]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<FaultPeriodStatistics>> FaultsAsync(
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "segment_id")] string? segmentId,
        [FromQuery(Name = "data_source")] string? dataSource,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? format,
        CancellationToken ct)
    {
        var csv = CsvExport.IsRequested(format);
        var body = await service.FaultsAsync(
            new FaultPeriodQuery(
                CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
                string.IsNullOrWhiteSpace(segmentId) ? null : segmentId.Trim(),
                WireEnum.ParseCsv<DataSource>(dataSource, "data_source"), from, to), ct);
        return csv ? Csv(body.Rows, "faults", body.To) : body;
    }

    /// <summary>Repair work orders overdue at the end of night <c>to</c> (tonight by default), longest first.</summary>
    /// <remarks>The list behind <c>open_overdue</c> of <c>repair-timeliness</c>. <c>format=csv</c> returns every row.</remarks>
    [HttpGet("overdue-repairs")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<OverdueRepairList>(StatusCodes.Status200OK, "application/json")]
    [CsvExport]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<OverdueRepairList>> OverdueRepairsAsync(
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "segment_id")] string? segmentId,
        [FromQuery] DateOnly? to,
        [FromQuery] string? format, PageQuery page, CancellationToken ct)
    {
        var csv = CsvExport.IsRequested(format);
        var body = await service.OverdueRepairsAsync(new OverdueRepairQuery(
            CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
            string.IsNullOrWhiteSpace(segmentId) ? null : segmentId.Trim(), to), csv ? null : page.ToPageRequest(), ct);
        return csv ? Csv(body.Items, "overdue-repairs", body.To) : body;
    }

    /// <summary>IoT diagnostic anomalies observed in the nights <c>from</c>..<c>to</c> (last 30 by default).</summary>
    /// <remarks>
    /// Every <c>data_source</c> by default. There is no history of normal, stale or silent nodes; <c>recorded_since</c> is
    /// where the anomaly record begins.
    /// </remarks>
    [HttpGet("iot-alerts")]
    [Authorize(Policy = LuxMapPolicies.ReadStatistics)]
    [ProducesResponseType<IotAlertStatistics>(StatusCodes.Status200OK, "application/json")]
    [CsvExport]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<IotAlertStatistics>> IotAlertsAsync(
        [FromQuery(Name = "commune_id")] string[]? communeId,
        [FromQuery(Name = "data_source")] string? dataSource,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? format,
        CancellationToken ct)
    {
        var csv = CsvExport.IsRequested(format);
        var body = await service.IotAlertsAsync(new IotAlertQuery(
            CommuneFilter.Narrow(scopeAccessor.Scope, communeId),
            WireEnum.ParseCsv<DataSource>(dataSource, "data_source"), from, to), ct);
        return csv ? Csv(body.Rows, "iot-alerts", body.To) : body;
    }

    private FileContentResult Csv<T>(IReadOnlyCollection<T> rows, string name, DateTime asOf)
        => Csv(rows, name, DateOnly.FromDateTime(asOf));

    private FileContentResult Csv<T>(IReadOnlyCollection<T> rows, string name, DateOnly day)
        => File(CsvExport.Write(rows, LuxMapJsonOptions.Default), CsvExport.ContentType, CsvExport.FileName(name, day));
}
