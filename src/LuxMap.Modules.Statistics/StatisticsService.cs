using System.Net;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Warranty;
using LuxMap.Modules.Citizen.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Contracts.Warranty;
using LuxMap.Shared.Csv;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Statistics;

public sealed record FixtureStatusQuery(
    IReadOnlyList<StatisticsDimension> GroupBy,
    IReadOnlyList<string>? CommuneIds,
    string? SegmentId,
    IReadOnlyList<DataSource>? DataSources,
    DateOnly? AsOf = null);

public sealed record CitizenFeedbackQuery(
    IReadOnlyList<CitizenFeedbackDimension> GroupBy,
    IReadOnlyList<string>? CommuneIds,
    string? SegmentId,
    IReadOnlyList<DataSource>? DataSources,
    DateOnly? From,
    DateOnly? To);

public sealed record CitizenScreeningQuery(
    IReadOnlyList<string>? CommuneIds,
    string? SegmentId,
    IReadOnlyList<DataSource>? DataSources,
    DateOnly? From,
    DateOnly? To);

public sealed record WarrantyQuery(
    IReadOnlyList<WarrantyStatus>? Statuses,
    IReadOnlyList<string>? CommuneIds,
    string? SegmentId,
    IReadOnlyList<DataSource>? DataSources,
    int? ExpiringWithinDays,
    DateOnly? AsOf = null);

public sealed record RepairTimelinessQuery(
    IReadOnlyList<StatisticsDimension> GroupBy,
    IReadOnlyList<string>? CommuneIds,
    string? SegmentId,
    DateOnly? From,
    DateOnly? To,
    IReadOnlyList<TaskKind>? TaskKinds = null);

public sealed record WorkOrderStatusQuery(
    IReadOnlyList<WorkOrderStatisticsDimension> GroupBy,
    IReadOnlyList<string>? CommuneIds,
    string? SegmentId,
    DateOnly? From,
    DateOnly? To);

/// <summary>
/// BE-28. Every query starts from a commune-scoped root (<c>pole</c>, <c>work_order</c>), so the BE-08 query
/// filter limits the figures to the caller's communes without anything here remembering to.
/// </summary>
public sealed partial class StatisticsService(LuxMapDbContext db, WorkOrderAgendaOptions nights, TimeProvider clock, WarrantyCalendar warranty)
{
    /// <summary>Default window of <c>repair-timeliness</c>: the last 30 nights, tonight included.</summary>
    public const int DefaultNights = 30;

    public async Task<FixtureStatusStatistics> FixtureStatusAsync(FixtureStatusQuery query, CancellationToken ct)
    {
        var byCommune = query.GroupBy.Contains(StatisticsDimension.Commune);
        var bySegment = query.GroupBy.Contains(StatisticsDimension.Segment);

        if (query.AsOf is { } night) return await FixtureStatusAtAsync(query, night, ct);
        var poles = Poles(query.CommuneIds, query.SegmentId, query.DataSources);

        // No status row means no sweep ever covered the pole; the map shows it as unknown (drift ST-2).
        var groups = await (
                from p in poles
                join s in db.Set<PoleCurrentStatus>() on p.PoleId equals s.PoleId into statuses
                from s in statuses.DefaultIfEmpty()
                select new
                {
                    p.DataSource,
                    CommuneId = byCommune ? p.CommuneId : null,
                    SegmentId = bySegment ? p.SegmentId : null,
                    UnassignedSegment = p.SegmentId == null,
                    Status = (FixtureStatus?)s.FixtureStatus,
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
                Unknown = g.Count(x => x.Status == null || x.Status == FixtureStatus.Unknown),
                NeverSurveyed = g.Count(x => x.Status == null),
                UnassignedSegmentPoleCount = g.Count(x => x.UnassignedSegment),
            })
            .ToListAsync(ct);

        return FixtureStatusBody(query, groups, clock.GetUtcNow().UtcDateTime, asOfNight: null);
    }

    private static FixtureStatusStatistics FixtureStatusBody(FixtureStatusQuery query, IEnumerable<FixtureStatusRow> groups,
        DateTime asOf, DateOnly? asOfNight)
        => new()
        {
            AsOf = asOf,
            AsOfNight = asOfNight,
            GroupBy = Dimensions(query.GroupBy, withDataSource: true),
            // Few rows, sorted here: data_source is stored as text, so ORDER BY in SQL would be alphabetical.
            Rows = groups
                .OrderBy(r => r.DataSource)
                .ThenBy(r => r.CommuneId?.Length).ThenBy(r => r.CommuneId, StringComparer.Ordinal)
                .ThenBy(r => r.SegmentId == null)
                .ThenBy(r => r.SegmentId?.Length).ThenBy(r => r.SegmentId, StringComparer.Ordinal)
                .ToArray(),
        };

    /// <summary>ST-13: count queue items by night_of, retaining poles without a segment.</summary>
    public async Task<CitizenFeedbackStatistics> CitizenFeedbackAsync(CitizenFeedbackQuery query, CancellationToken ct)
    {
        NightRange.RequireOrdered(query.From, query.To);
        var byCommune = query.GroupBy.Contains(CitizenFeedbackDimension.Commune);
        var bySegment = query.GroupBy.Contains(CitizenFeedbackDimension.Segment);
        var reports = db.Set<CitizenReport>().AsQueryable();
        if (query.CommuneIds is { } communes) reports = reports.Where(r => communes.Contains(r.CommuneId));
        reports = query.DataSources is { Count: > 0 } sources
            ? reports.Where(r => sources.Contains(r.DataSource))
            : reports.Where(r => r.DataSource != DataSource.CalibrationRig);
        if (query.From is { } from) reports = reports.Where(r => r.NightOf >= from);
        if (query.To is { } to) reports = reports.Where(r => r.NightOf <= to);

        var poles = db.Set<Pole>().AsQueryable();
        if (query.SegmentId is { } segmentId) poles = poles.Where(p => p.SegmentId == segmentId);
        var groups = await (
                from r in reports
                join p in poles on r.PoleId equals p.PoleId
                select new
                {
                    r.DataSource,
                    CommuneId = byCommune ? r.CommuneId : null,
                    SegmentId = bySegment ? p.SegmentId : null,
                    r.Status,
                })
            .GroupBy(r => new { r.DataSource, r.CommuneId, r.SegmentId })
            .Select(g => new
            {
                g.Key.DataSource, g.Key.CommuneId, g.Key.SegmentId,
                Pending = g.Count(r => r.Status == CitizenReportStatus.Pending),
                Accepted = g.Count(r => r.Status == CitizenReportStatus.Accepted),
                Merged = g.Count(r => r.Status == CitizenReportStatus.Merged),
                Rejected = g.Count(r => r.Status == CitizenReportStatus.Rejected),
                Total = g.Count(),
            })
            .ToListAsync(ct);

        return new CitizenFeedbackStatistics
        {
            AsOf = clock.GetUtcNow().UtcDateTime,
            GroupBy = new[] { "data_source" }.Concat(query.GroupBy.Distinct()
                .Select(d => d == CitizenFeedbackDimension.Commune ? "commune_id" : "segment_id")).ToArray(),
            Rows = groups.OrderBy(r => r.DataSource)
                .ThenBy(r => r.CommuneId?.Length).ThenBy(r => r.CommuneId, StringComparer.Ordinal)
                .ThenBy(r => r.SegmentId == null)
                .ThenBy(r => r.SegmentId?.Length).ThenBy(r => r.SegmentId, StringComparer.Ordinal)
                .Select(r => new CitizenFeedbackRow
                {
                    DataSource = r.DataSource, CommuneId = r.CommuneId, SegmentId = r.SegmentId,
                    Pending = r.Pending, Accepted = r.Accepted, Merged = r.Merged, Rejected = r.Rejected, Total = r.Total,
                    ResolutionRate = Math.Round((double)(r.Accepted + r.Merged + r.Rejected) / r.Total,
                        4, MidpointRounding.AwayFromZero),
                }).ToArray(),
        };
    }

    /// <summary>How many reports ST-14 lists in <c>top_poles</c>.</summary>
    public const int TopPoleCount = 10;

    /// <summary>
    /// ST-14: the ON / OFF model's stored hints, rolled up per report and then per <c>data_source</c>. One row per report comes back
    /// from the DB (the verdict needs every photo of the report first); citizen reports are few, at most one pending item per pole
    /// and night. Reads <c>ai_hint</c> only — the model is never run here.
    /// </summary>
    public async Task<CitizenScreeningStatistics> CitizenScreeningAsync(CitizenScreeningQuery query, CancellationToken ct)
    {
        NightRange.RequireOrdered(query.From, query.To);
        var reports = db.Set<CitizenReport>().AsQueryable();
        if (query.CommuneIds is { } communes) reports = reports.Where(r => communes.Contains(r.CommuneId));
        reports = query.DataSources is { Count: > 0 } sources
            ? reports.Where(r => sources.Contains(r.DataSource))
            : reports.Where(r => r.DataSource != DataSource.CalibrationRig);
        if (query.From is { } from) reports = reports.Where(r => r.NightOf >= from);
        if (query.To is { } to) reports = reports.Where(r => r.NightOf <= to);
        var poles = db.Set<Pole>().AsQueryable();
        if (query.SegmentId is { } segmentId) poles = poles.Where(p => p.SegmentId == segmentId);
        var screened = from r in reports join p in poles on r.PoleId equals p.PoleId select new { Report = r, p.SegmentId };

        var sends = db.Set<CitizenSubmission>();
        var photos = from s in sends join ph in db.Set<CitizenPhoto>() on s.SubmissionId equals ph.SubmissionId
                     select new { s.ReportId, ph.AiHint, ph.AiArtifactVersion };
        var rows = await (
                from x in screened
                let r = x.Report
                select new ScreenedReport(
                    r.DataSource, r.PoleId, x.SegmentId, r.NightOf, r.Status,
                    sends.Count(s => s.ReportId == r.ReportId),
                    sends.Any(s => s.ReportId == r.ReportId && s.Kind == CitizenReportKind.LampOut),
                    sends.Any(s => s.ReportId == r.ReportId && s.Kind == CitizenReportKind.LampDim),
                    sends.Any(s => s.ReportId == r.ReportId && s.FarFromPole),
                    photos.Count(ph => ph.ReportId == r.ReportId),
                    photos.Count(ph => ph.ReportId == r.ReportId && ph.AiHint != null),
                    photos.Count(ph => ph.ReportId == r.ReportId && ph.AiHint == CitizenPhotoHint.LampOn),
                    photos.Count(ph => ph.ReportId == r.ReportId && ph.AiHint == CitizenPhotoHint.LampOff),
                    db.Set<Fault>().Where(f => f.FaultId == r.FaultId).Select(f => (FaultStatus?)f.FaultStatus).FirstOrDefault(),
                    // Closing an order releases its links, so an unreleased one is an order still open.
                    db.Set<WorkOrderFault>().Any(l => l.FaultId == r.FaultId && l.ReleasedAt == null)))
            .ToListAsync(ct);
        var versions = await (
                from x in screened
                join ph in photos on x.Report.ReportId equals ph.ReportId
                where ph.AiArtifactVersion != null
                group ph by new { x.Report.DataSource, ph.AiArtifactVersion } into g
                select new { g.Key.DataSource, ArtifactVersion = g.Key.AiArtifactVersion!, Photos = g.Count() })
            .ToListAsync(ct);

        return new CitizenScreeningStatistics
        {
            AsOf = clock.GetUtcNow().UtcDateTime,
            From = query.From,
            To = query.To,
            // data_source is stored as text: sorted here so the order is the enum's, not the alphabet's.
            Sources = rows.GroupBy(r => r.DataSource).OrderBy(g => g.Key).Select(g => new CitizenScreeningSource
            {
                DataSource = g.Key,
                Reports = g.Count(),
                Submissions = g.Sum(r => r.Submissions),
                FarFromPole = g.Count(r => r.FarFromPole),
                ByStatus = new CitizenScreeningStatusCounts
                {
                    Pending = g.Count(r => r.Status == CitizenReportStatus.Pending),
                    Accepted = g.Count(r => r.Status == CitizenReportStatus.Accepted),
                    Merged = g.Count(r => r.Status == CitizenReportStatus.Merged),
                    Rejected = g.Count(r => r.Status == CitizenReportStatus.Rejected),
                },
                Outcome = Outcome(g),
                ByVerdict = Verdicts(g),
                Pending = new CitizenScreeningPending
                {
                    ByVerdict = Verdicts(g.Where(r => r.Status == CitizenReportStatus.Pending)),
                    Contradicted = g.Count(r => r.Status == CitizenReportStatus.Pending && r.Contradicted),
                },
                ByClaim = g.GroupBy(r => r.Claim).OrderBy(c => c.Key)
                    .Select(c => new CitizenScreeningClaim { Claim = c.Key, Reports = c.Count(), ByVerdict = Verdicts(c) })
                    .ToArray(),
                Contradicted = g.Count(r => r.Contradicted),
                Agreement = Agreement(g),
                ByNight = g.GroupBy(r => r.NightOf).OrderBy(n => n.Key).Select(n =>
                {
                    var v = Verdicts(n);
                    return new CitizenScreeningNight
                    {
                        NightOf = n.Key, Reports = n.Count(), CvOff = v.CvOff, CvOn = v.CvOn, Inconclusive = v.Inconclusive,
                        NotAnalyzed = v.NotAnalyzed, NoPhoto = v.NoPhoto, Contradicted = n.Count(r => r.Contradicted),
                    };
                }).ToArray(),
                TopPoles = g.GroupBy(r => r.PoleId)
                    .Select(p => new CitizenScreeningPole
                    {
                        PoleId = p.Key, SegmentId = p.First().SegmentId, Reports = p.Count(),
                        Submissions = p.Sum(r => r.Submissions), Contradicted = p.Count(r => r.Contradicted),
                        LastNightOf = p.Max(r => r.NightOf), State = PoleState(p),
                    })
                    // Never the bare ID (POLE-10000 < POLE-9999): length first, then the string.
                    .OrderByDescending(p => p.Reports).ThenByDescending(p => p.Submissions)
                    .ThenBy(p => p.PoleId.Length).ThenBy(p => p.PoleId, StringComparer.Ordinal)
                    .Take(TopPoleCount).ToArray(),
                ArtifactVersions = versions.Where(v => v.DataSource == g.Key)
                    .OrderByDescending(v => v.Photos).ThenBy(v => v.ArtifactVersion, StringComparer.Ordinal)
                    .Select(v => new CitizenScreeningVersion { ArtifactVersion = v.ArtifactVersion, Photos = v.Photos })
                    .ToArray(),
            }).ToArray(),
        };
    }

    private static CitizenPoleState PoleState(IEnumerable<ScreenedReport> reports)
    {
        var list = reports.ToList();
        if (list.Any(r => r.Status == CitizenReportStatus.Pending)) return CitizenPoleState.AwaitingReview;
        var unstarted = list.Where(r => r.FaultStatus is FaultStatus.Detected or FaultStatus.Confirmed).ToList();
        if (unstarted.Any(r => !r.OnWorkOrder)) return CitizenPoleState.NoWorkOrder;
        if (unstarted.Count > 0) return CitizenPoleState.HasWorkOrder;
        if (list.Any(r => r.FaultStatus is FaultStatus.InProgress)) return CitizenPoleState.InRepair;
        return list.Any(r => r.FaultStatus is FaultStatus.Resolved or FaultStatus.Verified)
            ? CitizenPoleState.Repaired
            : CitizenPoleState.NoFault;
    }

    private static CitizenScreeningOutcome Outcome(IEnumerable<ScreenedReport> reports)
    {
        // Only an accepted or merged report has a fault (ck_citizen_report_decision_columns).
        var statuses = reports.Where(r => r.FaultStatus is not null).Select(r => r.FaultStatus!.Value).ToList();
        return new CitizenScreeningOutcome
        {
            Waiting = statuses.Count(s => s is FaultStatus.Detected or FaultStatus.Confirmed),
            InProgress = statuses.Count(s => s is FaultStatus.InProgress),
            Resolved = statuses.Count(s => s is FaultStatus.Resolved or FaultStatus.Verified),
            FaultRejected = statuses.Count(s => s is FaultStatus.Rejected),
        };
    }

    private static CitizenScreeningVerdictCounts Verdicts(IEnumerable<ScreenedReport> reports)
    {
        var list = reports.ToList();
        return new CitizenScreeningVerdictCounts
        {
            CvOff = list.Count(r => r.Verdict == ScreeningVerdict.CvOff),
            CvOn = list.Count(r => r.Verdict == ScreeningVerdict.CvOn),
            Inconclusive = list.Count(r => r.Verdict == ScreeningVerdict.Inconclusive),
            NotAnalyzed = list.Count(r => r.Verdict == ScreeningVerdict.NotAnalyzed),
            NoPhoto = list.Count(r => r.Verdict == ScreeningVerdict.NoPhoto),
        };
    }

    private static CitizenScreeningAgreement Agreement(IEnumerable<ScreenedReport> reports)
    {
        var decided = reports.Where(r => r.Status != CitizenReportStatus.Pending && r.Claim == CitizenClaim.LampOut
            && r.Verdict is ScreeningVerdict.CvOff or ScreeningVerdict.CvOn).ToList();
        int Cell(ScreeningVerdict verdict, bool upheld)
            => decided.Count(r => r.Verdict == verdict && (r.Status != CitizenReportStatus.Rejected) == upheld);
        var (offUpheld, offRejected) = (Cell(ScreeningVerdict.CvOff, true), Cell(ScreeningVerdict.CvOff, false));
        var (onUpheld, onRejected) = (Cell(ScreeningVerdict.CvOn, true), Cell(ScreeningVerdict.CvOn, false));
        return new CitizenScreeningAgreement
        {
            Decided = decided.Count,
            CvOffUpheld = offUpheld, CvOffRejected = offRejected, CvOnUpheld = onUpheld, CvOnRejected = onRejected,
            AgreementRate = Rate(offUpheld + onRejected, decided.Count),
            CvOffUpheldRate = Rate(offUpheld, offUpheld + offRejected),
            CvOnRejectedRate = Rate(onRejected, onUpheld + onRejected),
        };
    }

    private static double? Rate(int part, int whole)
        => whole == 0 ? null : Math.Round((double)part / whole, 4, MidpointRounding.AwayFromZero);

    private enum ScreeningVerdict { CvOff, CvOn, Inconclusive, NotAnalyzed, NoPhoto }

    /// <summary>One report as ST-14 needs it: counts of its sends and photos, nothing of their content.</summary>
    private sealed record ScreenedReport(
        DataSource DataSource, string PoleId, string? SegmentId, DateOnly NightOf, CitizenReportStatus Status,
        int Submissions, bool SaidOut, bool SaidDim, bool FarFromPole,
        int Photos, int Hinted, int LampOn, int LampOff, FaultStatus? FaultStatus, bool OnWorkOrder)
    {
        public CitizenClaim Claim => SaidOut ? CitizenClaim.LampOut : SaidDim ? CitizenClaim.LampDim : CitizenClaim.Other;

        public ScreeningVerdict Verdict => Photos == 0 ? ScreeningVerdict.NoPhoto
            : Hinted == 0 ? ScreeningVerdict.NotAnalyzed
            : LampOff > 0 && LampOn == 0 ? ScreeningVerdict.CvOff
            : LampOn > 0 && LampOff == 0 ? ScreeningVerdict.CvOn
            : ScreeningVerdict.Inconclusive;

        /// <summary>Said out, seen lit. Dim + lit is not a contradiction: the model sees ON / OFF, not brightness.</summary>
        public bool Contradicted => Claim == CitizenClaim.LampOut && Verdict == ScreeningVerdict.CvOn;
    }

    public async Task<RepairTimelinessStatistics> RepairTimelinessAsync(RepairTimelinessQuery query, CancellationToken ct)
    {
        if (query.GroupBy.Contains(StatisticsDimension.Segment))
            throw Invalid("group_by", "repair-timeliness groups by commune only.");

        var now = clock.GetUtcNow();
        var (from, to) = Period(query.From, query.To);

        var byCommune = query.GroupBy.Contains(StatisticsDimension.Commune);
        // Without task_kind the figures stay repair-only, on due_date alone. Asked for by kind, an order with no
        // due date is judged against its scheduled date, as Lịch làm việc does (drift RS-7).
        var scheduledFallback = query.TaskKinds is not null;
        TaskKind[] kinds = [.. query.TaskKinds ?? [TaskKind.Repair]];
        var repairs = db.Set<WorkOrder>().Where(w => kinds.Contains(w.TaskKind));
        if (query.CommuneIds is { } communes) repairs = repairs.Where(w => communes.Contains(w.CommuneId));
        if (query.SegmentId is { } segment) repairs = repairs.Where(w => w.SegmentId == segment);

        // Nights are a local-time notion, so the window is turned into UTC bounds here and the per-order
        // night is worked out in memory — through the SAME NightOf the agenda uses (drift ST-5).
        var start = nights.NightStartUtc(from);
        var end = nights.NightStartUtc(to.AddDays(1));
        var finished = await repairs
            .Where(w => (w.WoStatus == WorkOrderStatus.Done || w.WoStatus == WorkOrderStatus.Verified)
                && w.CompletedAt >= start && w.CompletedAt < end)
            .Select(w => new
            {
                w.CommuneId,
                DueDate = w.DueDate ?? (scheduledFallback ? w.ScheduledDate : null),
                CompletedAt = w.CompletedAt!.Value,
            })
            .ToListAsync(ct);

        var overdue = await OverdueAt(repairs, to, scheduledFallback)
            .GroupBy(w => byCommune ? w.CommuneId : null)
            .Select(g => new { CommuneId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var completed = finished
            .Select(w => new
            {
                CommuneId = byCommune ? w.CommuneId : null,
                Verdict = w.DueDate is not { } due ? (bool?)null
                    : nights.NightOf(new DateTimeOffset(DateTime.SpecifyKind(w.CompletedAt, DateTimeKind.Utc))) <= due,
            })
            .ToList();

        var keys = completed.Select(x => x.CommuneId).Concat(overdue.Select(x => x.CommuneId)).Distinct();
        var rows = keys.Select(key =>
        {
            var mine = completed.Where(x => x.CommuneId == key).ToArray();
            int onTime = mine.Count(x => x.Verdict == true), late = mine.Count(x => x.Verdict == false);
            return new RepairTimelinessRow
            {
                CommuneId = key,
                Completed = mine.Length,
                OnTime = onTime,
                Late = late,
                NoDueDate = mine.Count(x => x.Verdict is null),
                OnTimeRate = onTime + late == 0 ? null : Math.Round((double)onTime / (onTime + late), 4, MidpointRounding.AwayFromZero),
                OpenOverdue = overdue.Where(x => x.CommuneId == key).Sum(x => x.Count),
            };
        });

        return new RepairTimelinessStatistics
        {
            From = from,
            To = to,
            AsOf = now.UtcDateTime,
            GroupBy = Dimensions(query.GroupBy, withDataSource: false),
            Rows = rows.OrderBy(r => r.CommuneId?.Length).ThenBy(r => r.CommuneId, StringComparer.Ordinal).ToArray(),
        };
    }

    /// <summary>The nights a period report covers: the last <see cref="DefaultNights"/> ending tonight unless asked otherwise.</summary>
    private (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to)
    {
        NightRange.Require(("from", from), ("to", to));
        var last = to ?? nights.NightOf(clock.GetUtcNow());
        var first = from ?? last.AddDays(-(DefaultNights - 1));
        NightRange.RequireOrdered(first, last);
        return (first, last);
    }

    /// <summary>The instant night <paramref name="night"/> ends.</summary>
    private DateTime EndOfNight(DateOnly night) => nights.NightStartUtc(night.AddDays(1));

    /// <summary>
    /// Orders that were overdue at the end of night <paramref name="to"/>: raised by then, not finished or cancelled by then,
    /// and due before that night. A night not over yet is read as tonight, so a future <c>to</c> invents no overdue work.
    /// </summary>
    private IQueryable<WorkOrder> OverdueAt(IQueryable<WorkOrder> orders, DateOnly to, bool scheduledFallback = false)
    {
        var tonight = nights.NightOf(clock.GetUtcNow());
        var night = to < tonight ? to : tonight;
        var end = EndOfNight(night);
        return orders.Where(w => w.CreatedAt < end && (w.DueDate ?? (scheduledFallback ? w.ScheduledDate : null)) < night
            && !((w.WoStatus == WorkOrderStatus.Done || w.WoStatus == WorkOrderStatus.Verified) && w.CompletedAt < end)
            && !(w.WoStatus == WorkOrderStatus.Cancelled && w.ClosedAt < end));
    }

    /// <summary>ST-12 — counts per work order, with optional inclusive scheduled-date bounds and no default window.</summary>
    public async Task<WorkOrderStatusStatistics> WorkOrdersAsync(WorkOrderStatusQuery query, CancellationToken ct)
    {
        NightRange.RequireOrdered(query.From, query.To);
        var byCommune = query.GroupBy.Contains(WorkOrderStatisticsDimension.Commune);
        var byTaskKind = query.GroupBy.Contains(WorkOrderStatisticsDimension.TaskKind);
        var orders = db.Set<WorkOrder>().AsQueryable();
        if (query.CommuneIds is { } communes) orders = orders.Where(w => communes.Contains(w.CommuneId));
        if (query.SegmentId is { } segment)
            orders = orders.Where(w => w.SegmentId == segment || db.Set<WorkOrderSegment>()
                .Any(s => s.WorkOrderId == w.WorkOrderId && s.SegmentId == segment));
        // Nullable comparisons exclude unscheduled orders whenever either bound is supplied.
        if (query.From is { } from) orders = orders.Where(w => w.ScheduledDate >= from);
        if (query.To is { } to) orders = orders.Where(w => w.ScheduledDate <= to);

        var groups = await orders
            .GroupBy(w => new
            {
                CommuneId = byCommune ? w.CommuneId : null,
                TaskKind = byTaskKind ? (TaskKind?)w.TaskKind : null,
            })
            .Select(g => new WorkOrderStatusRow
            {
                CommuneId = g.Key.CommuneId,
                TaskKind = g.Key.TaskKind,
                Open = g.Count(w => w.WoStatus == WorkOrderStatus.Open),
                Assigned = g.Count(w => w.WoStatus == WorkOrderStatus.Assigned),
                InProgress = g.Count(w => w.WoStatus == WorkOrderStatus.InProgress),
                Done = g.Count(w => w.WoStatus == WorkOrderStatus.Done),
                Verified = g.Count(w => w.WoStatus == WorkOrderStatus.Verified),
                Cancelled = g.Count(w => w.WoStatus == WorkOrderStatus.Cancelled),
                Total = g.Count(),
            })
            .ToListAsync(ct);

        return new WorkOrderStatusStatistics
        {
            AsOf = clock.GetUtcNow().UtcDateTime,
            GroupBy = query.GroupBy.Select(WireEnum.Name).ToArray(),
            // Only aggregated rows leave SQL. Kinds in the order ST-12 publishes, with maintenance after pole_gps_update (AM-B).
            Rows = groups.OrderBy(r => r.CommuneId?.Length).ThenBy(r => r.CommuneId, StringComparer.Ordinal)
                .ThenBy(r => r.TaskKind switch
                {
                    TaskKind.Repair => 0, TaskKind.Inspection => 1, TaskKind.Survey => 2, TaskKind.PoleGpsUpdate => 3, TaskKind.Maintenance => 4, null => 5,
                    _ => throw new InvalidOperationException("Unknown task kind."),
                })
                .ToArray(),
        };
    }

    /// <summary>
    /// BE-31 — poles and the warranty of their fitting in service: one row per fitting, which is one per pole since
    /// ONE-FIXTURE (drift OF-1; MF-6 made it per lamp while two were allowed). A pole with no fitting in service is
    /// listed too, as <c>unknown</c>: "nothing on record" must show up, not drop out of the list.
    /// </summary>
    /// <param name="page"><c>null</c> = every matching row, for the CSV export (capped by <see cref="CsvExport.MaxRows"/>).</param>
    public async Task<WarrantyList> WarrantyAsync(WarrantyQuery query, PageRequest? page, CancellationToken ct)
    {
        if (query.ExpiringWithinDays is { } days && days is < 0 or > WarrantyWindow.MaxExpiringWithinDays)
            throw Invalid("within_days", $"within_days must be between 0 and {WarrantyWindow.MaxExpiringWithinDays}.");
        NightRange.Require(("as_of", query.AsOf));
        var window = warranty.Window(query.ExpiringWithinDays, query.AsOf);

        var poles = Poles(query.CommuneIds, query.SegmentId, query.DataSources);
        var fitted = db.Set<Fixture>().Where(f => f.RemovedDate == null);
        if (query.AsOf is { } day)
        {
            // The poles standing, and the fitting on each, at the end of that calendar day.
            var end = warranty.EndOfDayUtc(day);
            poles = PolesAt(query.CommuneIds, query.SegmentId, query.DataSources, end);
            fitted = db.Set<Fixture>().Where(f => f.InstallDate <= day && (f.RemovedDate == null || f.RemovedDate > day));
        }

        var rows =
            from p in poles
            join f in fitted on p.PoleId equals f.PoleId into lamps
            from f in lamps.DefaultIfEmpty()
            select new
            {
                p.PoleId, p.SegmentId, p.CommuneId, p.DataSource, p.CreatedAt,
                FixtureId = (string?)f.FixtureId,
                LampCode = (string?)f.LampCode,
                FixtureType = (FixtureType?)f.FixtureType,
                LampWatt = (int?)f.LampWatt,
                LampCount = (int?)f.LampCount,
                InstallDate = (DateOnly?)f.InstallDate,
                Expiry = (DateOnly?)f.WarrantyExpiry,
            };

        // The status filter in SQL, on the window's OWN bounds — never on dates worked out here. Its tests check every
        // returned row against WarrantyWindow.Classify, the one definition (drift W-2).
        rows = WarrantyStatusFilter.Apply(rows, r => r.Expiry, query.Statuses, window);

        var total = await rows.CountAsync(ct);
        if (page is null) CsvExport.EnsureWithinLimit(total);

        // Soonest expiry first, unknown last; ties by the ID rule of section 0 (created_at, length(id), id).
        var ordered = rows.OrderBy(r => r.Expiry == null).ThenBy(r => r.Expiry)
            .ThenBy(r => r.CreatedAt).ThenBy(r => r.PoleId.Length).ThenBy(r => r.PoleId)
            .ThenBy(r => r.FixtureId == null ? 0 : r.FixtureId.Length).ThenBy(r => r.FixtureId);
        var found = await (page is null ? ordered : ordered.Skip(page.Skip).Take(page.PageSize)).ToListAsync(ct);

        return new WarrantyList
        {
            Today = window.Today,
            ExpiringWithinDays = window.ExpiringWithinDays,
            Page = page?.Page ?? PageRequest.FirstPage,
            PageSize = page?.PageSize ?? found.Count,
            Total = total,
            Items = [.. found.Select(r => new WarrantyItem
            {
                PoleId = r.PoleId, SegmentId = r.SegmentId, CommuneId = r.CommuneId, DataSource = r.DataSource,
                FixtureId = r.FixtureId, LampCode = r.LampCode, FixtureType = r.FixtureType, LampWatt = r.LampWatt, LampCount = r.LampCount, InstallDate = r.InstallDate,
                WarrantyExpiry = r.Expiry,
                WarrantyStatus = window.Classify(r.Expiry),
                DaysRemaining = window.DaysRemaining(r.Expiry),
            })],
        };
    }

    /// <summary>The poles a pole statistic counts. Contract 1.6, as on the map: the calibration rig only when asked for by name.</summary>
    private IQueryable<Pole> Poles(IReadOnlyList<string>? communes, string? segmentId, IReadOnlyList<DataSource>? dataSources)
        => Filtered(db.Set<Pole>().Where(p => p.RetiredAt == null), communes, segmentId, dataSources);

    /// <summary>
    /// The poles that stood at <paramref name="end"/>. Segment, commune and source are the pole's values today — none of them
    /// is kept as a history.
    /// </summary>
    private IQueryable<Pole> PolesAt(IReadOnlyList<string>? communes, string? segmentId, IReadOnlyList<DataSource>? dataSources,
        DateTime end)
        => Filtered(db.Set<Pole>().Where(p => p.CreatedAt < end && (p.RetiredAt == null || p.RetiredAt >= end)),
            communes, segmentId, dataSources);

    private static IQueryable<Pole> Filtered(IQueryable<Pole> poles, IReadOnlyList<string>? communes, string? segmentId,
        IReadOnlyList<DataSource>? dataSources)
    {
        poles = dataSources is { Count: > 0 } sources
            ? poles.Where(p => sources.Contains(p.DataSource))
            : poles.Where(p => p.DataSource != DataSource.CalibrationRig);
        if (communes is not null) poles = poles.Where(p => communes.Contains(p.CommuneId));
        if (segmentId is not null) poles = poles.Where(p => p.SegmentId == segmentId);
        return poles;
    }

    private static string[] Dimensions(IReadOnlyList<StatisticsDimension> groupBy, bool withDataSource)
        => (withDataSource ? ["data_source"] : Array.Empty<string>())
            .Concat(Enum.GetValues<StatisticsDimension>().Where(groupBy.Contains)
                .Select(d => d == StatisticsDimension.Commune ? "commune_id" : "segment_id"))
            .ToArray();

    private static LuxMapException Invalid(string field, string message)
        => new(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest, message,
            new Dictionary<string, object?> { ["field"] = field });
}
