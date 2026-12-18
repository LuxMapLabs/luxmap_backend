using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.WorkOrders;

/// <summary>
/// SURVEY-SLOT: one road, one survey order per scheduled date (cancelled orders free the slot). Every writer of a survey
/// order's date — create, reschedule, the recurring job — locks then asks here.
/// </summary>
internal static class SurveySlots
{
    /// <summary>Transaction-scoped, one per road, always in the same order so two multi-road writers cannot deadlock.</summary>
    public static async Task LockAsync(LuxMapDbContext db, IEnumerable<string> segmentIds, CancellationToken ct)
    {
        foreach (var segmentId in segmentIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"survey-slot:" + segmentId}, 0))", ct);
    }

    /// <summary>Reads across communes: a survey anchored elsewhere can already hold the road.</summary>
    public static Task<WorkOrderSegment?> FindAsync(LuxMapDbContext db, string[] segmentIds, DateOnly date,
        string? exceptWorkOrderId, CancellationToken ct)
        => db.Set<WorkOrderSegment>().IgnoreQueryFilters().AsNoTracking()
            .Where(link => segmentIds.Contains(link.SegmentId) && db.Set<WorkOrder>().IgnoreQueryFilters().Any(w => w.WorkOrderId == link.WorkOrderId
                && w.WorkOrderId != exceptWorkOrderId && w.TaskKind == TaskKind.Survey
                && w.WoStatus != WorkOrderStatus.Cancelled && w.ScheduledDate == date))
            .OrderBy(link => link.WorkOrderId.Length).ThenBy(link => link.WorkOrderId).ThenBy(link => link.Position)
            .FirstOrDefaultAsync(ct);
}
