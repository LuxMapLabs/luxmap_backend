using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.Assets.Maintenance;

/// <summary>Manual history only. Asset commune/source and optional work-order linkage are server-owned.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CreateAssetMaintenanceRequest
{
    [Required] public MaintenanceAssetKind? AssetKind { get; init; }
    [Required, MaxLength(32)] public string? AssetId { get; init; }
    [Required] public DateTime? PerformedAt { get; init; }
    [Required, MaxLength(32)] public string? PerformedBy { get; init; }
    [Required] public string? Note { get; init; }
    [Required] public Guid? ClientOpId { get; init; }
}

public sealed record AssetMaintenanceItem
{
    public required string MaintenanceId { get; init; }
    public MaintenanceAssetKind AssetKind { get; init; }
    public required string AssetId { get; init; }
    public required string CommuneId { get; init; }
    public DateTime PerformedAt { get; init; }
    public required string PerformedBy { get; init; }
    public required string PerformedByName { get; init; }
    public required string Note { get; init; }
    public string? WorkOrderId { get; init; }
    public DataSource DataSource { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed record MaintenanceDates(DateTime? LastMaintainedAt, DateOnly? NextMaintenanceDue, MaintenanceStatus MaintenanceStatus,
    string? ActiveMaintenanceWorkOrderId);

public sealed record MaintenanceDueItem
{
    public MaintenanceAssetKind AssetKind { get; init; }
    public required string AssetId { get; init; }
    public string? CabinetId { get; init; }
    public required string CommuneId { get; init; }
    public DataSource DataSource { get; init; }
    public AssetLocation? Location { get; init; }
    public DateOnly? InstallDate { get; init; }
    public int? MaintenanceIntervalMonths { get; init; }
    public DateTime? LastMaintainedAt { get; init; }
    public DateOnly? NextMaintenanceDue { get; init; }
    public MaintenanceStatus MaintenanceStatus { get; init; }
    /// <summary>The unreleased maintenance order holding this asset (done and returned included); null when none.</summary>
    public string? ActiveMaintenanceWorkOrderId { get; init; }
}

/// <summary>Validated service filters; controllers use typed ISO binders and WireEnum for CSV values.</summary>
public sealed record MaintenanceHistoryFilter(MaintenanceAssetKind? AssetKind = null, string? AssetId = null,
    IReadOnlyList<string>? Communes = null, IReadOnlyList<DataSource>? Sources = null, string? WorkOrderId = null,
    string? PerformedBy = null, DateTime? From = null, DateTime? To = null, string Sort = "-performed_at");

public sealed record MaintenanceDueFilter(MaintenanceAssetKind? AssetKind = null, string? AssetId = null,
    IReadOnlyList<string>? Communes = null, IReadOnlyList<DataSource>? Sources = null, string? CabinetId = null,
    IReadOnlyList<MaintenanceStatus>? Statuses = null, DateOnly? DueFrom = null, DateOnly? DueTo = null,
    string Sort = "next_maintenance_due", DateOnly? AsOf = null);
