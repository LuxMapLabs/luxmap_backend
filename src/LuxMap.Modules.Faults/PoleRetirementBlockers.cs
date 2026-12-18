using LuxMap.Modules.Assets;
using LuxMap.Persistence;
using Microsoft.EntityFrameworkCore;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.Faults;

public sealed class PoleRetirementBlockers(LuxMapDbContext db) : IPoleRetirementBlockers
{
    public string DetailKey => "fault_ids";
    public Task<string[]> FindAsync(string poleId, CancellationToken ct)
    {
        var open = FaultStatusSets.Open.ToArray();
        return db.Set<Fault>().Where(f => f.PoleId == poleId && open.Contains(f.FaultStatus)).Select(f => f.FaultId).Distinct().ToArrayAsync(ct);
    }
}
