using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.Assets.Entities;

public enum MaintenanceAssetKind { Cabinet, IotNode, Pole }
public enum MaintenanceStatus { Unknown, Upcoming, Due, Overdue }

/// <summary>A human maintenance visit. Recorded facts are append-only; attribution and source are snapshots.</summary>
public sealed class AssetMaintenance : ICommuneScoped, IAudited, IImmutableRecord
{
    public string MaintenanceId { get; set; } = null!;
    public MaintenanceAssetKind AssetKind { get; set; }
    public string? CabinetId { get; set; }
    public string? NodeId { get; set; }
    public string? PoleId { get; set; }
    public required string CommuneId { get; set; }
    public DateTime PerformedAt { get; set; }
    public required string PerformedBy { get; set; }
    public required string Note { get; set; }
    public string? WorkOrderId { get; set; }
    public DataSource DataSource { get; set; }
    public Guid? ClientOpId { get; set; }
    public DateTime CreatedAt { get; set; }
}
