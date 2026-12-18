using LuxMap.Modules.Notifications;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.WorkOrders;

public sealed class AutoDispatchOptions
{
    public const string SectionName = "WorkOrders:AutoDispatch";
    public int LeadDays { get; init; } = 2;
    public int QuotaPerDay { get; init; } = 2;
    public int MaxPolesPerOrder { get; init; } = 8;
    public int MaxPolesPerGpsOrder { get; init; } = 20;
    public void Validate()
    {
        if (LeadDays <= 0 || QuotaPerDay <= 0 || MaxPolesPerOrder <= 0 || MaxPolesPerGpsOrder <= 0)
            throw new InvalidOperationException($"{SectionName}: all values must be positive.");
        // A larger shift would be proposed here and then refused by the create endpoint.
        if (MaxPolesPerGpsOrder > WorkOrderRules.MaxPoleTargets)
            throw new InvalidOperationException($"{SectionName}: {nameof(MaxPolesPerGpsOrder)} must not exceed {WorkOrderRules.MaxPoleTargets}.");
    }
}

public sealed record DispatchEngineer(string UserId, string FullName, string CommuneId);
public sealed record EngineerLoad(string UserId, DateOnly Date);
/// <param name="CabinetId">IoT faults have no road: they group by the cabinet the device sits in instead.</param>
/// <param name="TaskKind">The one kind that takes this fault (<see cref="WorkOrderRules.Proposes"/>).</param>
public sealed record DispatchFault(string FaultId, string CommuneId, string? SegmentId, string SegmentName,
    string? PoleId, double Along, Severity Severity, double? PriorityScore, DateTime DetectedAt,
    string? CabinetId = null, string? CabinetName = null, TaskKind TaskKind = TaskKind.Inspection);
/// <summary>A pole with no position yet, for a pole_gps_update shift.</summary>
/// <param name="BlockingReason">Why no order can name this pole; the same codes as the scheduling suggestions.</param>
public sealed record DispatchPole(string PoleId, string CommuneId, string? SegmentId, string SegmentName,
    DateTime CreatedAt, string? BlockingReason = null);
/// <summary>Names a fault (inspection, repair) or a pole (pole_gps_update), never both.</summary>
public sealed record DispatchSkipped(TaskKind TaskKind, string? FaultId, string? PoleId, string Reason);
public sealed record AutoDispatchPreview(DateOnly StartDate, int FaultCount, int PoleTargetCount, int OrderCount,
    DispatchProposal[] Proposals, DispatchSkipped[] Skipped);
/// <param name="MaxSeverity">Null for pole_gps_update, which carries no fault.</param>
public sealed record DispatchProposal(TaskKind TaskKind, string Title, DateOnly ScheduledDate, DateOnly DueDate,
    string? AssignedTo, string[] FaultIds, string Note, string CommuneId, string? SegmentId, string? SegmentName,
    string? AssignedToName, string[] PoleIds, int PoleCount, Severity? MaxSeverity, string? UnassignedReason,
    string? CabinetId);

/// <summary>Reusable per-run load board; selecting reserves the slot for later selections in this run.</summary>
public sealed class EngineerLoadBoard(IEnumerable<EngineerLoad> existing, int quotaPerDay)
{
    public const int SearchDays = 366;
    private readonly Dictionary<(string UserId, DateOnly Date), int> daily = existing
        .GroupBy(x => (x.UserId, x.Date)).ToDictionary(g => g.Key, g => g.Count());

    public static DateOnly WeekStart(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
    private int Day(string id, DateOnly date) => daily.GetValueOrDefault((id, date));
    private int Week(string id, DateOnly date)
    {
        var monday = WeekStart(date);
        return Enumerable.Range(0, 7).Sum(i => Day(id, monday.AddDays(i)));
    }

    /// <summary>
    /// TIE-WAIT-1: the last night before <paramref name="date"/> this engineer had work; never assigned sorts first.
    /// </summary>
    private DateOnly LastBefore(string id, DateOnly date)
        => daily.Keys.Where(k => k.UserId == id && k.Date < date).Select(k => k.Date).DefaultIfEmpty(DateOnly.MinValue).Max();

    /// <summary>Fixed recurring night: ignore quota and reserve only that date.</summary>
    public DispatchEngineer? SelectOn(IEnumerable<DispatchEngineer> eligible, DateOnly date)
    {
        var engineer = eligible.DistinctBy(e => e.UserId).OrderBy(e => Week(e.UserId, date))
            .ThenBy(e => Day(e.UserId, date)).ThenBy(e => LastBefore(e.UserId, date))
            .ThenBy(e => e.UserId.Length).ThenBy(e => e.UserId, StringComparer.Ordinal).FirstOrDefault();
        if (engineer is not null) daily[(engineer.UserId, date)] = Day(engineer.UserId, date) + 1;
        return engineer;
    }

    public (DispatchEngineer? Engineer, DateOnly Date, string? Reason) Select(
        IEnumerable<DispatchEngineer> eligible, DateOnly start)
    {
        var engineers = eligible.DistinctBy(e => e.UserId).ToArray();
        if (engineers.Length == 0) return (null, start, "NO_ELIGIBLE_ENGINEER");
        for (var offset = 0; offset < SearchDays; offset++)
        {
            var date = start.AddDays(offset);
            var engineer = engineers.Where(e => Day(e.UserId, date) < quotaPerDay)
                .OrderBy(e => Week(e.UserId, date)).ThenBy(e => Day(e.UserId, date))
                .ThenBy(e => LastBefore(e.UserId, date)).ThenBy(e => e.UserId.Length).ThenBy(e => e.UserId, StringComparer.Ordinal).FirstOrDefault();
            if (engineer is null) continue;
            daily[(engineer.UserId, date)] = Day(engineer.UserId, date) + 1;
            return (engineer, date, null);
        }
        return (null, start, "SEARCH_LIMIT_EXCEEDED");
    }
}

public static class AutoDispatchPlanner
{
    public const int CandidateLimit = 2000;
    public static int SeverityRank(Severity severity) => severity switch
    {
        Severity.Critical => 4, Severity.High => 3, Severity.Medium => 2, Severity.Low => 1, _ => 0,
    };

    public static AutoDispatchPreview Plan(DateOnly start, IEnumerable<DispatchFault> candidates,
        IEnumerable<DispatchEngineer> engineers, IEnumerable<EngineerLoad> loads, AutoDispatchOptions options,
        IEnumerable<DispatchPole>? poles = null)
    {
        options.Validate();
        var skipped = new List<DispatchSkipped>();
        // Every kind draws on ONE board, so an engineer's night holds at most the quota across all of them. Concat is the
        // priority: a pole to locate never takes a night from a fault.
        var board = new EngineerLoadBoard(loads, options.QuotaPerDay);
        var people = engineers.ToArray();
        var proposals = FaultShifts(start, candidates, options, skipped).Concat(PoleShifts(start, poles ?? [], options, skipped))
            .Select(shift =>
            {
                var slot = board.Select(people.Where(e => e.CommuneId == shift.CommuneId), start);
                return shift with
                {
                    ScheduledDate = slot.Date, DueDate = slot.Date, AssignedTo = slot.Engineer?.UserId,
                    AssignedToName = slot.Engineer?.FullName, UnassignedReason = slot.Reason,
                };
            }).OrderBy(p => p.ScheduledDate).ToArray();
        return new(start, proposals.Sum(p => p.FaultIds.Length),
            proposals.Where(p => p.TaskKind == TaskKind.PoleGpsUpdate).Sum(p => p.PoleIds.Length),
            proposals.Length, proposals, skipped.ToArray());
    }

    /// <summary>Inspection and repair shifts in priority order, not scheduled yet.</summary>
    private static IEnumerable<DispatchProposal> FaultShifts(DateOnly start, IEnumerable<DispatchFault> candidates,
        AutoDispatchOptions options, List<DispatchSkipped> skipped)
    {
        var batches = new List<(DispatchFault[] Faults, int Units, int Index, int Count, DateTime Detected, bool ByCabinet, string Key)>();
        foreach (var kind in candidates.OrderByDescending(f => SeverityRank(f.Severity)).ThenBy(f => f.DetectedAt)
                     .ThenBy(f => f.FaultId.Length).ThenBy(f => f.FaultId, StringComparer.Ordinal).GroupBy(f => f.TaskKind))
        {
            skipped.AddRange(kind.Skip(CandidateLimit).Select(f => new DispatchSkipped(f.TaskKind, f.FaultId, null, "LIMIT_EXCEEDED")));
            var selected = kind.Take(CandidateLimit).ToArray();
            // A road groups first; a fault with no road but a cabinet (IoT) groups by its cabinet; only a fault with neither is skipped.
            skipped.AddRange(selected.Where(f => f.SegmentId is null && f.CabinetId is null)
                .Select(f => new DispatchSkipped(f.TaskKind, f.FaultId, null, "NO_SEGMENT")));
            foreach (var group in selected.Where(f => f.SegmentId is not null || f.CabinetId is not null)
                         .GroupBy(f => (f.CommuneId, ByCabinet: f.SegmentId is null, Key: (f.SegmentId ?? f.CabinetId)!)))
            {
                var units = group.GroupBy(f => (IsPole: f.PoleId is not null, Id: f.PoleId ?? f.FaultId))
                    .OrderBy(g => !g.Key.IsPole).ThenBy(g => g.Key.IsPole ? g.Min(f => f.Along) : 0d)
                    .ThenBy(g => g.Key.Id.Length).ThenBy(g => g.Key.Id, StringComparer.Ordinal)
                    .Select(g => g.OrderBy(f => f.FaultId.Length).ThenBy(f => f.FaultId, StringComparer.Ordinal).ToArray()).ToArray();
                var chunks = units.Chunk(options.MaxPolesPerOrder).ToArray();
                for (var i = 0; i < chunks.Length; i++)
                    // Detection time is the SEGMENT's earliest, so chunks of one road with equal severity / score keep road order (ca 1 before ca 2).
                    batches.Add((chunks[i].SelectMany(x => x).ToArray(), chunks[i].Length, i + 1, chunks.Length, group.Min(f => f.DetectedAt),
                        group.Key.ByCabinet, group.Key.Key));
            }
        }
        // Repair precedes inspection right after severity: below detected_at, which hardly ever ties, the rule would never apply.
        return batches.OrderByDescending(b => b.Faults.Max(f => SeverityRank(f.Severity)))
            .ThenBy(b => b.Faults[0].TaskKind != TaskKind.Repair)
            .ThenByDescending(b => b.Faults.Max(f => f.PriorityScore)).ThenBy(b => b.Detected)
            .ThenBy(b => b.ByCabinet).ThenBy(b => b.Key.Length).ThenBy(b => b.Key, StringComparer.Ordinal)
            .ThenBy(b => b.Index).ThenBy(b => b.Faults[0].CommuneId.Length).ThenBy(b => b.Faults[0].CommuneId, StringComparer.Ordinal)
            .Select(b =>
            {
                var first = b.Faults[0];
                var verb = first.TaskKind == TaskKind.Repair ? "Sửa chữa" : "Kiểm tra";
                var title = b.ByCabinet
                    ? Title($"{verb} tủ ", first.CabinetName ?? first.CabinetId!, $" - {b.Units} sự cố IoT" + Part(b.Index, b.Count))
                    : Title($"{verb} {b.Units} cột sự cố - ", first.SegmentName, Part(b.Index, b.Count));
                return new DispatchProposal(first.TaskKind, title,
                    start, start, null, b.Faults.Select(f => f.FaultId).ToArray(), Note,
                    first.CommuneId, b.ByCabinet ? null : first.SegmentId, b.ByCabinet ? null : first.SegmentName, null,
                    b.Faults.Select(f => f.PoleId).OfType<string>().Distinct().ToArray(), b.Units,
                    b.Faults.MaxBy(f => SeverityRank(f.Severity))!.Severity, null, b.ByCabinet ? b.Key : null);
            }).ToArray();
    }

    /// <summary>pole_gps_update shifts, oldest pole first, not scheduled yet. An unlocated pole has no place along its road.</summary>
    private static IEnumerable<DispatchProposal> PoleShifts(DateOnly start, IEnumerable<DispatchPole> candidates,
        AutoDispatchOptions options, List<DispatchSkipped> skipped)
    {
        var sorted = candidates.OrderBy(p => p.CreatedAt).ThenBy(p => p.PoleId.Length).ThenBy(p => p.PoleId, StringComparer.Ordinal).ToArray();
        // Blocked poles leave BEFORE the cap: old poles no order can name must not crowd out the ones that can be sent.
        skipped.AddRange(sorted.Where(p => p.BlockingReason is not null)
            .Select(p => new DispatchSkipped(TaskKind.PoleGpsUpdate, null, p.PoleId, p.BlockingReason!)));
        var ready = sorted.Where(p => p.BlockingReason is null).ToArray();
        skipped.AddRange(ready.Skip(CandidateLimit)
            .Select(p => new DispatchSkipped(TaskKind.PoleGpsUpdate, null, p.PoleId, "LIMIT_EXCEEDED")));
        return ready.Take(CandidateLimit).GroupBy(p => (p.CommuneId, SegmentId: p.SegmentId!))
            .SelectMany(group =>
            {
                var chunks = group.Chunk(options.MaxPolesPerGpsOrder).ToArray();
                return chunks.Select((poles, i) => (Poles: poles, Index: i + 1, Count: chunks.Length));
            })
            .OrderBy(b => b.Poles[0].CreatedAt).ThenBy(b => b.Poles[0].SegmentId!.Length)
            .ThenBy(b => b.Poles[0].SegmentId, StringComparer.Ordinal).ThenBy(b => b.Index)
            .Select(b => new DispatchProposal(TaskKind.PoleGpsUpdate,
                Title($"Cập nhật vị trí và trạng thái đèn {b.Poles.Length} cột - ", b.Poles[0].SegmentName, Part(b.Index, b.Count)),
                start, start, null, [], Note, b.Poles[0].CommuneId, b.Poles[0].SegmentId, b.Poles[0].SegmentName, null,
                b.Poles.Select(p => p.PoleId).ToArray(), b.Poles.Length, null, null, null)).ToArray();
    }

    private const string Note = "Phân lịch tự động";
    private static string Part(int index, int count) => count > 1 ? $" (ca {index}/{count})" : "";
    /// <summary>A road or cabinet name may be longer than a title: the NAME is clipped, so the create endpoint takes the proposal.</summary>
    private static string Title(string head, string name, string tail)
        => head + Notifier.Clip(name, WorkOrderRules.MaxTitleLength - head.Length - tail.Length) + tail;
}
