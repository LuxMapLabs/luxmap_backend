using Asp.Versioning;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LuxMap.Modules.Admin.Communes;

/// <summary>
/// Communes, their map frames and outlines for the system admin (COMMUNE-BBOX, COMMUNE-BOUNDARY). A user's map opens on the
/// frames of their communes — <c>GET /auth/me</c> → <c>communes[]</c>, <c>map_bounds</c>. Assigning people to communes is <c>/admin/users</c>.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin/communes")]
[ClientSurface(ClientSurface.Web)]
public sealed class AdminCommunesController(CommuneAdminService service) : ControllerBase
{
    /// <summary>Every commune, oldest first.</summary>
    [HttpGet]
    [Authorize(Policy = LuxMapPolicies.ManageCommunes)]
    public Task<PagedResult<CommuneItem>> List(PageQuery page, CancellationToken ct) => service.ListAsync(page.ToPageRequest(), ct);

    [HttpGet("{id}")]
    [Authorize(Policy = LuxMapPolicies.ManageCommunes)]
    [ProducesResponseType<CommuneItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<CommuneItem> Detail(string id, CancellationToken ct) => service.GetAsync(id, ct);

    /// <summary>Creates a commune. The frame and GeoJSON boundary are optional and saved together.</summary>
    [HttpPost]
    [Authorize(Policy = LuxMapPolicies.ManageCommunes)]
    [ProducesResponseType<CommuneItem>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommuneItem>> Create([FromBody] CreateCommuneRequest request, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await service.CreateAsync(request, ct));

    /// <summary>
    /// Replaces the name and the frame. Both keys are required; <c>"bbox": null</c> clears the frame.
    /// An optional GeoJSON boundary can be changed in the same write.
    /// </summary>
    [HttpPut("{id}")]
    [Authorize(Policy = LuxMapPolicies.ManageCommunes)]
    [ProducesResponseType<CommuneItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<CommuneItem> Update(string id, [FromBody] UpdateCommuneRequest request, CancellationToken ct)
        => service.UpdateAsync(id, request, ct);

    /// <summary>Activates or deactivates the commune for field engineer sign-in and token refresh.</summary>
    [HttpPut("{id}/status")]
    [Authorize(Policy = LuxMapPolicies.ManageCommunes)]
    [ProducesResponseType<CommuneItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<CommuneItem> UpdateStatus(string id, [FromBody] UpdateCommuneStatusRequest request, CancellationToken ct)
        => service.UpdateStatusAsync(id, request.IsActive, ct);

    /// <summary>
    /// Sets the commune's outline (COMMUNE-BOUNDARY) from a GeoJSON <c>Polygon</c> or <c>MultiPolygon</c>, EPSG:4326,
    /// <c>[lng, lat]</c>; <c>"boundary": null</c> clears it. The outline is the rule that refuses new or moved point assets outside it
    /// (COMMUNE-BOUNDARY-GUARD); it never hides an existing asset and never decides a commune.
    /// </summary>
    [HttpPut("{id}/boundary")]
    [Authorize(Policy = LuxMapPolicies.ManageCommunes)]
    [ProducesResponseType<CommuneItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<CommuneItem> UpdateBoundary(string id, [FromBody] UpdateCommuneBoundaryRequest request, CancellationToken ct)
        => service.UpdateBoundaryAsync(id, request, ct);
}
