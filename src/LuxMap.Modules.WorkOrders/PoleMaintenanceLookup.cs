using LuxMap.Modules.Assets;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.WorkOrders;

/// <summary>One set-based query for a page of poles; coverage is shared with GET /work-orders/{id}/poles.</summary>
public sealed class PoleMaintenanceLookup(LuxMapDbContext db, WorkOrderPoleService poles) : IPoleMaintenanceLookup
{
    public async Task<IReadOnlyDictionary<string, PoleMaintenance>> ReadAsync(IReadOnlyCollection<string> poleIds, CancellationToken ct)
    {
        if (poleIds.Count == 0) return new Dictionary<string, PoleMaintenance>();

        var repairs = db.Set<WorkOrder>().AsNoTracking().Where(w => w.TaskKind == TaskKind.Repair
            && (w.WoStatus == WorkOrderStatus.Done || w.WoStatus == WorkOrderStatus.Verified)
            && w.CompletedAt != null);
        var latest = await poles.CoveredPoles(repairs).AsNoTracking()
            .Where(x => poleIds.Contains(x.Pole.PoleId))
            .GroupBy(x => x.Pole.PoleId)
            .Select(g => g.OrderByDescending(x => x.Order.CompletedAt)
                .ThenByDescending(x => x.Order.CreatedAt)
                .ThenByDescending(x => x.Order.WorkOrderId.Length).ThenByDescending(x => x.Order.WorkOrderId)
                .Select(x => new { x.Pole.PoleId, CompletedAt = x.Order.CompletedAt!.Value, x.Order.WorkOrderId }).First())
            .ToListAsync(ct);
        return latest.ToDictionary(x => x.PoleId, x => new PoleMaintenance(x.CompletedAt, x.WorkOrderId));
    }
}
