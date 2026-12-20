using System.ComponentModel.DataAnnotations;
using LuxMap.Modules.Faults;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LuxMap.Modules.WorkOrders;

public sealed class CompleteIotInspectionReportRequest
{
    [Required, StringLength(2000, MinimumLength = 1)] public string Note { get; init; } = null!;
}

[ApiController, Route("api/v1/iot/inspection-reports")]
public sealed class IotInspectionReportsController(IotInspectionReportService reports) : ControllerBase
{
    /// <summary>Lists field inspection reports, scoped to commune and assigned work order.</summary>
    [HttpGet, Authorize(Policy = LuxMapPolicies.ReadIotInspectionReports)]
    [ProducesResponseType<PagedResult<IotInspectionReportItem>>(200)]
    public Task<PagedResult<IotInspectionReportItem>> List([FromQuery] int? page, [FromQuery(Name="page_size")] int? pageSize,
        [FromQuery(Name="work_order_id")] string? workOrderId, [FromQuery(Name="fault_id")] string? faultId,
        [FromQuery] string? diagnosis, [FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
        => reports.List(PageRequest.Create(page, pageSize), workOrderId, faultId, diagnosis, from, to, ct);
    /// <summary>Reads an inspection conclusion, revision, evidence link and Admin completion.</summary>
    [HttpGet("{id:guid}"), Authorize(Policy = LuxMapPolicies.ReadIotInspectionReports)]
    [ProducesResponseType<IotInspectionReportItem>(200)]
    public Task<IotInspectionReportItem> Detail(Guid id, CancellationToken ct) => reports.Detail(id, ct);
    /// <summary>Manager forwards the latest verified IoT measurement report to Admin once.</summary>
    /// <remarks>Before forwarding, the report is pending_review and only Manager is notified. Requires a verified inspection and an open fault.</remarks>
    [HttpPost("{id:guid}/report-to-admin"), Authorize(Policy = LuxMapPolicies.ReviewFaults)]
    [ProducesResponseType<IotInspectionReportItem>(200)]
    [ProducesResponseType<LuxMap.Shared.Contracts.Errors.ApiErrorResponse>(400)]
    [ProducesResponseType<LuxMap.Shared.Contracts.Errors.ApiErrorResponse>(403)]
    [ProducesResponseType<LuxMap.Shared.Contracts.Errors.ApiErrorResponse>(404)]
    [ProducesResponseType<LuxMap.Shared.Contracts.Errors.ApiErrorResponse>(409)]
    public Task<IotInspectionReportItem> ReportToAdmin(Guid id, FaultAdminReportRequest request, CancellationToken ct)
        => reports.ReportToAdmin(id, request.Note, ct);

    /// <summary>Admin completes a forwarded IoT measurement report; closed faults retain their status.</summary>
    [HttpPost("{id:guid}/complete"), Authorize(Policy = LuxMapPolicies.MonitorSystem)]
    [ProducesResponseType<IotInspectionReportItem>(200)]
    [ProducesResponseType<LuxMap.Shared.Contracts.Errors.ApiErrorResponse>(400)]
    [ProducesResponseType<LuxMap.Shared.Contracts.Errors.ApiErrorResponse>(403)]
    [ProducesResponseType<LuxMap.Shared.Contracts.Errors.ApiErrorResponse>(404)]
    [ProducesResponseType<LuxMap.Shared.Contracts.Errors.ApiErrorResponse>(409)]
    public Task<IotInspectionReportItem> Complete(Guid id, CompleteIotInspectionReportRequest request, CancellationToken ct)
        => reports.Complete(id, request.Note, ct);
}
