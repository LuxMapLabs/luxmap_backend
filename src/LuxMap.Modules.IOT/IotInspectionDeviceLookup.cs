using LuxMap.Modules.Faults;
using LuxMap.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.IOT;

public sealed class IotInspectionDeviceLookup(LuxMapDbContext db) : IIotInspectionDeviceLookup
{
    public async Task<IReadOnlyDictionary<string, string>> ServersAsync(IReadOnlyCollection<string> nodeIds, CancellationToken ct)
        => await db.Set<IotSourceRegistration>().AsNoTracking().Where(s => nodeIds.Contains(s.NodeId))
            .ToDictionaryAsync(s => s.NodeId, s => s.ServerId, ct);
}
