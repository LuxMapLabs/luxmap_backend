namespace LuxMap.Modules.Assets.Maintenance;

public enum PoleMaintenanceSource { Repair, Maintenance }

/// <summary>The most recent visible repair or recorded visit; repairs retain attribution on equal timestamps.</summary>
public sealed record PoleMaintenanceSummary(DateTime LastMaintainedAt, PoleMaintenanceSource Source, string? WorkOrderId);
