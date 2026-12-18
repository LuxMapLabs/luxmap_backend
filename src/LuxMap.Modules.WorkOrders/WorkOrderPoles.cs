using System.Net;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.LinearReferencing;

namespace LuxMap.Modules.WorkOrders;

/// <summary>
/// One pole an engineer will meet on a work order, with the latest published status (survey or confirmed pole photo).
/// SELF-SIGNED (drift WO-12), provisional until FW.
/// </summary>
public sealed record WorkOrderPole
{
    public required string PoleId { get; init; }

    /// <summary>The pole's permanent code (WO-POLE-REF); unique per commune only, never system-wide. <c>null</c> when it has none.</summary>
    public required string? ExternalRef { get; init; }

    public required string? SegmentId { get; init; }

    /// <summary>
    /// Code of the road named by <see cref="SegmentId"/>, unique per commune only. <c>null</c> when the road has no code, the pole
    /// has no road, or the road is outside the caller's commune scope.
    /// </summary>
    public required string? SegmentExternalRef { get; init; }

    /// <summary>Name of that road; <c>null</c> when the pole has no road or the road is outside the caller's commune scope.</summary>
    public required string? SegmentName { get; init; }

    /// <summary>
    /// 1-based place along its segment; null when the pole has no segment, no position yet (POLE-GEOM-NULL GN-6), or stands on a
    /// segment not drawn yet (ROAD-SEGMENT-GEOM-NULL RG-8) — there is no road to be "along".
    /// </summary>
    public int? Position { get; init; }

    /// <summary><c>null</c>, with <see cref="Position"/>, for a pole that has no position yet (POLE-GEOM-NULL GN-6).</summary>
    public required WorkOrderLocation? Location { get; init; }

    /// <summary><c>unknown</c> when no published sweep ever covered the pole — that is what unknown MEANS (Contract 3.1).</summary>
    public FixtureStatus FixtureStatus { get; init; }

    public double? StatusConfidence { get; init; }

    /// <summary>When the status was last seen by a published sweep; <c>null</c> for <c>unknown</c>.</summary>
    public DateTime? LastSeenAt { get; init; }

    public int OpenFaultCount { get; init; }
    public bool NearSensitivePoi { get; init; }

    /// <summary>The lamp in use; all <c>null</c> when the pole has no active fixture.</summary>
    public FixtureType? FixtureType { get; init; }
    public int? LampWatt { get; init; }
    public int? LampCount { get; init; }
    public string? FixtureId { get; init; }
    public string? LampCode { get; init; }
    public DateOnly? WarrantyExpiry { get; init; }
    public string? Manufacturer { get; init; }
    public string? LampModel { get; init; }

    /// <summary>Fittings in service, 0 or 1 since ONE-FIXTURE (drift OF-1); the lamp fields above describe it.</summary>
    public int FixtureCount { get; init; }

    /// <summary>Faults of THIS work order standing on the pole — the poles to repair or inspect.</summary>
    public required string[] WorkOrderFaultIds { get; init; }

    /// <summary>The free-text note on this spot (POLE-NOTE), read BEFORE the visit; <c>null</c> when none.</summary>
    public string? Note { get; init; }
}

/// <summary>
/// <c>GET /work-orders/{id}/poles</c> — what is on the road the engineer was sent to, and what we last
/// knew about each lamp, BEFORE the visit. The status is the latest accepted survey or confirmed pole photo;
/// this work order's own survey changes it only once a manager accepts the sweep.
/// </summary>
/// <remarks>
/// <para>
/// Poles are those on the work order's segments (<c>work_order_segment</c>, plus the single
/// <c>segment_id</c> of inspection and repair orders) UNION the poles carrying this order's faults, so a
/// repair created from faults lists its targets even without a segment.
/// </para>
/// <para>
/// Visibility is the work order's own: it is read through the same query filter as
/// <c>GET /work-orders/{id}</c>, so an order the caller cannot see is 404. Poles and segments then pass
/// the commune filter, so on an <c>inter_commune</c> road a caller sees only the poles of communes in
/// their scope — never another commune's. A road's code and name pass the same filter, so they are
/// <c>null</c> for a road outside the scope even though the caller's own poles stand on it.
/// </para>
/// <para>
/// Order: segments in work-order position, then along each segment's line. The ordering projects the pole
/// onto the line in the stored coordinates; it is an ORDER only, so no distance is emitted.
/// </para>
/// </remarks>
public sealed class WorkOrderPoleService(LuxMapDbContext db)
{
    private static readonly FaultStatus[] OpenStatuses = [.. FaultStatusSets.Open];

    /// <remarks>
    /// A pole_gps_update order names its poles (WO-POLE-GPS PG-5): its <c>segment_id</c> only says which road they stand on, so the
    /// whole-road branch skips it and only <c>work_order_pole_target</c> counts.
    /// </remarks>
    internal IQueryable<Pole> Targets(string id) => CoveredPoles(db.Set<WorkOrder>().Where(w => w.WorkOrderId == id))
        .Select(x => x.Pole);

    public IQueryable<Pole> CoveredTargets(IQueryable<WorkOrder> orders) => CoveredPoles(orders).Select(x => x.Pole);

    // Shared by the work-order pole list and the derived maintenance lookup. Keep coverage in one place.
    internal IQueryable<WorkOrderPoleCoverage> CoveredPoles(IQueryable<WorkOrder> orders) =>
        from p in db.Set<Pole>()
        from w in orders
        where (p.RetiredAt == null || p.RetiredAt >= w.CreatedAt) && w.TaskKind != TaskKind.Maintenance && ((p.SegmentId != null && ((w.TaskKind == TaskKind.Inspection || w.TaskKind == TaskKind.Repair) && w.SegmentId == p.SegmentId
                || db.Set<WorkOrderSegment>().Any(s => s.WorkOrderId == w.WorkOrderId && s.SegmentId == p.SegmentId)))
            || db.Set<WorkOrderPoleTarget>().Any(t => t.WorkOrderId == w.WorkOrderId && t.PoleId == p.PoleId)
            || (from link in db.Set<WorkOrderFault>() join fault in db.Set<Fault>() on link.FaultId equals fault.FaultId
                where link.WorkOrderId == w.WorkOrderId && fault.PoleId == p.PoleId select link).Any())
        select new WorkOrderPoleCoverage { Pole = p, Order = w };

    public async Task<PagedResult<WorkOrderPole>> PolesAsync(string id, PageRequest page, CancellationToken ct)
    {
        var order = await db.Set<WorkOrder>().AsNoTracking().Where(x => x.WorkOrderId == id)
            .Select(x => new { x.SegmentId }).FirstOrDefaultAsync(ct)
            ?? throw new LuxMapException("WORK_ORDER_NOT_FOUND", HttpStatusCode.NotFound, "WORK ORDER NOT FOUND");

        var segmentIds = await db.Set<WorkOrderSegment>().AsNoTracking().Where(x => x.WorkOrderId == id)
            .OrderBy(x => x.Position).Select(x => x.SegmentId).ToListAsync(ct);
        if (order.SegmentId is { } own && !segmentIds.Contains(own)) segmentIds.Add(own);

        var faultsByPole = (await (
            from link in db.Set<WorkOrderFault>().AsNoTracking()
            join fault in db.Set<Fault>().AsNoTracking() on link.FaultId equals fault.FaultId
            where link.WorkOrderId == id && fault.PoleId != null
            select new { PoleId = fault.PoleId!, fault.FaultId, fault.CreatedAt })
            .ToListAsync(ct))
            .GroupBy(x => x.PoleId)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.CreatedAt).ThenBy(x => x.FaultId.Length)
                .ThenBy(x => x.FaultId, StringComparer.Ordinal).Select(x => x.FaultId).ToArray());

        var rows = await Targets(id).AsNoTracking()
            .Select(p => new
            {
                p.PoleId, p.ExternalRef, p.SegmentId, p.CreatedAt, p.Geom, p.NearSensitivePoi,
                p.Note,
                Status = db.Set<PoleCurrentStatus>().Where(s => s.PoleId == p.PoleId)
                    .Select(s => new { s.FixtureStatus, s.StatusConfidence, s.LastSeenAt }).FirstOrDefault(),
                Lamp = db.Set<Fixture>().Where(f => f.PoleId == p.PoleId && f.RemovedDate == null)
                    .OrderBy(f => f.Slot)
                    .Select(f => new { f.FixtureId, f.LampCode, f.WarrantyExpiry, f.Manufacturer, f.LampModel, f.FixtureType, f.LampWatt, f.LampCount }).FirstOrDefault(),
                FixtureCount = db.Set<Fixture>().Count(f => f.PoleId == p.PoleId && f.RemovedDate == null),
                // FaultStatusSets.Open is the one definition of an open fault (BE-18); never a copied list.
                OpenFaults = db.Set<Fault>().Count(f => f.PoleId == p.PoleId && OpenStatuses.Contains(f.FaultStatus)),
            })
            .ToListAsync(ct);

        // Geometry for every road a returned pole stands on — including roads reached only through the
        // order's faults, whose poles would otherwise all project to 0 and sort by ID.
        var roadIds = rows.Select(r => r.SegmentId).OfType<string>().Distinct().ToArray();
        // Code and name go on the wire, so they come through the commune filter: one query for every road in the answer.
        var roads = await db.Set<RoadSegment>().AsNoTracking().Where(s => roadIds.Contains(s.SegmentId))
            .Select(s => new { s.SegmentId, s.ExternalRef, s.SegmentName })
            .ToDictionaryAsync(s => s.SegmentId, ct);
        // 🔴 Unfiltered ON PURPOSE, and only for ordering. An inter_commune road belongs to another commune,
        // so the commune filter hides it from this caller even though THEIR poles stand on it; with the
        // geometry missing every pole would project to 0 and sort by id. The poles above already passed the
        // filter, and nothing of the road except the order along it leaves this method.
        var lines = (await db.Set<RoadSegment>().AsNoTracking().IgnoreQueryFilters().Where(s => roadIds.Contains(s.SegmentId))
            .Select(s => new { s.SegmentId, s.Geom }).ToListAsync(ct))
            // A segment not drawn yet (ROAD-SEGMENT-GEOM-NULL RG-8) has no line: left out, so its poles read as unplaced below.
            .Where(s => s.Geom is not null).ToDictionary(s => s.SegmentId, s => new LengthIndexedLine(s.Geom!));

        var ordered = rows
            .Select(r => new
            {
                Row = r,
                SegmentOrder = r.SegmentId is { } segment && segmentIds.IndexOf(segment) is var at and >= 0 ? at : int.MaxValue,
                Along = WorkOrderPoleOrdering.Along(r.SegmentId, r.Geom, lines),
                // No place along a road: the pole has no position (GN-6) or its road is not drawn (RG-8).
                Unplaced = r.Geom is null || (r.SegmentId is { } road && !lines.ContainsKey(road)),
            })
            .OrderBy(x => x.Row.SegmentId is null)
            .ThenBy(x => x.SegmentOrder).ThenBy(x => x.Row.SegmentId?.Length).ThenBy(x => x.Row.SegmentId, StringComparer.Ordinal)
            // POLE-GEOM-NULL GN-6 / ROAD-SEGMENT-GEOM-NULL RG-8: a pole with no place along the road — no position, or a road
            // not drawn — comes after the placed ones of its segment, in creation order.
            .ThenBy(x => x.Unplaced)
            .ThenBy(x => x.Along).ThenBy(x => x.Row.SegmentId is null || x.Unplaced ? x.Row.CreatedAt : default)
            .ThenBy(x => x.Row.PoleId.Length).ThenBy(x => x.Row.PoleId, StringComparer.Ordinal)
            .ToList();

        var positions = new Dictionary<string, int>();
        var all = ordered.Select(x =>
        {
            int? position = x.Row.SegmentId is { } segment && !x.Unplaced
                ? positions[segment] = positions.GetValueOrDefault(segment) + 1
                : null;
            var r = x.Row;
            var road = r.SegmentId is { } id ? roads.GetValueOrDefault(id) : null;
            return new WorkOrderPole
            {
                PoleId = r.PoleId,
                ExternalRef = r.ExternalRef,
                SegmentId = r.SegmentId,
                SegmentExternalRef = road?.ExternalRef,
                SegmentName = road?.SegmentName,
                Position = position,
                Location = r.Geom is null ? null : new WorkOrderLocation(r.Geom.Y, r.Geom.X),
                FixtureStatus = r.Status?.FixtureStatus ?? FixtureStatus.Unknown,
                StatusConfidence = r.Status?.StatusConfidence,
                LastSeenAt = r.Status?.LastSeenAt,
                OpenFaultCount = r.OpenFaults,
                NearSensitivePoi = r.NearSensitivePoi,
                FixtureType = r.Lamp?.FixtureType,
                LampWatt = r.Lamp?.LampWatt,
                LampCount = r.Lamp?.LampCount,
                FixtureId = r.Lamp?.FixtureId,
                LampCode = r.Lamp?.LampCode,
                WarrantyExpiry = r.Lamp?.WarrantyExpiry,
                Manufacturer = r.Lamp?.Manufacturer,
                LampModel = r.Lamp?.LampModel,
                FixtureCount = r.FixtureCount,
                WorkOrderFaultIds = faultsByPole.GetValueOrDefault(r.PoleId, []),
                Note = r.Note,
            };
        }).ToList();

        return PagedResult<WorkOrderPole>.From(page, all.Count, all.Skip(page.Skip).Take(page.PageSize).ToList());
    }
}

internal sealed class WorkOrderPoleCoverage
{
    public required Pole Pole { get; init; }
    public required WorkOrder Order { get; init; }
}
