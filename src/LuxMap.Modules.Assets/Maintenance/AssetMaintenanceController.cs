using Asp.Versioning;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LuxMap.Modules.Assets.Maintenance;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/assets")]
public sealed class AssetMaintenanceController(AssetMaintenanceService service) : ControllerBase
{
    /// <summary>Manager-entered immutable maintenance history; same normalized client_op_id retry returns 200.</summary>
    [HttpPost("maintenance")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType<AssetMaintenanceItem>(StatusCodes.Status201Created)]
    [ProducesResponseType<AssetMaintenanceItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AssetMaintenanceItem>> CreateAsync([FromBody] CreateAssetMaintenanceRequest request, CancellationToken ct)
    {
        var (item, created) = await service.CreateAsync(request, ct);
        return created ? Created($"/api/v1/assets/maintenance/{item.MaintenanceId}", item) : Ok(item);
    }

    /// <summary>One recorded visit, including retained history of a deleted device.</summary>
    [HttpGet("maintenance/{maintenanceId}")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<AssetMaintenanceItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AssetMaintenanceItem>> GetAsync(string maintenanceId, CancellationToken ct)
        => Ok(await service.GetAsync(maintenanceId, ct));

    /// <summary>Recorded visits, newest performed time first. from/to are inclusive UTC timestamps.</summary>
    [HttpGet("maintenance")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<PagedResult<AssetMaintenanceItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<AssetMaintenanceItem>>> HistoryAsync(
        [FromQuery(Name = "asset_kind")] string? assetKind, [FromQuery(Name = "asset_id")] string? assetId,
        [FromQuery(Name = "commune_id")] string[]? communeId, [FromQuery(Name = "data_source")] string? dataSource,
        [FromQuery(Name = "work_order_id")] string? workOrderId, [FromQuery(Name = "performed_by")] string? performedBy,
        [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? sort, PageQuery page, CancellationToken ct)
        => Ok(await service.HistoryAsync(new(Kind(assetKind), assetId, communeId,
            WireEnum.ParseCsv<DataSource>(dataSource, "data_source"), workOrderId, performedBy, from, to, sort ?? "-performed_at"), page.ToPageRequest(), ct));

    /// <summary>Combined cabinet/node calendar, default status=due,overdue; unknown dates sort last in either direction.</summary>
    /// <remarks>
    /// <c>as_of=YYYY-MM-DD</c> reads that day as today: assets in place at its end, their last visit by then.
    /// <c>active_maintenance_work_order_id</c> and the maintenance interval stay today's values.
    /// </remarks>
    [HttpGet("maintenance-due")]
    [Authorize(Policy = LuxMapPolicies.ManageAssets)]
    [ProducesResponseType<PagedResult<MaintenanceDueItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<MaintenanceDueItem>>> DueAsync(
        [FromQuery(Name = "asset_kind")] string? assetKind, [FromQuery(Name = "asset_id")] string? assetId,
        [FromQuery(Name = "commune_id")] string[]? communeId, [FromQuery(Name = "data_source")] string? dataSource,
        [FromQuery(Name = "cabinet_id")] string? cabinetId, [FromQuery] string? status,
        [FromQuery(Name = "due_from")] DateOnly? dueFrom, [FromQuery(Name = "due_to")] DateOnly? dueTo,
        [FromQuery] string? sort, [FromQuery(Name = "as_of")] DateOnly? asOf, PageQuery page, CancellationToken ct)
        => Ok(await service.DueAsync(new(Kind(assetKind), assetId, communeId,
            WireEnum.ParseCsv<DataSource>(dataSource, "data_source"), cabinetId, WireEnum.ParseCsv<MaintenanceStatus>(status, "status"),
            dueFrom, dueTo, sort ?? "next_maintenance_due", asOf), page.ToPageRequest(), ct));

    private static MaintenanceAssetKind? Kind(string? raw) => raw is null ? null : WireEnum.Parse<MaintenanceAssetKind>(raw, "asset_kind");
}
