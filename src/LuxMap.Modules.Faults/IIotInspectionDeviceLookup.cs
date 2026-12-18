namespace LuxMap.Modules.Faults;

/// <summary>Active device registration metadata; absent registrations remain unknown in snapshots.</summary>
public interface IIotInspectionDeviceLookup
{
    Task<IReadOnlyDictionary<string, string>> ServersAsync(IReadOnlyCollection<string> nodeIds, CancellationToken ct);
}
