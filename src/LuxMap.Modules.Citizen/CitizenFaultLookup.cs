using LuxMap.Modules.Citizen.Entities;
using LuxMap.Modules.WorkOrders;
using LuxMap.Persistence;

namespace LuxMap.Modules.Citizen;

public sealed class CitizenFaultLookup(LuxMapDbContext db) : ICitizenFaultLookup
{
    public IQueryable<string> AcceptedFaultIds() => db.Set<CitizenReport>()
        .Where(report => report.Status == CitizenReportStatus.Accepted && report.FaultId != null)
        .Select(report => report.FaultId!);
}
