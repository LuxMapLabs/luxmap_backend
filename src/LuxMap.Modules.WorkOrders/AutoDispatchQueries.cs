using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Http;
using System.Net;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.LinearReferencing;

namespace LuxMap.Modules.WorkOrders;

internal static class WorkOrderAssignees
{
    internal static IQueryable<AppUser> EligibleUsers(LuxMapDbContext db, string commune) => db.Set<AppUser>().Where(user =>
        user.Role == UserRole.FieldEngineer && !user.IsLocked
        && db.Set<AppUserCommune>().Any(link => link.UserId == user.UserId && link.CommuneId == commune));
    internal static async Task RequireAssignee(LuxMapDbContext db, string assigned, string commune, CancellationToken ct)
    {
        if (!await EligibleUsers(db, commune).AnyAsync(u => u.UserId == assigned, ct))
            throw new LuxMapException("ASSIGNEE_NOT_ELIGIBLE", HttpStatusCode.Conflict, "ASSIGNEE NOT ELIGIBLE",
                new Dictionary<string, object?> { ["assigned_to"] = assigned });
    }

    internal static async Task RequireSurveyAssignee(LuxMapDbContext db, string assigned, string[] ids, CancellationToken ct,
        string? publicationCommune = null)
    {
        foreach (var commune in await SurveyCommunes(db, ids, ct, publicationCommune))
            await RequireAssignee(db, assigned, commune, ct);
    }

    internal static async Task<string[]> SurveyCommunes(LuxMapDbContext db, string[] ids, CancellationToken ct, string? publicationCommune = null)
    {
        var roadQuery = db.Set<RoadSegment>().AsNoTracking();
        var poleQuery = db.Set<Pole>().AsNoTracking().Where(p => p.RetiredAt == null);
        // The job and an edit-triggered publication must use the same pole scope for an inter-commune road.
        if (publicationCommune is not null)
        {
            roadQuery = roadQuery.IgnoreQueryFilters();
            poleQuery = poleQuery.Where(x => x.CommuneId == publicationCommune);
        }
        var roads = await roadQuery.Where(x => ids.Contains(x.SegmentId)).Select(x => x.CommuneId).ToArrayAsync(ct);
        if (roads.Length != ids.Length)
            throw new LuxMapException("ASSET_NOT_FOUND", HttpStatusCode.NotFound, "Asset not found.");
        return roads.Concat(await poleQuery.Where(x => ids.Contains(x.SegmentId))
            .Select(x => x.CommuneId).Distinct().ToArrayAsync(ct)).Distinct().ToArray();
    }
}

internal static class WorkOrderLoads
{
    /// <summary>
    /// Every load in the window, plus each engineer's latest one before it (TIE-WAIT-1). That extra row lies in an earlier week, so
    /// it adds to no weekly or daily count; it only says how long they have waited.
    /// </summary>
    internal static async Task<List<EngineerLoad>> Read(LuxMapDbContext db, string[] engineerIds,
        DateOnly from, DateOnly to, CancellationToken ct, bool acrossCommunes = false)
    {
        var query = db.Set<WorkOrder>().AsNoTracking();
        if (acrossCommunes) query = query.IgnoreQueryFilters();
        var assigned = query.Where(w => w.AssignedTo != null && engineerIds.Contains(w.AssignedTo)
            && w.WoStatus != WorkOrderStatus.Cancelled && w.ScheduledDate != null);
        var loads = await assigned.Where(w => w.ScheduledDate >= from && w.ScheduledDate <= to)
            .Select(w => new EngineerLoad(w.AssignedTo!, w.ScheduledDate!.Value)).ToListAsync(ct);
        var latest = await assigned.Where(w => w.ScheduledDate < from).GroupBy(w => w.AssignedTo!)
            .Select(g => new { UserId = g.Key, Date = g.Max(w => w.ScheduledDate) }).ToListAsync(ct);
        loads.AddRange(latest.Select(x => new EngineerLoad(x.UserId, x.Date!.Value)));
        return loads;
    }
}

internal static class WorkOrderPoleOrdering
{
    /// <remarks>A pole with no position yet (POLE-GEOM-NULL) projects nowhere: 0, and the caller orders it apart.</remarks>
    internal static double Along(string? segment, Point? point, IReadOnlyDictionary<string, LengthIndexedLine> lines)
        => segment is not null && point is not null && lines.TryGetValue(segment, out var line) ? line.Project(point.Coordinate) : 0d;
}

public sealed class AutoDispatchRequest
{
    public string? CommuneId { get; init; }
    /// <summary>inspection, repair and / or pole_gps_update, each at most once; absent or null means inspection only. survey → 400.</summary>
    public TaskKind[]? TaskKinds { get; init; }
}

/// <summary>Read-only adapter. All business ordering and scheduling lives in AutoDispatchPlanner.</summary>
public sealed class AutoDispatchQueries(LuxMapDbContext db, TimeProvider clock, WorkOrderAgendaOptions agenda,
    AutoDispatchOptions options, WorkOrderFaultEligibility faultEligibility)
{
    public async Task<AutoDispatchPreview> Preview(AutoDispatchRequest? request, CancellationToken ct)
    {
        var kinds = request?.TaskKinds ?? [TaskKind.Inspection];
        if (kinds.Length == 0 || kinds.Distinct().Count() != kinds.Length
            || kinds.Any(k => k is not (TaskKind.Inspection or TaskKind.Repair or TaskKind.PoleGpsUpdate)))
            throw OptionalJson.Invalid("task_kinds");
        var scope = CommuneFilter.Narrow(db.CurrentCommuneScope, [request?.CommuneId ?? ""]);
        var start = agenda.NightOf(clock.GetUtcNow()).AddDays(options.LeadDays);
        // ONE query for every fault kind: with one each, a fault confirmed between the two reads would be in both proposals.
        var statuses = FaultStatusSets.Open.Where(s => kinds.Any(k => WorkOrderRules.Proposes(k, s))).ToArray();
        var query = faultEligibility.ForScheduling().Where(x => statuses.Contains(x.Status)
            && !db.Set<WorkOrderFault>().Any(link => link.FaultId == x.Fault.FaultId && link.ReleasedAt == null));
        if (scope is not null) query = query.Where(x => scope.Contains(x.Fault.CommuneId));
        // Keep overflow IDs for skipped, but fetch geometry only for the bounded candidate set.
        var faults = await query.Select(x => new
            {
                x.Fault.FaultId, x.Fault.CommuneId, x.Fault.SegmentId, x.Fault.PoleId, x.Fault.Severity,
                x.Fault.PriorityScore, x.Fault.DetectedAt, x.Fault.CabinetId, x.Status,
            })
            .OrderByDescending(f => f.Severity == Severity.Critical ? 4 : f.Severity == Severity.High ? 3
                : f.Severity == Severity.Medium ? 2 : 1)
            .ThenBy(f => f.DetectedAt).ThenBy(f => f.FaultId.Length).ThenBy(f => f.FaultId).ToListAsync(ct);
        var byKind = faults.GroupBy(f => kinds.Single(k => WorkOrderRules.Proposes(k, f.Status))).ToArray();
        var selected = byKind.SelectMany(g => g.Take(AutoDispatchPlanner.CandidateLimit).Select(f => (Kind: g.Key, Fault: f))).ToArray();
        var unlocated = kinds.Contains(TaskKind.PoleGpsUpdate) ? await UnlocatedPoles(scope, ct) : [];
        var roadIds = selected.Select(x => x.Fault.SegmentId).OfType<string>().Distinct().ToArray();
        // As in WorkOrderPoleService: unfiltered geometry ONLY, for scoped poles on inter-commune roads.
        var lines = (await db.Set<RoadSegment>().AsNoTracking().IgnoreQueryFilters().Where(s => roadIds.Contains(s.SegmentId))
            .Select(s => new { s.SegmentId, s.Geom }).ToListAsync(ct))
            // A segment not drawn yet (ROAD-SEGMENT-GEOM-NULL) has no line: left out, its poles project to 0 like any unplaced pole.
            .Where(s => s.Geom is not null).ToDictionary(s => s.SegmentId, s => new LengthIndexedLine(s.Geom!));
        // Names remain scoped; another commune's road name must never leak.
        var namedIds = roadIds.Union(unlocated.Select(p => p.SegmentId).OfType<string>()).ToArray();
        var names = await db.Set<RoadSegment>().AsNoTracking().Where(s => namedIds.Contains(s.SegmentId))
            .ToDictionaryAsync(s => s.SegmentId, s => s.SegmentName, ct);
        // IoT faults group by cabinet; a device's cabinet shares its commune (iot_node FK on (cabinet_id, commune_id)), so names stay scoped.
        var cabinetIds = selected.Select(x => x.Fault.CabinetId).OfType<string>().Distinct().ToArray();
        var cabinets = await db.Set<ElectricalCabinet>().AsNoTracking().Where(c => cabinetIds.Contains(c.CabinetId))
            .ToDictionaryAsync(c => c.CabinetId, c => c.CabinetName, ct);
        var poleIds = selected.Select(x => x.Fault.PoleId).OfType<string>().Distinct().ToArray();
        var poles = await db.Set<Pole>().AsNoTracking().Where(p => poleIds.Contains(p.PoleId))
            .Select(p => new { p.PoleId, p.SegmentId, p.Geom }).ToListAsync(ct);
        var positions = poles.ToDictionary(p => p.PoleId, p => WorkOrderPoleOrdering.Along(p.SegmentId, p.Geom, lines));
        var engineers = new List<DispatchEngineer>();
        foreach (var commune in selected.Select(x => x.Fault.CommuneId)
                     .Concat(unlocated.Where(p => p.BlockingReason is null).Select(p => p.CommuneId)).Distinct().Order(StringComparer.Ordinal))
            engineers.AddRange(await WorkOrderAssignees.EligibleUsers(db, commune).AsNoTracking()
                .Select(u => new DispatchEngineer(u.UserId, u.FullName, commune)).ToListAsync(ct));
        var engineerIds = engineers.Select(e => e.UserId).Distinct().ToArray();
        var from = EngineerLoadBoard.WeekStart(start);
        var to = EngineerLoadBoard.WeekStart(start.AddDays(EngineerLoadBoard.SearchDays - 1)).AddDays(6);
        var loads = await WorkOrderLoads.Read(db, engineerIds, from, to, ct);
        string Name(string? road) => road is null ? "" : names.GetValueOrDefault(road, road);
        var candidates = selected.Select(x => new DispatchFault(x.Fault.FaultId, x.Fault.CommuneId, x.Fault.SegmentId,
            Name(x.Fault.SegmentId), x.Fault.PoleId, positions.GetValueOrDefault(x.Fault.PoleId ?? ""), x.Fault.Severity,
            x.Fault.PriorityScore, x.Fault.DetectedAt, x.Fault.CabinetId,
            x.Fault.CabinetId is null ? null : cabinets.GetValueOrDefault(x.Fault.CabinetId), x.Kind)).ToArray();
        var preview = AutoDispatchPlanner.Plan(start, candidates, engineers, loads, options,
            unlocated.Select(p => p with { SegmentName = Name(p.SegmentId) }));
        return preview with { Skipped = [.. preview.Skipped, .. byKind.SelectMany(g => g.Skip(AutoDispatchPlanner.CandidateLimit)
            .Select(f => new DispatchSkipped(g.Key, f.FaultId, null, "LIMIT_EXCEEDED")))] };
    }

    /// <summary>The same poles and blocking reasons the missing_gps suggestions show, of every data source, that no open order holds.</summary>
    private Task<List<DispatchPole>> UnlocatedPoles(IReadOnlyList<string>? scope, CancellationToken ct)
    {
        var query = SchedulingSuggestionService.Poles(db, survey: false, sources: null).Where(p => p.WorkOrderId == null);
        if (scope is not null) query = query.Where(p => scope.Contains(p.CommuneId));
        return query.Select(p => new DispatchPole(p.Id, p.CommuneId, p.SegmentId, "", p.CreatedAt, p.BlockingReason)).ToListAsync(ct);
    }
}
