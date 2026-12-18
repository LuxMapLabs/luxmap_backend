namespace LuxMap.Modules.Assets;

/// <summary>Each owning module reports the records that still need this pole. Caller holds the pole row lock.</summary>
public interface IPoleRetirementBlockers
{
    string DetailKey { get; }
    Task<string[]> FindAsync(string poleId, CancellationToken ct);
}
