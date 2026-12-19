using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Http;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Csv;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Statistics;

public sealed record FaultPeriodQuery(
    IReadOnlyList<string>? CommuneIds,
    string? SegmentId,
    IReadOnlyList<DataSource>? DataSources,
    DateOnly? From,
    DateOnly? To);

public sealed record OverdueRepairQuery(IReadOnlyList<string>? CommuneIds, string? SegmentId, DateOnly? To);

public sealed record IotAlertQuery(
    IReadOnlyList<string>? CommuneIds,
    IReadOnlyList<DataSource>? DataSources,
    DateOnly? From,
    DateOnly? To);

public sealed partial class StatisticsService
{
    public async Task<FaultPeriodStatistics> FaultsAsync(FaultPeriodQuery query, CancellationToken ct)
    {
        var (from, to) = Period(query.From, query.To);
        DateTime start = nights.NightStartUtc(from), end = EndOfNight(to);

        var faults = db.Set<Fault>().AsNoTracking().Where(f => f.DetectedAt < end);
        if (query.CommuneIds is { } communes) faults = faults.Where(f => communes.Contains(f.CommuneId));
        if (query.SegmentId is { } segment) faults = faults.Where(f => f.SegmentId == segment);
        faults = query.DataSources is { Count: > 0 } sources
            ? faults.Where(f => sources.Contains(f.DataSource))
            : faults.Where(f => f.DataSource != DataSource.CalibrationRig);
        var found = await faults.Select(f => new FaultFacts(f.FaultId, f.DataSource, f.OverrideFaultType ?? f.FaultType,
                f.FaultStatus, f.DetectedAt, f.ConfirmedAt, f.ResolvedAt, f.UpdatedAt,
                f.OriginObservationId != null || f.OriginPolePhotoId != null))
            .ToListAsync(ct);

        // Every order that had picked a fault up by then: unreleased at the end = scheduled; a started repair = in progress.
        var ids = faults.Select(f => f.FaultId);
        var links = await (from link in db.Set<WorkOrderFault>()
                           join order in db.Set<WorkOrder>() on link.WorkOrderId equals order.WorkOrderId
                           where ids.Contains(link.FaultId) && link.LinkedAt < end
                           select new
                           {
                               link.FaultId,
                               Held = link.ReleasedAt == null || link.ReleasedAt >= end,
                               RepairStarted = order.TaskKind == TaskKind.Repair && order.StartedAt != null && order.StartedAt < end,
                           })
            .ToListAsync(ct);
        var scheduled = links.Where(l => l.Held).Select(l => l.FaultId).ToHashSet(StringComparer.Ordinal);
        var started = links.Where(l => l.RepairStarted).Select(l => l.FaultId).ToHashSet(StringComparer.Ordinal);

        var rows = found
            .Select(f => new
            {
                f.DataSource,
                f.Type,
                Detected = f.DetectedAt >= start,
                RejectedSince = f.DetectedAt >= start && f.Status == FaultStatus.Rejected,
                Completed = f.Status is FaultStatus.Resolved or FaultStatus.Verified && f.ResolvedAt >= start && f.ResolvedAt < end,
                AtEnd = StatusAt(f, end, started.Contains(f.FaultId)),
                Unassigned = !scheduled.Contains(f.FaultId),
            })
            .GroupBy(x => (x.DataSource, x.Type))
            .OrderBy(g => g.Key.DataSource).ThenBy(g => g.Key.Type)
            .Select(g => new FaultPeriodRow
            {
                DataSource = g.Key.DataSource,
                FaultType = g.Key.Type,
                Detected = g.Count(x => x.Detected),
                DetectedRejected = g.Count(x => x.RejectedSince),
                Completed = g.Count(x => x.Completed),
                OpenDetected = g.Count(x => x.AtEnd == FaultStatus.Detected),
                OpenConfirmed = g.Count(x => x.AtEnd == FaultStatus.Confirmed),
                OpenInProgress = g.Count(x => x.AtEnd == FaultStatus.InProgress),
                OpenUnassigned = g.Count(x => FaultStatusSets.IsOpen(x.AtEnd) && x.Unassigned),
            })
            // A fault closed before the period is in no figure.
            .Where(r => r.Detected + r.Completed + r.OpenDetected + r.OpenConfirmed + r.OpenInProgress > 0)
            .ToArray();

        return new FaultPeriodStatistics { From = from, To = to, AsOf = AsOfEnd(end), Rows = rows };
    }

    private sealed record FaultFacts(string FaultId, DataSource DataSource, FaultType Type, FaultStatus Status, DateTime DetectedAt,
        DateTime? ConfirmedAt, DateTime? ResolvedAt, DateTime UpdatedAt, bool BornConfirmed);

    /// <summary>
    /// Where a fault stood at <paramref name="end"/>. The lifecycle only moves forward, so today's status bounds what it can
    /// have been, and the decision times say how far it had got.
    /// </summary>
    private static FaultStatus StatusAt(FaultFacts fault, DateTime end, bool repairStarted)
    {
        if (fault.Status is FaultStatus.Resolved or FaultStatus.Verified && (fault.ResolvedAt ?? fault.UpdatedAt) < end)
            return FaultStatus.Resolved;
        if (fault.Status == FaultStatus.Rejected)
            // Rejecting overwrites confirmed_at; an observation-born fault was confirmed from the start.
            return (fault.ConfirmedAt ?? fault.UpdatedAt) < end ? FaultStatus.Rejected
                : fault.BornConfirmed ? FaultStatus.Confirmed : FaultStatus.Detected;
        if (fault.Status == FaultStatus.Detected) return FaultStatus.Detected;
        if (fault.Status != FaultStatus.Confirmed && repairStarted) return FaultStatus.InProgress;
        return fault.ConfirmedAt < end ? FaultStatus.Confirmed : FaultStatus.Detected;
    }

    /// <summary>The instant a period's figures describe: its end, or now while the last night is still running.</summary>
    private DateTime AsOfEnd(DateTime end)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return end < now ? end : now;
    }

    /// <param name="page"><c>null</c> = every matching row, for the CSV export.</param>
    public async Task<OverdueRepairList> OverdueRepairsAsync(OverdueRepairQuery query, PageRequest? page, CancellationToken ct)
    {
        NightRange.Require(("to", query.To));
        var tonight = nights.NightOf(clock.GetUtcNow());
        var to = query.To is { } asked && asked < tonight ? asked : tonight;

        var repairs = db.Set<WorkOrder>().AsNoTracking().Where(w => w.TaskKind == TaskKind.Repair);
        if (query.CommuneIds is { } communes) repairs = repairs.Where(w => communes.Contains(w.CommuneId));
        if (query.SegmentId is { } segment) repairs = repairs.Where(w => w.SegmentId == segment);
        var overdue = OverdueAt(repairs, to);

        var total = await overdue.CountAsync(ct);
        if (page is null) CsvExport.EnsureWithinLimit(total);
        var ordered = overdue.OrderBy(w => w.DueDate).ThenBy(w => w.CreatedAt)
            .ThenBy(w => w.WorkOrderId.Length).ThenBy(w => w.WorkOrderId);
        var found = await (page is null ? ordered : ordered.Skip(page.Skip).Take(page.PageSize))
            .Select(w => new { w.WorkOrderId, w.Title, w.CommuneId, w.SegmentId, w.ScheduledDate, w.DueDate, w.WoStatus })
            .ToListAsync(ct);

        return new OverdueRepairList
        {
            To = to,
            Page = page?.Page ?? PageRequest.FirstPage,
            PageSize = page?.PageSize ?? found.Count,
            Total = total,
            Items = [.. found.Select(w => new OverdueRepairItem
            {
                WorkOrderId = w.WorkOrderId, Title = w.Title, CommuneId = w.CommuneId, SegmentId = w.SegmentId,
                ScheduledDate = w.ScheduledDate, DueDate = w.DueDate!.Value,
                OverdueNights = to.DayNumber - w.DueDate.Value.DayNumber, WoStatus = w.WoStatus,
            })],
        };
    }

    /// <summary>
    /// The IoT anomalies observed during the period. There is no history of a node being normal, stale or silent, so this is
    /// what can honestly be said about a past period. Every source by default: the devices are the testbed's.
    /// </summary>
    public async Task<IotAlertStatistics> IotAlertsAsync(IotAlertQuery query, CancellationToken ct)
    {
        var (from, to) = Period(query.From, query.To);
        DateTime start = nights.NightStartUtc(from), end = EndOfNight(to);

        var nodes = db.Set<IotNode>().AsNoTracking();
        if (query.CommuneIds is { } communes) nodes = nodes.Where(n => communes.Contains(n.CommuneId));
        if (query.DataSources is { Count: > 0 } sources) nodes = nodes.Where(n => sources.Contains(n.DataSource));
        var nodeCount = await nodes.CountAsync(n => n.CreatedAt < end, ct);

        var episodes = from e in db.Set<IotDiagnosticEpisode>().AsNoTracking()
                       join n in nodes on e.NodeId equals n.NodeId
                       select new { e.NodeId, e.Code, e.StartedAt, e.EndedAt, e.ClosedAt, n.DataSource };
        var recordedSince = await episodes.MinAsync(e => (DateTime?)e.StartedAt, ct);
        var found = await episodes.Where(e => e.StartedAt < end && e.EndedAt >= start).ToListAsync(ct);
        var open = found.Where(e => e.ClosedAt == null || e.ClosedAt >= end).ToList();

        return new IotAlertStatistics
        {
            From = from,
            To = to,
            AsOf = AsOfEnd(end),
            RecordedSince = recordedSince,
            NodeCount = nodeCount,
            NodesWithAlert = found.Select(e => e.NodeId).Distinct().Count(),
            NodesWithOpenAlert = open.Select(e => e.NodeId).Distinct().Count(),
            Rows = found.GroupBy(e => (e.DataSource, e.Code))
                .OrderBy(g => g.Key.DataSource).ThenBy(g => g.Key.Code, StringComparer.Ordinal)
                .Select(g => new IotAlertRow
                {
                    DataSource = g.Key.DataSource,
                    AnomalyCode = g.Key.Code,
                    Alerts = g.Count(),
                    Nodes = g.Select(e => e.NodeId).Distinct().Count(),
                    OpenAtEnd = g.Count(e => e.ClosedAt == null || e.ClosedAt >= end),
                }).ToArray(),
        };
    }
}
