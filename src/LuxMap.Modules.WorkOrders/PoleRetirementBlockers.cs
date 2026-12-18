using LuxMap.Modules.Assets;
using LuxMap.Persistence;
using Microsoft.EntityFrameworkCore;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.WorkOrders;

public sealed class PoleRetirementBlockers(LuxMapDbContext db) : IPoleRetirementBlockers
{
    public string DetailKey => "work_order_ids";
    public Task<string[]> FindAsync(string poleId, CancellationToken ct)
    {
        var unfinished = db.Set<WorkOrder>().Where(w => w.WoStatus != WorkOrderStatus.Verified
            && w.WoStatus != WorkOrderStatus.Cancelled);
        return new WorkOrderPoleService(db).CoveredPoles(unfinished).Where(x => x.Pole.PoleId == poleId)
            .Select(x => x.Order.WorkOrderId).Distinct().ToArrayAsync(ct);
    }
}
