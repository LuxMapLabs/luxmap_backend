using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.Assets.Maintenance;

/// <summary>Scalar active-node metadata on the caller's context, so the combined due query stays in SQL.</summary>
public interface IMaintenanceNodeLookup
{
    IQueryable<MaintenanceNodeIdentity> Identities(LuxMapDbContext db);
    IQueryable<MaintenanceAssetRow> Query(LuxMapDbContext db);
    /// <summary>Scope check, shared device row lock, then fresh metadata. Caller owns the transaction.</summary>
    Task<MaintenanceAssetRow> LockAsync(LuxMapDbContext db, string nodeId, CancellationToken ct);
}

public sealed class MaintenanceAssetRow
{
    public MaintenanceAssetKind AssetKind { get; init; }
    public string AssetId { get; init; } = null!;
    public string? CabinetId { get; init; }
    public string CommuneId { get; init; } = null!;
    public DataSource DataSource { get; init; }
    public double? Lat { get; init; }
    public double? Lng { get; init; }
    public DateOnly? InstallDate { get; init; }
    public int? MaintenanceIntervalMonths { get; init; }
    public DateTime AssetCreatedAt { get; init; }
    /// <summary>When a cabinet was retired; devices are deleted rather than retired.</summary>
    public DateTime? AssetRetiredAt { get; init; }
}
