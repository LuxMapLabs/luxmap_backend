using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Survey.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Statistics;

public sealed partial class StatisticsService
{
    private sealed record Observation(string PoleId, FixtureStatus Status, DateTime At);

    private async Task<FixtureStatusStatistics> FixtureStatusAtAsync(FixtureStatusQuery query, DateOnly night, CancellationToken ct)
    {
        NightRange.Require(("as_of", night));
        var now = clock.GetUtcNow().UtcDateTime;
        var end = EndOfNight(night);
        var byCommune = query.GroupBy.Contains(StatisticsDimension.Commune);
        var bySegment = query.GroupBy.Contains(StatisticsDimension.Segment);

        var poles = await PolesAt(query.CommuneIds, query.SegmentId, query.DataSources, end)
            .Select(p => new { p.PoleId, p.CommuneId, p.SegmentId, p.DataSource })
            .ToListAsync(ct);
        var statuses = await StatusesAtAsync(poles.Select(p => p.PoleId).ToArray(), end, ct);

        var rows = poles
            .Select(p => new
            {
                p.DataSource,
                CommuneId = byCommune ? p.CommuneId : null,
                SegmentId = bySegment ? p.SegmentId : null,
                Unassigned = p.SegmentId == null,
                Status = statuses.TryGetValue(p.PoleId, out var status) ? status : (FixtureStatus?)null,
            })
            .GroupBy(x => new { x.DataSource, x.CommuneId, x.SegmentId })
            .Select(g => new FixtureStatusRow
            {
                DataSource = g.Key.DataSource,
                CommuneId = g.Key.CommuneId,
                SegmentId = g.Key.SegmentId,
                PoleCount = g.Count(),
                Normal = g.Count(x => x.Status == FixtureStatus.Normal),
                Dim = g.Count(x => x.Status == FixtureStatus.Dim),
                Out = g.Count(x => x.Status == FixtureStatus.Out),
                Unknown = g.Count(x => x.Status is null or FixtureStatus.Unknown),
                NeverSurveyed = g.Count(x => x.Status is null),
                UnassignedSegmentPoleCount = g.Count(x => x.Unassigned),
            });
        return FixtureStatusBody(query, rows, end < now ? end : now, night);
    }

    /// <summary>
    /// Each pole's latest observation before <paramref name="end"/>; a pole with none is absent. <c>pole_current_status</c>
    /// answers when it has not moved since. Otherwise the answer comes from what every publisher leaves behind: sweep history
    /// rows, and the audit events of confirmed pole photos, verified GPS orders and verified repairs. An imported initial status
    /// keeps no history, so once overwritten it cannot be recovered.
    /// </summary>
    private async Task<Dictionary<string, FixtureStatus>> StatusesAtAsync(string[] poleIds, DateTime end, CancellationToken ct)
    {
        var current = await db.Set<PoleCurrentStatus>().AsNoTracking().Where(s => poleIds.Contains(s.PoleId))
            .Select(s => new { s.PoleId, s.FixtureStatus, At = s.LastEvaluatedAt ?? s.LastSeenAt })
            .ToListAsync(ct);
        var found = current.Where(s => s.At < end).ToDictionary(s => s.PoleId, s => s.FixtureStatus);
        var moved = current.Where(s => !(s.At < end)).Select(s => s.PoleId).ToHashSet(StringComparer.Ordinal);
        if (moved.Count == 0) return found;

        var ids = moved.ToArray();
        var history = (await db.Set<LuminanceHistory>().AsNoTracking()
                .Where(h => ids.Contains(h.PoleId) && h.EvaluatedAt < end)
                .Select(h => new { h.PoleId, h.ClassifiedAs, h.EvaluatedAt })
                .ToListAsync(ct))
            .Select(h => new Observation(h.PoleId, h.ClassifiedAs, h.EvaluatedAt))
            .Concat(await PublishedByOrdersAsync(moved, ct))
            .Where(o => o.At < end);
        // Stable sort: at the same instant the source listed later wins.
        foreach (var observation in history.OrderBy(o => o.At))
            found[observation.PoleId] = observation.Status;
        return found;
    }

    /// <summary>The statuses work orders published, read back from their audit events in the order they were written.</summary>
    private async Task<List<Observation>> PublishedByOrdersAsync(HashSet<string> poleIds, CancellationToken ct)
    {
        var events = await db.Set<AuditEvent>().AsNoTracking()
            .Where(a => a.EntityType == AuditEntityType.WorkOrder
                && (a.Action == AuditAction.Applied || a.Action == AuditAction.Verified))
            .OrderBy(a => a.AuditId)
            .Select(a => new { a.EntityId, a.Action, a.AfterState })
            .ToListAsync(ct);
        var orderIds = events.Select(e => e.EntityId).Distinct().ToArray();
        var completed = await db.Set<WorkOrder>().AsNoTracking().Where(w => orderIds.Contains(w.WorkOrderId))
            .Select(w => new { w.WorkOrderId, w.CompletedAt }).ToDictionaryAsync(w => w.WorkOrderId, w => w.CompletedAt, ct);
        var observed = (await db.Set<WorkOrderPoleTarget>().AsNoTracking()
                .Where(t => orderIds.Contains(t.WorkOrderId) && t.ReportedCapturedAt != null)
                .Select(t => new { t.WorkOrderId, t.PoleId, At = t.ReportedCapturedAt!.Value })
                .ToListAsync(ct))
            .ToDictionary(t => (t.WorkOrderId, t.PoleId), t => t.At);

        var observations = new List<Observation>();
        foreach (var e in events)
        {
            if (e.AfterState is null) continue;
            if (e.Action == AuditAction.Applied)
            {
                // A confirmed pole photo (ReviewedPolePhotoPublisher).
                var photo = JsonSerializer.Deserialize<PublishedState>(e.AfterState, LuxMapJsonOptions.Default);
                if (photo is { PoleId: { } pole, FixtureStatus: { } status, CapturedAt: { } at } && poleIds.Contains(pole))
                    observations.Add(new(pole, status, at));
                continue;
            }

            var verified = JsonSerializer.Deserialize<VerifiedState>(e.AfterState, LuxMapJsonOptions.Default);
            foreach (var outcome in verified?.PoleStatus ?? [])
            {
                if (!outcome.Applied || outcome.PoleId is not { } pole || !poleIds.Contains(pole)) continue;
                // A GPS order's outcome carries the status, observed when the engineer stood there; a repair's does not — it
                // publishes normal, observed when the work was completed (RS-1).
                if (outcome.FixtureStatus is { } status)
                {
                    if (observed.TryGetValue((e.EntityId, pole), out var at)) observations.Add(new(pole, status, at));
                }
                else if (completed.GetValueOrDefault(e.EntityId) is { } done)
                {
                    observations.Add(new(pole, FixtureStatus.Normal, done));
                }
            }
        }
        return observations;
    }

    private sealed record PublishedState
    {
        public string? PoleId { get; init; }
        public FixtureStatus? FixtureStatus { get; init; }
        public DateTime? CapturedAt { get; init; }
        public bool Applied { get; init; }
    }

    private sealed record VerifiedState
    {
        public PublishedState[]? PoleStatus { get; init; }
    }
}
