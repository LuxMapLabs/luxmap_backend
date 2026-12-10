using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;

namespace LuxMap.Modules.WorkOrders.Entities;

/// <summary>Ordered maintenance targets; released on verify/cancel, retained across done/return.</summary>
public sealed class WorkOrderAssetTarget : ICommuneScoped, IAudited
{
    public required string WorkOrderId { get; set; }
    public int Position { get; set; }
    public required string CommuneId { get; set; }
    public MaintenanceAssetKind AssetKind { get; set; }
    public string? CabinetId { get; set; }
    public string? NodeId { get; set; }
    public DateTime? ReleasedAt { get; set; }
}
