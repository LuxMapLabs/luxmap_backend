namespace LuxMap.Modules.Assets;

/// <summary>Latest completed repair per pole, within the caller's query filters. Missing poles have no entry.</summary>
public interface IPoleMaintenanceLookup
{
    Task<IReadOnlyDictionary<string, PoleMaintenance>> ReadAsync(IReadOnlyCollection<string> poleIds, CancellationToken ct);
}

/// <summary>A completed repair covering the pole (POLE-LAST-MAINTENANCE).</summary>
public sealed record PoleMaintenance(DateTime CompletedAt, string WorkOrderId);
