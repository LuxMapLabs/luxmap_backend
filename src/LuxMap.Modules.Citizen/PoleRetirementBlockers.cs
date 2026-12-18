using LuxMap.Modules.Assets;
using LuxMap.Persistence;
using Microsoft.EntityFrameworkCore;
using LuxMap.Modules.Citizen.Entities;

namespace LuxMap.Modules.Citizen;

public sealed class PoleRetirementBlockers(LuxMapDbContext db) : IPoleRetirementBlockers
{
    public string DetailKey => "citizen_report_ids";
    public Task<string[]> FindAsync(string poleId, CancellationToken ct)
    {
        return db.Set<CitizenReport>().Where(r => r.PoleId == poleId && r.Status == CitizenReportStatus.Pending).Select(r => r.ReportId).Distinct().ToArrayAsync(ct);
    }
}
