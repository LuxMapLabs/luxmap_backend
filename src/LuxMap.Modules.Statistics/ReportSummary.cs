using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Warranty;
using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Contracts.Warranty;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Statistics;

/// <summary>The figures a report mail shows. Status and backlog are as of sending; detected faults are the period's.</summary>
internal sealed record ReportSummary(
    int Poles, int Normal, int Dim, int Out, int Unknown, IReadOnlyList<(string Segment, int Out)> OutBySegment,
    int Detected, int Open, int OpenUnassigned, int UnassignedSevere,
    int OverdueOrders, int LongestOverdueDays, int ExpiredWarranties)
{
    public static async Task<ReportSummary> LoadAsync(LuxMapDbContext db, WorkOrderAgendaOptions nights, TimeProvider clock,
        WarrantyCalendar warranty, string communeId, string? segmentId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var statistics = new StatisticsService(db, nights, clock, warranty);
        string[] communes = [communeId];

        var status = (await statistics.FixtureStatusAsync(
            new FixtureStatusQuery([StatisticsDimension.Segment], communes, segmentId, null), ct)).Rows;
        var faults = (await statistics.FaultsAsync(new FaultPeriodQuery(communes, segmentId, null, from, to), ct)).Rows;
        // Open now, whatever the period: the backlog is what the reader has to act on.
        var tonight = nights.NightOf(clock.GetUtcNow());
        var backlog = (await statistics.FaultsAsync(new FaultPeriodQuery(communes, segmentId, null, tonight, tonight), ct)).Rows;
        // The rule of the dashboard and its PDF, so the mail and the attachment agree: every unfinished order of any kind,
        // past its due date (the scheduled date when it has none) by the calendar, not awaiting a cancellation.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), nights.Zone()).DateTime);
        var orders = db.Set<WorkOrder>().Where(w => w.CommuneId == communeId
            && (w.WoStatus == WorkOrderStatus.Open || w.WoStatus == WorkOrderStatus.Assigned || w.WoStatus == WorkOrderStatus.InProgress)
            && w.CancellationRequestStatus != CancellationRequestStatus.Pending
            && (w.DueDate ?? w.ScheduledDate) < today);
        if (segmentId is not null) orders = orders.Where(w => w.SegmentId == segmentId);
        var overdue = await orders.CountAsync(ct);
        var earliest = await orders.MinAsync(w => w.DueDate ?? w.ScheduledDate, ct);
        var expired = await statistics.WarrantyAsync(
            new WarrantyQuery([WarrantyStatus.Expired], communes, segmentId, null, null), PageRequest.Create(pageSize: 1), ct);

        // Severe and still waiting for a plan: open, high or critical, and held by no work order.
        FaultStatus[] openStatuses = [.. FaultStatusSets.Open];
        var severe = db.Set<Fault>().Where(f => f.CommuneId == communeId && f.DataSource != DataSource.CalibrationRig
            && openStatuses.Contains(f.FaultStatus)
            && (f.Severity == Severity.High || f.Severity == Severity.Critical)
            && !db.Set<WorkOrderFault>().Any(l => l.FaultId == f.FaultId && l.ReleasedAt == null));
        if (segmentId is not null) severe = severe.Where(f => f.SegmentId == segmentId);

        var outRows = status.Where(r => r.Out > 0 && r.SegmentId != null)
            .GroupBy(r => r.SegmentId!).Select(g => (Id: g.Key, Out: g.Sum(r => r.Out)))
            .OrderByDescending(x => x.Out).ThenBy(x => x.Id.Length).ThenBy(x => x.Id, StringComparer.Ordinal)
            .Take(3).ToArray();
        var ids = outRows.Select(x => x.Id).ToArray();
        var names = await db.Set<RoadSegment>().Where(s => ids.Contains(s.SegmentId))
            .ToDictionaryAsync(s => s.SegmentId, s => s.SegmentName, ct);

        return new(
            status.Sum(r => r.PoleCount), status.Sum(r => r.Normal), status.Sum(r => r.Dim), status.Sum(r => r.Out),
            status.Sum(r => r.Unknown),
            [.. outRows.Select(x => (names.GetValueOrDefault(x.Id, x.Id), x.Out))],
            faults.Sum(r => r.Detected),
            backlog.Sum(r => r.OpenDetected + r.OpenConfirmed + r.OpenInProgress),
            backlog.Sum(r => r.OpenUnassigned),
            await severe.CountAsync(ct),
            overdue,
            earliest is { } due ? today.DayNumber - due.DayNumber : 0,
            expired.Total);
    }
}
