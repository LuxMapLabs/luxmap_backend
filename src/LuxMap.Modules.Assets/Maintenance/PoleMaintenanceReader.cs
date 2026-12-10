using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Assets.Maintenance;

/// <summary>Combines the repair port with one grouped history query per page, preserving each source's query filters.</summary>
public sealed class PoleMaintenanceReader(LuxMapDbContext db, IPoleMaintenanceLookup repairs)
{
    public async Task<IReadOnlyDictionary<string, PoleMaintenanceSummary>> ReadAsync(IReadOnlyCollection<string> poleIds, CancellationToken ct)
    {
        if (poleIds.Count == 0) return new Dictionary<string, PoleMaintenanceSummary>();

        var result = (await repairs.ReadAsync(poleIds, ct)).ToDictionary(x => x.Key,
            x => new PoleMaintenanceSummary(x.Value.CompletedAt, PoleMaintenanceSource.Repair, x.Value.WorkOrderId));
        var visits = await db.Set<AssetMaintenance>().AsNoTracking()
            .Where(m => m.PoleId != null && poleIds.Contains(m.PoleId))
            .GroupBy(m => m.PoleId!)
            .Select(g => new { PoleId = g.Key, PerformedAt = g.Max(m => m.PerformedAt) })
            .ToListAsync(ct);
        foreach (var visit in visits)
        {
            // Equal timestamps retain the existing repair attribution deterministically.
            if (!result.TryGetValue(visit.PoleId, out var repair) || visit.PerformedAt > repair.LastMaintainedAt)
                result[visit.PoleId] = new(visit.PerformedAt, PoleMaintenanceSource.Maintenance, null);
        }
        return result;
    }
}
