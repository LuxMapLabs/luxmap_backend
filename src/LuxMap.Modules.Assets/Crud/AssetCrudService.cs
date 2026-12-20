using System.Net;
using LuxMap.Modules.Assets.Photos;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Import;
using LuxMap.Modules.Assets.Warranty;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Contracts.Warranty;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using Npgsql;

namespace LuxMap.Modules.Assets.Crud;

/// <summary>
/// Asset CRUD (BE-12a) — the write half of asset management, plus a listing that returns ids only.
/// </summary>
/// <remarks>
/// <b>Poles are the one asset with a DELETE</b> (BE-12, drift 43); fixtures have none. A pole row typed
/// in by mistake was never a pole that stood and was taken down, so deleting it records nothing false,
/// and the foreign keys — <c>fault</c> and <c>lux_reading</c> hold it with <c>Restrict</c> — decide
/// whether it may go. Retiring a lamp is a real event, which is what <c>fixture.removed_date</c> is for.
/// </remarks>
public sealed class AssetCrudService(
    LuxMapDbContext dbContext, ICommuneScopeAccessor scopeAccessor, ICurrentActorAccessor actor, ICabinetDeviceLookup devices,
    WarrantyCalendar warranty, ISurveyCorridor corridor, IFeederControlLookup controls, PoleRelocation relocation, AssetPhotoReader photos,
    IFeederHealthLookup feederHealth, IPoleQrCodes qrCodes, AssetPhotoService assetPhotos, Maintenance.AssetMaintenanceService maintenance,
    Maintenance.PoleMaintenanceReader poleMaintenance, IEnumerable<IPoleRetirementBlockers> retirementBlockers)
{
    private static FeederHealthState InventoryHealth(FeederHealthSnapshot? snapshot, FeederControlSnapshot? control)
        => snapshot is { PowerState: not FeederHealthState.Unknown } ? snapshot.PowerState
            : control is not null ? FeederHealthState.Warning : FeederHealthState.Unknown;

    // ── BE-12b reads ──────────────────────────────────────────────────────────────────────────
    //
    // These replace the PagedResult<string> placeholder BE-12a shipped. The three questions the
    // placeholder was waiting on — emit external_ref? data_source? feeder_id? — were answered YES
    // on 22/09/2026; docs/review/BE-12b-read-shape.md carries the reasoning.

    /// <param name="missingGeometry">
    /// <c>true</c> keeps only segments with no drawn route yet (ROAD-SEGMENT-GEOM-NULL RG-5), the work list for whoever draws them; <c>false</c> is
    /// no restriction. Applied BEFORE the total and the page, like <c>missing_location</c> on poles.
    /// </param>
    /// <param name="nearby">
    /// SEGMENT-PROXIMITY: when set, the OTHER roads come nearest first with their distance, instead of in creation order.
    /// </param>
    public Task<PagedResult<SegmentListItem>> ListSegmentsAsync(
        IReadOnlyList<string>? communes, PageRequest page, bool missingGeometry, SegmentNearby? nearby, CancellationToken ct)
    {
        if (nearby is not null) return ListNearbySegmentsAsync(communes, page, missingGeometry, nearby, ct);

        System.Linq.Expressions.Expression<Func<RoadSegment, bool>>? filter = missingGeometry ? segment => segment.Geom == null : null;
        return ListAsync(communes, page, (RoadSegment segment) => segment.SegmentId, SegmentRow, filter, ct);
    }

    private async Task<PagedResult<SegmentListItem>> ListNearbySegmentsAsync(
        IReadOnlyList<string>? communes, PageRequest page, bool missingGeometry, SegmentNearby nearby, CancellationToken ct)
    {
        var picked = nearby.SegmentIds;

        // Through the commune query filter only: commune_id narrows the results, never which roads may be picked (SP-6).
        var anchors = await dbContext.Set<RoadSegment>().AsNoTracking()
            .Where(segment => picked.Contains(segment.SegmentId))
            .Select(segment => new { segment.SegmentId, segment.Geom })
            .ToListAsync(ct);

        var unseen = picked.Except(anchors.Select(anchor => anchor.SegmentId), StringComparer.Ordinal).ToArray();
        if (unseen.Length > 0) throw SegmentNearby.NotFound(unseen);

        var undrawn = anchors.Where(anchor => anchor.Geom is null).Select(anchor => anchor.SegmentId).ToArray();
        if (undrawn.Length > 0) throw SegmentNearby.NoGeometry(undrawn);

        var candidates = dbContext.Set<RoadSegment>().AsNoTracking().Where(segment => !picked.Contains(segment.SegmentId));
        if (communes is not null) candidates = candidates.Where(segment => communes.Contains(segment.CommuneId));
        if (missingGeometry) candidates = candidates.Where(segment => segment.Geom == null);

        var ranked = nearby.Rank(candidates, SegmentNearby.Merge(anchors.Select(anchor => anchor.Geom!)));
        var total = await ranked.CountAsync(ct);
        var slice = await ranked.Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);

        var ids = slice.Select(row => row.SegmentId).ToArray();
        var rows = await dbContext.Set<RoadSegment>().AsNoTracking()
            .Where(segment => ids.Contains(segment.SegmentId))
            .Select(SegmentRow)
            .ToDictionaryAsync(row => row.SegmentId, ct);

        // A road deleted between the two reads simply drops off this page.
        var items = slice.Where(row => rows.ContainsKey(row.SegmentId))
            .Select(row => rows[row.SegmentId] with { DistanceM = row.Metres })
            .ToList();

        return PagedResult<SegmentListItem>.From(page, total, items);
    }

    public async Task<PagedResult<FeederListItem>> ListFeedersAsync(
        IReadOnlyList<string>? communes, PageRequest page, CancellationToken ct)
    {
        var result = await ListAsync(communes, page, (Feeder feeder) => feeder.FeederId, FeederRow, null, ct);
        var feederIds = result.Items.Select(item => item.FeederId).ToArray();
        var reports = await controls.ControlsAsync(feederIds, ct);
        var health = await feederHealth.ReadHealthAsync(feederIds, ct);
        return result with
        {
            Items = [.. result.Items.Select(item => item with
            {
                NodeId = health.GetValueOrDefault(item.FeederId)?.NodeId ?? reports.GetValueOrDefault(item.FeederId)?.NodeId,
                PowerState = InventoryHealth(health.GetValueOrDefault(item.FeederId), reports.GetValueOrDefault(item.FeederId)),
                LampState = health.GetValueOrDefault(item.FeederId)?.LampState ?? FeederPowerState.Unknown,
            })],
        };
    }

    /// <param name="unassignedSegment">
    /// <c>true</c> keeps only poles that are on no segment (POLE-SEGMENT-NULL D-2); <c>false</c> is no restriction. Applied BEFORE the
    /// total and the page, so <c>total</c> counts the filtered set. Unrelated to <c>feeders/poles?unassigned=true</c>, which is about circuits.
    /// </param>
    /// <param name="missingLocation">
    /// <c>true</c> keeps only poles with no position yet (POLE-GEOM-NULL GN-10), the work list for the field engineer; <c>false</c> is no restriction.
    /// Combines with <paramref name="unassignedSegment"/> as AND, and is applied before the total and the page.
    /// </param>
    public async Task<PagedResult<PoleListItem>> ListPolesAsync(
        IReadOnlyList<string>? communes, PageRequest page, bool unassignedSegment, bool missingLocation, CancellationToken ct)
    {
        System.Linq.Expressions.Expression<Func<Pole, bool>>? filter = (unassignedSegment, missingLocation) switch
        {
            (true, true) => pole => pole.RetiredAt == null && pole.SegmentId == null && pole.Geom == null,
            (true, false) => pole => pole.RetiredAt == null && pole.SegmentId == null,
            (false, true) => pole => pole.RetiredAt == null && pole.Geom == null,
            _ => pole => pole.RetiredAt == null,
        };
        var result = await ListAsync(communes, page, (Pole pole) => pole.PoleId, PoleRow, filter, ct);
        var maintained = await poleMaintenance.ReadAsync([.. result.Items.Select(p => p.PoleId)], ct);
        var window = warranty.Window();
        var galleries = await photos.PolesAsync([.. result.Items.Select(p => p.PoleId)], ct);
        return result with { Items = [.. result.Items.Select(item =>
        {
            var gallery = galleries.GetValueOrDefault(item.PoleId) ?? [];
            return WithWarranty(item, window) with
            {
                PhotoCount = gallery.Count, CoverPhoto = AssetPhotoReader.Cover(gallery),
                LastMaintainedAt = maintained.GetValueOrDefault(item.PoleId)?.LastMaintainedAt,
                LastMaintenanceWorkOrderId = maintained.GetValueOrDefault(item.PoleId)?.WorkOrderId,
                LastMaintenanceSource = maintained.GetValueOrDefault(item.PoleId)?.Source,
            };
        })] };
    }

    /// <summary>Cabinets, with the devices mounted in each (CAB-8 / CABINET-MULTI-NODE).</summary>
    /// <remarks>
    /// The device comes from a second query through <see cref="ICabinetDeviceLookup"/>: this module cannot see
    /// <c>iot_node</c>. One query for the whole page, not one per row.
    /// </remarks>
    public async Task<PagedResult<CabinetListItem>> ListCabinetsAsync(
        IReadOnlyList<string>? communes, bool includeRetired, PageRequest page, CancellationToken ct)
    {
        System.Linq.Expressions.Expression<Func<ElectricalCabinet, bool>>? inService =
            includeRetired ? null : cabinet => cabinet.RetiredAt == null;
        var result = await ListAsync(communes, page, (ElectricalCabinet cabinet) => cabinet.CabinetId, CabinetRow, inService, ct);
        var dates = await maintenance.DatesAsync(MaintenanceAssetKind.Cabinet, result.Items.Select(i => i.CabinetId).ToArray(), ct);
        var mounted = await devices.DevicesAsync([.. result.Items.Select(item => item.CabinetId)], ct);
        var galleries = await photos.CabinetsAsync([.. result.Items.Select(item => item.CabinetId)], ct);
        var window = warranty.Window();

        return result with
        {
            Items = [.. result.Items.Select(item =>
            {
                var gallery = galleries.GetValueOrDefault(item.CabinetId) ?? [];
                var date = dates.GetValueOrDefault(item.CabinetId) ?? new(null, null, MaintenanceStatus.Unknown, null);
                return item with { WarrantyStatus = window.Classify(item.WarrantyExpiry), LastMaintainedAt = date.LastMaintainedAt, NextMaintenanceDue = date.NextMaintenanceDue,
                    MaintenanceStatus = date.MaintenanceStatus, ActiveMaintenanceWorkOrderId = date.ActiveMaintenanceWorkOrderId, IotNodeIds = mounted.GetValueOrDefault(item.CabinetId) ?? [], PhotoCount = gallery.Count, CoverPhoto = AssetPhotoReader.Cover(gallery) };
            })],
        };
    }

    /// <summary>One pole, read for the inventory screen.</summary>
    /// <remarks>
    /// <para>
    /// Outside the caller's commune this is <b>404</b>, not 403: the query filter makes the row not
    /// exist for them, and Contract section 7 asks for absence rather than a refusal that would
    /// confirm the id is real somewhere else.
    /// </para>
    /// <para>
    /// TWO queries for one asset, deliberately. The list projection is reused as-is so the detail
    /// view cannot drift from the row a client just clicked; inlining it into a wider projection
    /// would mean writing those fields twice, and two copies of a shape is how they start
    /// disagreeing. A second round trip for a single row a human opened is the cheaper half of that
    /// trade.
    /// </para>
    /// </remarks>
    public async Task<PoleDetail> PoleAsync(string poleId, CancellationToken ct)
    {
        var poles = dbContext.Set<Pole>().AsNoTracking().Where(pole => pole.PoleId == poleId);

        var item = WithWarranty(await poles.Select(PoleRow).FirstOrDefaultAsync(ct) ?? throw NotFound("pole"), warranty.Window());

        var maintained = (await poleMaintenance.ReadAsync([poleId], ct)).GetValueOrDefault(poleId);
        item = item with { LastMaintainedAt = maintained?.LastMaintainedAt, LastMaintenanceWorkOrderId = maintained?.WorkOrderId,
            LastMaintenanceSource = maintained?.Source };

        var extra = await poles
            .Select(pole => new
            {
                pole.Geom,
                pole.CreatedAt, pole.RetiredAt,
                SegmentName = dbContext.Set<RoadSegment>()
                    .Where(segment => segment.SegmentId == pole.SegmentId)
                    .Select(segment => segment.SegmentName)
                    .FirstOrDefault(),
            })
            .FirstAsync(ct);

        var gallery = (await photos.PolesAsync([poleId], ct)).GetValueOrDefault(poleId) ?? [];
        return new PoleDetail
        {
            RetiredAt = extra.RetiredAt,
            Pole = item with { PhotoCount = gallery.Count, CoverPhoto = AssetPhotoReader.Cover(gallery) },
            AssetPhotos = gallery,

            // No segment, or an inter-commune road hidden by scope: keep the name null.
            SegmentName = extra.SegmentName,

            // No position yet (POLE-GEOM-NULL G-3): null, never a made-up point.
            GeomWkt = extra.Geom is null ? null : Wkt(extra.Geom),
            CreatedAt = extra.CreatedAt,
        };
    }

    /// <summary>One road segment, read for the inventory screen.</summary>
    public async Task<SegmentDetail> SegmentAsync(string segmentId, CancellationToken ct)
    {
        var segments = dbContext.Set<RoadSegment>().AsNoTracking()
            .Where(segment => segment.SegmentId == segmentId);

        var item = await segments.Select(SegmentRow).FirstOrDefaultAsync(ct)
            ?? throw NotFound("road segment");

        var extra = await segments
            .Select(segment => new { segment.Geom, segment.CreatedAt })
            .FirstAsync(ct);

        return new SegmentDetail { Segment = item, GeomWkt = extra.Geom is null ? null : Wkt(extra.Geom), CreatedAt = extra.CreatedAt };
    }

    /// <summary>One feeder, read for the inventory screen.</summary>
    public async Task<FeederDetail> FeederAsync(string feederId, CancellationToken ct)
    {
        var feeders = dbContext.Set<Feeder>().AsNoTracking()
            .Where(feeder => feeder.FeederId == feederId);

        var item = await feeders.Select(FeederRow).FirstOrDefaultAsync(ct) ?? throw NotFound("feeder");

        var extra = await feeders
            .Select(feeder => new { feeder.Geom, feeder.CreatedAt })
            .FirstAsync(ct);

        var health = await feederHealth.ReadHealthAsync([feederId], ct);
        var control = (await controls.ControlsAsync([feederId], ct)).GetValueOrDefault(feederId);
        return new FeederDetail
        {
            Feeder = item with
            {
                NodeId = health.GetValueOrDefault(feederId)?.NodeId ?? control?.NodeId,
                PowerState = InventoryHealth(health.GetValueOrDefault(item.FeederId), control),
                LampState = health.GetValueOrDefault(item.FeederId)?.LampState ?? FeederPowerState.Unknown,
            },

            // Null, not an empty string. Branch C surveyed no cable routes, so "no route recorded"
            // is the normal case and must stay distinguishable from a route that happens to be empty.
            GeomWkt = extra.Geom is null ? null : Wkt(extra.Geom),
            CreatedAt = extra.CreatedAt,
        };
    }

    /// <summary>One cabinet, read for the inventory screen (CAB-8). Out of scope is a 404, like every asset.</summary>
    public async Task<CabinetDetail> CabinetAsync(string cabinetId, CancellationToken ct)
    {
        var cabinets = dbContext.Set<ElectricalCabinet>().AsNoTracking()
            .Where(cabinet => cabinet.CabinetId == cabinetId);

        var item = await cabinets.Select(CabinetRow).FirstOrDefaultAsync(ct) ?? throw NotFound("cabinet");

        var extra = await cabinets
            .Select(cabinet => new { cabinet.Geom, cabinet.CreatedAt })
            .FirstAsync(ct);

        var date = (await maintenance.DatesAsync(MaintenanceAssetKind.Cabinet, [cabinetId], ct)).GetValueOrDefault(cabinetId)
            ?? new(null, null, MaintenanceStatus.Unknown, null);
        var mounted = await devices.DevicesAsync([cabinetId], ct);

        var gallery = (await photos.CabinetsAsync([cabinetId], ct)).GetValueOrDefault(cabinetId) ?? [];
        return new CabinetDetail
        {
            Cabinet = item with { WarrantyStatus = warranty.Window().Classify(item.WarrantyExpiry), LastMaintainedAt = date.LastMaintainedAt, NextMaintenanceDue = date.NextMaintenanceDue, MaintenanceStatus = date.MaintenanceStatus, ActiveMaintenanceWorkOrderId = date.ActiveMaintenanceWorkOrderId, IotNodeIds = mounted.GetValueOrDefault(cabinetId) ?? [], PhotoCount = gallery.Count, CoverPhoto = AssetPhotoReader.Cover(gallery) },
            AssetPhotos = gallery,
            GeomWkt = Wkt(extra.Geom),
            CreatedAt = extra.CreatedAt,
        };
    }

    public async Task<string> CreateCabinetAsync(CreateCabinetRequest request, CancellationToken ct)
    {
        // First, so a malformed segment_id is a 400 before any lookup.
        var segmentId = request.ReadSegmentId();

        var communeId = await CheckedCommuneAsync(request.CommuneId!, ct);
        await RejectDuplicateRefAsync<ElectricalCabinet>(communeId, request.ExternalRef, ct);

        // Through the query filter: a segment the caller cannot see is not there (404), as for a pole.
        if (segmentId is not null)
        {
            await RequireAsync<RoadSegment>(segment => segment.SegmentId == segmentId, "road segment", ct);
        }

        // COMMUNE-BOUNDARY-GUARD D-12: after every existing 400/409, before the write. A cabinet always has a point.
        var geometry = Read<Point>(request.GeomWkt);
        await RequireInsideBoundaryAsync(communeId, geometry, "geom_wkt", ct);

        var cabinet = new ElectricalCabinet
        {
            ExternalRef = request.ExternalRef,
            CabinetName = request.CabinetName!,
            WarrantyExpiry = request.WarrantyExpiry,
            CommuneId = communeId,
            SegmentId = segmentId,
            Geom = geometry,
            DataSource = request.DataSource!.Value,
            InstallDate = AssetRegisterInput.Date(request.InstallDate),
            ManagingUnit = AssetRegisterInput.Unit(request.ManagingUnit),
            RatedCapacityKva = AssetRegisterInput.Capacity(request.RatedCapacityKva),
            MaintenanceIntervalMonths = AssetRegisterInput.Interval(request.MaintenanceIntervalMonths),
        };

        dbContext.Set<ElectricalCabinet>().Add(cabinet);
        Touch(cabinet);
        await dbContext.SaveChangesAsync(ct);
        return cabinet.CabinetId;
    }

    /// <summary>Full replacement of a cabinet. <c>commune_id</c> is not writable.</summary>
    public async Task UpdateCabinetAsync(string cabinetId, UpdateCabinetRequest request, CancellationToken ct)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        if (!await dbContext.Set<ElectricalCabinet>().AnyAsync(c => c.CabinetId == cabinetId, ct)) throw NotFound("cabinet");
        await dbContext.Database.ExecuteSqlAsync($"SELECT 1 FROM electrical_cabinet WHERE cabinet_id = {cabinetId} FOR UPDATE", ct);
        var cabinet = await RequireAsync<ElectricalCabinet>(candidate => candidate.CabinetId == cabinetId, "cabinet", ct);

        await RejectDuplicateRefAsync<ElectricalCabinet>(cabinet.CommuneId, request.ExternalRef, ct, cabinet.ExternalRef);

        // Only a NEW segment is looked up: keeping one the caller cannot see (an inter-commune road) must not fail the edit.
        var segmentId = request.ReadSegmentId(cabinet.SegmentId);
        if (segmentId is not null && segmentId != cabinet.SegmentId)
        {
            await RequireAsync<RoadSegment>(segment => segment.SegmentId == segmentId, "road segment", ct);
        }

        // D-4: this PUT always rewrites geom, so only a REAL move is checked; editing a cabinet that already sits outside
        // the outline without moving it stays possible.
        var geometry = Read<Point>(request.GeomWkt);
        if (CommuneBoundary.Moved(cabinet.Geom, geometry))
        {
            await RequireInsideBoundaryAsync(cabinet.CommuneId, geometry, "geom_wkt", ct);
        }

        var installDate = AssetRegisterInput.Date(request.InstallDate, cabinet.InstallDate);
        var unit = AssetRegisterInput.Unit(request.ManagingUnit, cabinet.ManagingUnit);
        var capacity = AssetRegisterInput.Capacity(request.RatedCapacityKva, cabinet.RatedCapacityKva);
        var interval = AssetRegisterInput.Interval(request.MaintenanceIntervalMonths, cabinet.MaintenanceIntervalMonths);
        var expiry = AssetRegisterInput.Date(request.WarrantyExpiry, cabinet.WarrantyExpiry, "warranty_expiry");
        cabinet.WarrantyExpiry = expiry;
        cabinet.InstallDate = installDate;
        cabinet.ManagingUnit = unit;
        cabinet.RatedCapacityKva = capacity;
        cabinet.MaintenanceIntervalMonths = interval;
        cabinet.ExternalRef = request.ExternalRef;
        cabinet.CabinetName = request.CabinetName!;
        cabinet.SegmentId = segmentId;
        cabinet.Geom = geometry;
        cabinet.DataSource = request.DataSource!.Value;
        Touch(cabinet);

        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Takes a cabinet out of use, keeping its history. Retiring a retired cabinet changes nothing.</summary>
    public async Task RetireCabinetAsync(string cabinetId, CancellationToken ct)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        var cabinet = await LockCabinetAsync(cabinetId, ct);
        if (cabinet.RetiredAt is not null) return;

        // The row lock holds back the triggers' FOR SHARE, so nothing can attach between these reads and the commit.
        var feederIds = await dbContext.Set<Feeder>().Where(feeder => feeder.CabinetId == cabinetId)
            .Select(feeder => feeder.FeederId).ToArrayAsync(ct);
        var nodeIds = (await devices.DevicesAsync([cabinetId], ct)).GetValueOrDefault(cabinetId) ?? [];
        var workOrderId = (await maintenance.DatesAsync(MaintenanceAssetKind.Cabinet, [cabinetId], ct))
            .GetValueOrDefault(cabinetId)?.ActiveMaintenanceWorkOrderId;
        if (feederIds.Length > 0 || nodeIds.Count > 0 || workOrderId is not null)
        {
            throw new LuxMapException(ErrorCodes.CabinetInUse, HttpStatusCode.Conflict,
                "Detach the cabinet's feeders and devices and finish or cancel its maintenance order before retiring it.",
                new Dictionary<string, object?>
                {
                    ["feeder_ids"] = feederIds, ["iot_node_ids"] = nodeIds, ["work_order_id"] = workOrderId,
                });
        }

        cabinet.RetiredAt = UtcMicrosecondClock.UtcNow();
        Touch(cabinet);
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Puts a retired cabinet back in service. A cabinet in service is left as it is.</summary>
    public async Task RestoreCabinetAsync(string cabinetId, CancellationToken ct)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        var cabinet = await LockCabinetAsync(cabinetId, ct);
        if (cabinet.RetiredAt is null) return;

        // Another cabinet may have taken the code since.
        await RejectDuplicateRefAsync<ElectricalCabinet>(cabinet.CommuneId, cabinet.ExternalRef, ct);
        cabinet.RetiredAt = null;
        Touch(cabinet);
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Scope first (404 without waiting), then the row lock, then the read the caller writes from.</summary>
    private async Task<ElectricalCabinet> LockCabinetAsync(string cabinetId, CancellationToken ct)
    {
        if (!await dbContext.Set<ElectricalCabinet>().AnyAsync(c => c.CabinetId == cabinetId, ct)) throw NotFound("cabinet");
        await dbContext.Database.ExecuteSqlAsync($"SELECT 1 FROM electrical_cabinet WHERE cabinet_id = {cabinetId} FOR UPDATE", ct);
        return await RequireAsync<ElectricalCabinet>(candidate => candidate.CabinetId == cabinetId, "cabinet", ct);
    }

    /// <summary>Deletes a cabinet. The foreign keys decide: a feeder or a device still holding it refuses.</summary>
    public Task DeleteCabinetAsync(string cabinetId, CancellationToken ct)
        => DeleteAsync<ElectricalCabinet>(
            candidate => candidate.CabinetId == cabinetId,
            "cabinet",
            "That cabinet still has feeders, a device or maintenance history pointing at it, so it cannot be deleted. Retire it instead.",
            ct);

    public async Task<string> CreateSegmentAsync(CreateSegmentRequest request, CancellationToken ct)
    {
        var (present, poleIds) = request.ReadPoleIds();
        await using var transaction = present ? await dbContext.Database.BeginTransactionAsync(ct) : null;
        var communeId = await CheckedCommuneAsync(request.CommuneId!, ct);
        await RejectDuplicateRefAsync<RoadSegment>(communeId, request.ExternalRef, ct);

        // Absent / null = a segment from the books with no route yet (ROAD-SEGMENT-GEOM-NULL RG-2); blank or malformed is still a 400.
        var geometry = request.GeomWkt is null ? null : Read<LineString>(request.GeomWkt);
        RequireLengthWhenDrawn(geometry, request.LengthM);

        var segment = new RoadSegment
        {
            ExternalRef = request.ExternalRef,
            SegmentName = request.SegmentName!,
            RoadClass = request.RoadClass!.Value,
            LengthM = request.LengthM,
            Geom = geometry,
            CommuneId = communeId,
            DataSource = request.DataSource!.Value,
        };

        dbContext.Set<RoadSegment>().Add(segment);
        if (present) await ReplaceSegmentPolesAsync(segment, poleIds, ct);
        Touch(segment);
        await dbContext.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return segment.SegmentId;
    }

    public async Task<string> CreateFeederAsync(CreateFeederRequest request, CancellationToken ct)
    {
        var communeId = await CheckedCommuneAsync(request.CommuneId!, ct);
        await RejectDuplicateRefAsync<Feeder>(communeId, request.ExternalRef, ct);
        await RequireCabinetInCommuneAsync(request.CabinetId, communeId, ct);

        var cabinetSource = TopologyLink.ResolveOrThrow(
            null, null, request.CabinetId, TopologyLink.Read(request.CabinetSource, CabinetSourceField), CabinetSourceField, "cabinet_id");

        var feeder = new Feeder
        {
            ExternalRef = request.ExternalRef,
            FeederName = request.FeederName!,
            CommuneId = communeId,
            Geom = request.GeomWkt is null ? null : Read<LineString>(request.GeomWkt),
            CabinetId = request.CabinetId,
            CabinetSource = cabinetSource,
        };

        dbContext.Set<Feeder>().Add(feeder);
        Touch(feeder);
        await dbContext.SaveChangesAsync(ct);
        return feeder.FeederId;
    }

    public async Task<string> CreatePoleAsync(CreatePoleRequest request, CancellationToken ct)
    {
        // First, so a malformed segment_id is a 400 before any lookup (a duplicate ref or a commune outside the scope must not hide it).
        var segmentId = request.ReadSegmentId();

        var communeId = await CheckedCommuneAsync(request.CommuneId!, ct);
        await RejectDuplicateRefAsync<Pole>(communeId, request.ExternalRef, ct);

        // Read through the query filter: a segment outside the caller's scope is simply not there,
        // which is the 404 Contract section 7 asks for rather than a 403 that would confirm it exists.
        // No segment (POLE-SEGMENT-NULL D-2) is a legitimate pole; a named one must still exist.
        if (segmentId is not null)
        {
            await RequireAsync<RoadSegment>(segment => segment.SegmentId == segmentId, "road segment", ct);
        }

        await RequireFeederInCommuneAsync(request.FeederId, communeId, ct);

        var feederSource = TopologyLink.ResolveOrThrow(
            null, null, request.FeederId, TopologyLink.Read(request.FeederSource, FeederSourceField), FeederSourceField, "feeder_id");

        // Absent / null creates a pole with no position yet (D-1), which is allowed even where no outline exists.
        var geometry = request.GeomWkt is null ? null : Read<Point>(request.GeomWkt);
        if (geometry is not null)
        {
            await RequireInsideBoundaryAsync(communeId, geometry, "geom_wkt", ct);
        }

        var pole = new Pole
        {
            ExternalRef = request.ExternalRef,
            SegmentId = segmentId,
            FeederId = request.FeederId,
            FeederSource = feederSource,
            CommuneId = communeId,
            // Absent / null = a pole from the books with no position yet (POLE-GEOM-NULL); blank or malformed is still a 400.
            Geom = geometry,
            NearSensitivePoi = request.NearSensitivePoi,
            DataSource = request.DataSource!.Value,
            Note = PoleNoteInput.Normalize(request.Note),
            InstallDate = AssetRegisterInput.Date(request.InstallDate),
            ManagingUnit = AssetRegisterInput.Unit(request.ManagingUnit),
        };

        PolePhysicalInput.Apply(pole, request.IsOwned, request.Material, request.HeightM, request.CrossSectionSizeMm, request.CrossSectionShape);
        dbContext.Set<Pole>().Add(pole);
        Touch(pole);
        await dbContext.SaveChangesAsync(ct);
        return pole.PoleId;
    }

    /// <summary>
    /// Records a lamp installation. This is also how a lamp is REPLACED: set <c>removed_date</c> on
    /// the old row, then create a new one.
    /// </summary>
    public async Task<string> CreateFixtureAsync(CreateFixtureRequest request, CancellationToken ct)
    {
        var pole = await RequireAsync<Pole>(candidate => candidate.PoleId == request.PoleId, "pole", ct);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        await dbContext.Database.ExecuteSqlAsync($"SELECT 1 FROM pole WHERE pole_id = {pole.PoleId} FOR UPDATE", ct);
        await dbContext.Entry(pole).ReloadAsync(ct);

        // ONE fitting in service per pole (ONE-FIXTURE, drift OF-1). A row that arrives already retired is
        // history, holds no slot and may coexist with any number of others. The
        // friendly check is here; the partial unique index ux_fixture_pole_slot_active is the guard that
        // cannot be raced past — see the catch around SaveChanges below.
        short slot = FixtureSlots.First;
        if (request.RemovedDate is null)
        {
            slot = await FreeSlotOrRejectAsync(pole.PoleId, ct);
        }
        else
        {
            RequireRemovedAfterInstall(request.RemovedDate.Value, request.InstallDate!.Value);
        }

        await FixtureInput.RequireLampCodeAsync(dbContext, pole.CommuneId, request.LampCode, pole.PoleId, null, ct);
        var fixture = new Fixture
        {
            Manufacturer = FixtureInput.Text(request.Manufacturer, 128, "manufacturer"),
            LampModel = FixtureInput.Text(request.LampModel, 128, "lamp_model"),
            LampCode = FixtureInput.Text(request.LampCode, 64, "lamp_code"),
            PoleId = pole.PoleId,

            // From the pole, never from the body — the same rule as LuxReading. A body-supplied value
            // could name a commune the caller is allowed to write while the pole sits in another, and
            // both the scope check and the write guard would wave it through.
            CommuneId = pole.CommuneId,

            FixtureType = request.FixtureType!.Value,
            PowerSource = request.PowerSource!.Value,
            LampWatt = request.LampWatt!.Value,
            LampCount = request.LampCount ?? 1,
            Slot = slot,
            InstallDate = request.InstallDate!.Value,
            RemovedDate = request.RemovedDate,
            WarrantyExpiry = request.WarrantyExpiry,
            RatedLifetimeHours = request.RatedLifetimeHours,
            DataSource = request.DataSource!.Value,
            Note = PoleNoteInput.Normalize(request.Note),
        };

        dbContext.Set<Fixture>().Add(fixture);
        Touch(fixture);

        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException failure) when (FixtureInput.IsLampCodeCollision(failure))
        {
            dbContext.ChangeTracker.Clear();
            throw FixtureInput.LampCodeTaken([pole.PoleId]);
        }
        catch (DbUpdateException failure) when (IsActiveFixtureCollision(failure))
        {
            // Two requests passed the check above at the same time; the index settled it.
            dbContext.ChangeTracker.Clear();
            throw ActiveFixtureConflict(pole.PoleId);
        }

        await transaction.CommitAsync(ct);
        return fixture.FixtureId;
    }

    /// <summary>
    /// Full replacement of a road segment (BE-12). <c>commune_id</c> is not writable.
    /// </summary>
    /// <remarks>
    /// Read through the query filter, so a segment outside the caller's scope is a 404 rather than a
    /// 403 that would confirm the id exists — Contract section 7.
    /// <para>
    /// <c>length_m</c> is overwritten with what the caller sent and is never recomputed from the new
    /// geometry. It is a DECLARED value (BE-10, rule 4): deriving it with <c>ST_Length</c> would make
    /// the number the front end shows shift by about 73 ppm for reasons nobody could explain.
    /// </para>
    /// </remarks>
    public async Task UpdateSegmentAsync(string segmentId, UpdateSegmentRequest request, CancellationToken ct)
    {
        var (present, poleIds) = request.ReadPoleIds();
        // Always explicit: the corridor is measured AFTER SaveChanges and has to be able to undo it.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        if (present)
        {
            if (!await dbContext.Set<RoadSegment>().AnyAsync(candidate => candidate.SegmentId == segmentId, ct))
                throw NotFound("road segment");
            // Serialize replacements of the same segment before taking the fixed-order pole locks.
            await dbContext.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM road_segment WHERE segment_id = {0} FOR UPDATE", [segmentId], ct);
        }
        var segment = await RequireAsync<RoadSegment>(candidate => candidate.SegmentId == segmentId, "road segment", ct);

        await RejectDuplicateRefAsync<RoadSegment>(segment.CommuneId, request.ExternalRef, ct, segment.ExternalRef);

        segment.ExternalRef = request.ExternalRef;
        segment.SegmentName = request.SegmentName!;
        segment.RoadClass = request.RoadClass!.Value;
        segment.LengthM = request.LengthM;
        // RG-2: a segment that has a route keeps one — absent / null is a 400; a segment without one stays undrawn unless a WKT arrives.
        // Read BEFORE any assignment: the 400 must leave the tracked row untouched.
        var geometry = request.GeomWkt is null ? null : Read<LineString>(request.GeomWkt);
        if (geometry is null && segment.Geom is not null)
        {
            throw new LuxMapException(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest,
                "geom_wkt is required for a segment that already has a route.",
                new Dictionary<string, object?> { ["field"] = "geom_wkt" });
        }

        // Only a drawn segment has something to measure; a length-less PUT of an undrawn one stays undrawn and length-less.
        RequireLengthWhenDrawn(geometry, request.LengthM);

        // Drawing a segment for the first time (null → line) IS a change of route, so the corridor is measured then (ASSET-SEG-2);
        // only an identical line, or no line at all, skips it. An undrawn segment taking poles (RG-13) has nothing to measure against.
        var rerouted = geometry is not null && (segment.Geom is null || !segment.Geom.EqualsExact(geometry));
        segment.Geom = geometry;
        segment.DataSource = request.DataSource!.Value;
        if (present) await ReplaceSegmentPolesAsync(segment, poleIds, ct);
        Touch(segment);

        await dbContext.SaveChangesAsync(ct);
        if (rerouted) await RequirePolesInCorridorAsync(segment, ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// ASSET-SEGMENT-LENGTH-NULL: a declared length is measured off a drawn line, so it is optional exactly when there is no line.
    /// 400 <c>VALIDATION_FAILED</c> on <c>length_m</c> when a segment is being saved WITH a route and no length.
    /// </summary>
    private static void RequireLengthWhenDrawn(LineString? geometry, int? lengthM)
    {
        if (geometry is not null && lengthM is null)
        {
            throw new LuxMapException(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest,
                "length_m is required for a segment that has a route.",
                new Dictionary<string, object?> { ["field"] = "length_m" });
        }
    }

    /// <summary>
    /// 409 <c>POLE_OFF_SEGMENT</c> when the line just saved leaves a pole of the segment outside the survey corridor
    /// (<see cref="ISurveyCorridor"/>); the caller's transaction then rolls the whole PUT back.
    /// </summary>
    /// <remarks>
    /// Runs after <c>SaveChanges</c> so it measures the membership the PUT produces: poles it detaches are gone, poles it
    /// assigns are in. The count is UNFILTERED on purpose — an <c>inter_commune</c> segment keeps poles of communes the
    /// caller cannot see, and a form that rebuilds the line from the poles it can see is exactly what strands them. Only
    /// a count leaves that query; ids are listed through the query filter.
    /// </remarks>
    private async Task RequirePolesInCorridorAsync(RoadSegment segment, CancellationToken ct)
    {
        // Only reached after the route was just saved, so it is drawn; the ! restates that for the compiler.
        var line = segment.Geom!;
        var limit = corridor.RouteCorridorM;
        var total = await dbContext.Set<Pole>().IgnoreQueryFilters().CountAsync(pole =>
            pole.RetiredAt == null && pole.SegmentId == segment.SegmentId && pole.Geom != null && SpatialFunctions.DistanceMeters(pole.Geom, line) > limit, ct);
        if (total == 0) return;

        var visible = await dbContext.Set<Pole>()
            .Where(pole => pole.RetiredAt == null && pole.SegmentId == segment.SegmentId && pole.Geom != null && SpatialFunctions.DistanceMeters(pole.Geom, line) > limit)
            .OrderBy(pole => pole.CreatedAt).ThenBy(pole => pole.PoleId.Length).ThenBy(pole => pole.PoleId)
            .Select(pole => pole.PoleId).Take(100).ToListAsync(ct);
        throw new LuxMapException(ErrorCodes.PoleOffSegment, HttpStatusCode.Conflict,
            $"That line leaves {total} pole(s) of the segment more than {limit:0.#} m away; a survey only sees poles "
            + "within that distance. Move or detach those poles first, or draw the line past them.",
            new Dictionary<string, object?>
            {
                ["segment_id"] = segment.SegmentId, ["pole_ids"] = visible, ["pole_count"] = total, ["corridor_m"] = limit,
            });
    }

    /// <summary>Full replacement of a feeder (BE-12). <c>commune_id</c> is not writable.</summary>
    /// <remarks>
    /// ⚠️ <b>Changing a feeder's commune is not possible here, and that is what keeps the poles on it
    /// consistent.</b> <c>RequireFeederInCommuneAsync</c> checks the match when a POLE is written; it
    /// never runs when the FEEDER moves. Were the commune writable, a feeder could be walked out from
    /// under poles that are already wired to it and every one of those pairs would quietly become
    /// cross-commune, with no write left to catch it.
    /// <para>
    /// <c>cabinet_id</c> is KEPT when the key is absent (CAB-6) — see <see cref="UpdateFeederRequest.CabinetId"/>.
    /// Moving or detaching a feeder a device switches is a 409 (CAB-4).
    /// </para>
    /// </remarks>
    public async Task UpdateFeederAsync(string feederId, UpdateFeederRequest request, CancellationToken ct)
    {
        var (cabinetSent, cabinetId) = request.ReadCabinetId();
        var feeder = await RequireAsync<Feeder>(candidate => candidate.FeederId == feederId, "feeder", ct);

        await RejectDuplicateRefAsync<Feeder>(feeder.CommuneId, request.ExternalRef, ct, feeder.ExternalRef);

        // Absent cabinet_id keeps the cabinet (CAB-6); a label may still be sent for the kept cabinet.
        var newCabinetId = cabinetSent ? cabinetId : feeder.CabinetId;
        var cabinetSource = TopologyLink.ResolveOrThrow(
            feeder.CabinetId, feeder.CabinetSource, newCabinetId,
            TopologyLink.Read(request.CabinetSource, CabinetSourceField), CabinetSourceField, "cabinet_id");

        if (!string.Equals(newCabinetId, feeder.CabinetId, StringComparison.Ordinal))
        {
            await RequireCabinetInCommuneAsync(newCabinetId, feeder.CommuneId, ct);
            await RejectSwitchedFeederMoveAsync(feeder.FeederId, ct);
        }

        TopologyLink.ApplyFeederCabinet(dbContext, feeder, newCabinetId, cabinetSource);

        feeder.ExternalRef = request.ExternalRef;
        feeder.FeederName = request.FeederName!;
        feeder.Geom = request.GeomWkt is null ? null : Read<LineString>(request.GeomWkt);
        Touch(feeder);

        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException failure) when (IsConstraint(failure, CabinetConstraints.RelayFeederSameCabinet))
        {
            // A device took this feeder over between the check above and the save; the relay's key settled it.
            dbContext.ChangeTracker.Clear();
            throw SwitchedFeeder(feederId, null);
        }
    }

    /// <summary>
    /// Full replacement of a pole (BE-12). <c>commune_id</c> is not writable.
    /// </summary>
    /// <remarks>
    /// ⚠️ <b>This can clear <c>feeder_id</c>, and silently, because that is what a full replacement
    /// means.</b> A caller that sends a partial body loses the pole's circuit. <c>PUT
    /// /assets/poles/{id}/feeder</c> is the endpoint for touching only the circuit, and it tells an
    /// absent key from an explicit <c>null</c>.
    /// <para>
    /// The feeder check is <see cref="RequireFeederInCommuneAsync"/> — the SAME call the create path
    /// and the narrow feeder endpoint make. Three write paths reaching one function is deliberate:
    /// the check lived on only one of them once before, and the other had the hole open.
    /// </para>
    /// </remarks>
    public async Task UpdatePoleAsync(string poleId, UpdatePoleRequest request, CancellationToken ct)
    {
        // First, so a body that leaves the key out is a 400 before anything is looked up. null = take the pole off its segment.
        var segmentId = request.ReadSegmentId();

        var pole = await RequireAsync<Pole>(candidate => candidate.PoleId == poleId, "pole", ct);

        if (pole.RetiredAt is null)
            await RejectDuplicateRefAsync<Pole>(pole.CommuneId, request.ExternalRef, ct, pole.ExternalRef);

        // Through the query filter: a segment the caller cannot see is not there, so this is a 404.
        if (segmentId is not null)
        {
            await RequireAsync<RoadSegment>(segment => segment.SegmentId == segmentId, "road segment", ct);
        }

        await RequireFeederInCommuneAsync(request.FeederId, pole.CommuneId, ct);

        var feederSource = TopologyLink.ResolveOrThrow(
            pole.FeederId, pole.FeederSource, request.FeederId,
            TopologyLink.Read(request.FeederSource, FeederSourceField), FeederSourceField, "feeder_id");

        // GN-2: a pole that has a position keeps one — absent / null is a 400; a pole without one stays without unless a WKT arrives.
        var geometry = request.GeomWkt is null ? null : Read<Point>(request.GeomWkt);
        if (geometry is not null)
        {
            // D-4: a PUT that sends the stored position back is not a move, even when that pole already sits outside the
            // outline (an old row, or the outline was drawn after it): checking it would block editing its note, lamps, circuit.
            if (CommuneBoundary.Moved(pole.Geom, geometry))
            {
                await RequireInsideBoundaryAsync(pole.CommuneId, geometry, "geom_wkt", ct);
            }
        }
        else if (pole.Geom is not null)
        {
            throw new LuxMapException(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest,
                "geom_wkt is required for a pole that already has a position.",
                new Dictionary<string, object?> { ["field"] = "geom_wkt" });
        }

        var installDate = AssetRegisterInput.Date(request.InstallDate, pole.InstallDate);
        var managingUnit = AssetRegisterInput.Unit(request.ManagingUnit, pole.ManagingUnit);
        var (sent, note) = PoleNoteInput.Read(request.Note);
        // Check the final state, including omitted PUT fields, before changing the tracked pole.
        PolePhysicalInput.Apply(pole, request.IsOwned, request.Material, request.HeightM, request.CrossSectionSizeMm, request.CrossSectionShape);
        pole.InstallDate = installDate;
        pole.ManagingUnit = managingUnit;
        pole.ExternalRef = request.ExternalRef;
        pole.SegmentId = segmentId;
        TopologyLink.ApplyPoleFeeder(dbContext, pole, request.FeederId, feederSource);
        if (geometry is not null) pole.Geom = geometry;
        pole.NearSensitivePoi = request.NearSensitivePoi;
        pole.DataSource = request.DataSource!.Value;

        // Absent key = keep: a form that predates the note must not wipe it.
        if (sent)
        {
            pole.Note = note;
        }

        Touch(pole);

        await dbContext.SaveChangesAsync(ct);
    }

    /// <summary>Retires a pole, releases its fitting codes and retains every historical record.</summary>
    public async Task RetirePoleAsync(string poleId, CancellationToken ct)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        if (!await dbContext.Set<Pole>().AnyAsync(p => p.PoleId == poleId, ct)) throw NotFound("pole");
        await dbContext.Database.ExecuteSqlAsync($"SELECT 1 FROM pole WHERE pole_id = {poleId} FOR UPDATE", ct);
        var pole = await RequireAsync<Pole>(p => p.PoleId == poleId, "pole", ct);
        if (pole.RetiredAt is not null) return;

        var details = new Dictionary<string, object?>();
        foreach (var lookup in retirementBlockers)
        {
            var ids = await lookup.FindAsync(poleId, ct);
            details[lookup.DetailKey] = ids;
        }
        if (details.Values.Any(value => value is string[] { Length: > 0 }))
            throw new LuxMapException(ErrorCodes.PoleInUse, HttpStatusCode.Conflict,
                "Finish or cancel the pole's work orders, close its open faults and review pending citizen reports before retiring it.", details);

        var now = UtcMicrosecondClock.UtcNow();
        var removedDate = DateOnly.FromDateTime(now);
        var fixtures = await dbContext.Set<Fixture>().Where(f => f.PoleId == poleId).ToListAsync(ct);
        // Preserve the existing date invariant rather than failing with a database CHECK on an incorrectly future-dated fitting.
        if (fixtures.Any(f => f.RemovedDate == null && f.InstallDate > removedDate))
            throw new LuxMapException(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest,
                "Correct the fitting's future installation date before retiring the pole.");
        foreach (var fixture in fixtures)
        {
            // Every fitting this pole ever carried gives its code back; only the mounted one is taken down today.
            fixture.RemovedDate ??= removedDate;
            fixture.CodeReleased = true;
            Touch(fixture);
        }
        pole.RetiredAt = now;
        Touch(pole);
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Deletes a pole. The foreign keys decide whether it may go.
    /// </summary>
    /// <remarks>
    /// Real removal, for a row typed in by mistake: it was never a pole that stood and was taken down. A pole that did stand is
    /// retired instead (POLE-RETIRE), which keeps its history.
    /// <para>
    /// <b>The protection is RESTRICT, not a rule in code.</b> <c>fault</c> and <c>lux_reading</c>
    /// reference <c>pole</c> with it, so a pole carrying research data cannot be removed however the
    /// caller asks. Checking in code first would only be a second opinion that can drift from it.
    /// </para>
    /// <para>
    /// ⚠️ <b>It refuses one level deeper too.</b> <c>fixture</c> CASCADES from <c>pole</c>, so the
    /// delete removes the lamps — and a <c>fault</c> against one of those lamps makes that cascade hit
    /// <c>fk_fault_fixture_fixture_id</c>. PostgreSQL aborts the whole statement, so nothing is left
    /// half-deleted, but the pole itself looks unreferenced. That is why the refusal explains itself.
    /// </para>
    /// <para>
    /// <b>Its QR codes go with it</b> (POLE-DELETE-QR, <see cref="IPoleQrCodes"/>): a printed code is not data about the
    /// road, and before this every pole that had ever been given a code was undeletable. The codes are removed first, each
    /// with its audit event, under the pole lock issuing takes — read through the filter (404), lock, read again — so no
    /// code is issued between them. One transaction: a later refusal (a citizen sent a report through a code, a fault)
    /// rolls the codes back too.
    /// </para>
    /// <para>
    /// <b>So do its asset photos</b> (POLE-DELETE-PHOTOS): the rows go, hidden ones included, each with its audit event,
    /// in the same transaction; the bytes stay in the object store as orphans for BE-35's reconciliation.
    /// </para>
    /// </remarks>
    public async Task DeletePoleAsync(string poleId, CancellationToken ct)
    {
        const string refusal = "That pole still has records pointing at it, so it cannot be deleted. Retire it instead (PUT /assets/poles/{id}/retirement).";
        // Workbook imports own the encompassing transaction, including QR/photo cleanup.
        await using var transaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(ct) : null;
        var scoped = await dbContext.Set<Pole>().AsNoTracking()
            .Where(candidate => candidate.PoleId == poleId).Select(candidate => new { candidate.PoleId, candidate.CommuneId })
            .FirstOrDefaultAsync(ct);
        if (scoped is not null)
        {
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM pole WHERE pole_id = {scoped.PoleId} AND commune_id = {scoped.CommuneId} FOR UPDATE", ct);
        }

        var pole = await RequireAsync<Pole>(candidate => candidate.PoleId == poleId, "pole", ct);
        try
        {
            await qrCodes.RemoveAllAsync(pole.PoleId, ct);
            await assetPhotos.RemoveAllForPoleAsync(pole.PoleId, ct);
            dbContext.Set<Pole>().Remove(pole);
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException failure) when (IsForeignKeyViolation(failure))
        {
            throw InUse(failure, refusal);
        }

        if (transaction is not null) await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Deletes a road segment. The foreign keys decide whether it may go (BE-12).
    /// </summary>
    /// <remarks>
    /// Tables in more than one module hold a segment with RESTRICT, among them <c>pole.segment_id</c>
    /// and <c>electrical_cabinet.segment_id</c> here, <c>fault.segment_id</c> and <c>fault_cluster.segment_id</c> in Faults. So a segment that
    /// looks empty of poles can still be refused, and the constraint name in <c>details</c> is the
    /// only thing that says which one spoke.
    /// <para>
    /// No soft delete, for the reason the pole delete gives: a segment typed in by mistake was never
    /// a road that existed and was decommissioned, and a retirement flag would record something that
    /// did not happen while adding a filter every later query has to remember.
    /// </para>
    /// </remarks>
    public Task DeleteSegmentAsync(string segmentId, CancellationToken ct)
        => DeleteAsync<RoadSegment>(
            candidate => candidate.SegmentId == segmentId,
            "road segment",
            "That road segment still has poles, cabinets, faults or fault clusters pointing at it, so it cannot be deleted.",
            ct);

    /// <summary>
    /// Deletes a feeder. The foreign keys decide whether it may go (BE-12).
    /// </summary>
    /// <remarks>
    /// Only <c>pole.feeder_id</c> points here, and it is RESTRICT and NULLABLE — so a feeder that
    /// still has poles is refused rather than quietly unwiring them. Clearing the circuit is a
    /// decision somebody makes per pole through <c>PUT /assets/poles/{id}/feeder</c>, not a side
    /// effect of deleting the cabinet.
    /// </remarks>
    public Task DeleteFeederAsync(string feederId, CancellationToken ct)
        => DeleteAsync<Feeder>(
            candidate => candidate.FeederId == feederId,
            "feeder",
            "That feeder still has poles wired to it, so it cannot be deleted.",
            ct);

    /// <summary>Loads the row, removes it, and turns the database's refusal into a 409.</summary>
    /// <remarks>
    /// <b>Tracked, and through the query filter.</b> A row outside the caller's scope is simply not
    /// there, which is the 404 Contract section 7 asks for rather than a 403 that would confirm the id
    /// exists. Tracking also puts the deletion in front of <c>CommuneWriteGuard</c>, which checks
    /// <c>EntityState.Deleted</c> against <c>OriginalValues</c>.
    /// <para>
    /// ⚠️ <b>This is why <c>ExecuteDelete</c> is banned.</b> It would issue the DELETE straight to SQL,
    /// past the ChangeTracker the guard walks — the same hole on the write side that the query filter
    /// left on the read side. See <c>BannedSymbols.txt</c>.
    /// </para>
    /// </remarks>
    private async Task DeleteAsync<TEntity>(
        System.Linq.Expressions.Expression<Func<TEntity, bool>> predicate,
        string what,
        string refusal,
        CancellationToken ct)
        where TEntity : class
    {
        var entity = await RequireAsync(predicate, what, ct);

        dbContext.Set<TEntity>().Remove(entity);

        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException failure) when (IsForeignKeyViolation(failure))
        {
            throw InUse(failure, refusal);
        }
    }

    /// <summary>The 409 a delete refused by a foreign key answers, naming the constraint that said no.</summary>
    /// <remarks>
    /// Caught around SaveChanges, rather than from inside an interceptor. Throwing from within EF's pipeline would let
    /// EF wrap it in a DbUpdateException of its own and the BE-04 middleware would answer 500 — the trap
    /// CommuneWriteGuard documents at its own throw site. Nothing is queried after the failure: inside a transaction the
    /// statement already aborted it, and disposing it rolls back.
    /// </remarks>
    private LuxMapException InUse(DbUpdateException failure, string refusal)
    {
        dbContext.ChangeTracker.Clear();
        return new LuxMapException(
            ErrorCodes.AssetInUse,
            HttpStatusCode.Conflict,
            refusal,
            DescribeRefusal((PostgresException)failure.InnerException!));
    }

    /// <summary>
    /// Sets or clears which feeder a pole hangs off. <c>null</c> clears it.
    /// </summary>
    /// <remarks>
    /// A narrow PUT with one field, the shape <c>PUT /fixtures/{id}/removal</c> already established:
    /// one endpoint, one intent, and no way to change anything else by accident.
    /// <para>
    /// <b><c>null</c> is a value here, not a missing one.</b> A <c>solar_all_in_one</c> pole sits on no
    /// circuit at all, so "this pole has no feeder" is a fact worth recording rather than an absence.
    /// Telling the two apart is the caller's side of the contract — see <c>SetPoleFeederRequest</c>.
    /// </para>
    /// <para>
    /// ⚠️ <b>The feeder must be in the pole's own commune, and the write guard cannot enforce that.</b>
    /// <c>CommuneWriteGuard</c> reads the <c>commune_id</c> OF THE ROW BEING WRITTEN; the pole's own
    /// commune is in scope, so the write passes however foreign the feeder is. A caller holding two
    /// communes could otherwise wire a pole in one to a circuit in the other. The check below is the
    /// only thing standing there.
    /// </para>
    /// </remarks>
    public async Task SetPoleFeederAsync(string poleId, string? feederId, TopologyLink.Label feederSource, CancellationToken ct)
    {
        var pole = await RequireAsync<Pole>(candidate => candidate.PoleId == poleId, "pole", ct);

        await RequireFeederInCommuneAsync(feederId, pole.CommuneId, ct);

        var source = TopologyLink.ResolveOrThrow(
            pole.FeederId, pole.FeederSource, feederId, feederSource, FeederSourceField, "feeder_id");
        TopologyLink.ApplyPoleFeeder(dbContext, pole, feederId, source);
        Touch(pole);
        await dbContext.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Sets or clears the free-text note on a pole (POLE-NOTE). Out of the caller's commune it is a 404, like
    /// every other pole write.
    /// </summary>
    /// <remarks>
    /// A changed note stamps the pole's <c>updated_by</c> / <c>updated_at</c> like any other edit — a note is
    /// part of what a client caches about the pole, and offline sync (BE-43) picks changed rows by that
    /// column. Sending the note it already has changes nothing.
    /// <para>
    /// <paramref name="expected"/> (BE-43 D-8, offline <c>pole_note</c>): the note the caller last saw. When the
    /// pole's note differs, nothing is written and the answer is 409 <c>NOTE_CHANGED</c> — the server's note wins.
    /// Compared by TEXT, not by time: <c>updated_at</c> moves on any edit of the pole, so a moved pole would
    /// otherwise look like a changed note. The row is locked for the compare so two writers cannot interleave.
    /// </para>
    /// </remarks>
    public async Task<PoleNoteResponse> SetPoleNoteAsync(string poleId, string? note, CancellationToken ct, ExpectedNote? expected = null)
    {
        await using var transaction = expected is null ? null : await dbContext.Database.BeginTransactionAsync(ct);
        if (expected is not null)
        {
            // Lock first, read after: the read below still goes through the commune filter, so a pole out of
            // scope is a 404 whether or not this matched a row.
            await dbContext.Database.ExecuteSqlRawAsync("SELECT 1 FROM pole WHERE pole_id = {0} FOR UPDATE", [poleId], ct);
        }

        var pole = await RequireAsync<Pole>(candidate => candidate.PoleId == poleId, "pole", ct);
        if (expected is not null && expected.Text != pole.Note)
        {
            throw new LuxMapException(ErrorCodes.NoteChanged, HttpStatusCode.Conflict,
                "The pole's note changed after the version you edited; it was not overwritten.",
                new Dictionary<string, object?> { ["pole_id"] = pole.PoleId, ["note"] = pole.Note });
        }

        note = PoleNoteInput.Normalize(note);
        pole.Note = note;
        Touch(pole);
        await dbContext.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        var name = await dbContext.Set<AppUser>().Where(user => user.UserId == pole.UpdatedBy).Select(user => user.FullName).FirstOrDefaultAsync(ct);
        return new PoleNoteResponse(pole.PoleId, pole.Note, pole.UpdatedAt, pole.UpdatedBy, name);
    }

    /// <summary>
    /// Moves a pole to where it really stands (POLE-LOCATION) — a field engineer on site, or a manager dragging it on the map.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The rule — no cap on the move, only the pole's own survey corridor — is <see cref="PoleRelocation"/>, shared with verifying a
    /// <c>pole_gps_update</c> order (WO-POLE-GPS PG-12). A drop onto another road is refused; moving a pole to another segment is the
    /// full edit (<see cref="ManageAssets"/>).
    /// </para>
    /// <para>
    /// Read through the commune filter first — out of scope is a 404 before any lock — then lock the row, so the audit's
    /// before-position is the one this move replaced and not one a concurrent move already overwrote.
    /// </para>
    /// </remarks>
    public async Task<PoleLocationResponse> SetPoleLocationAsync(string poleId, SetPoleLocationRequest request, CancellationToken ct)
    {
        if (request.Lat is not { } lat || request.Lng is not { } lng || !Finite(lat, 90) || !Finite(lng, 180))
        {
            throw new LuxMapException(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest,
                "lat (within ±90) and lng (within ±180) are both required, and finite.",
                new Dictionary<string, object?> { ["field"] = "location" });
        }

        if (!await dbContext.Set<Pole>().AnyAsync(candidate => candidate.PoleId == poleId, ct))
        {
            throw new LuxMapException(ErrorCodes.AssetNotFound, HttpStatusCode.NotFound,
                "That pole does not exist, or it is outside your permitted commune scope.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        await dbContext.Database.ExecuteSqlRawAsync("SELECT 1 FROM pole WHERE pole_id = {0} FOR UPDATE", [poleId], ct);
        var pole = await RequireAsync<Pole>(candidate => candidate.PoleId == poleId, "pole", ct);
        var measured = await relocation.MeasureAsync(pole, lat, lng, ct);
        if (relocation.IsOffSegment(measured))
        {
            var distance = measured.SegmentDistanceM!.Value;
            throw new LuxMapException(ErrorCodes.PoleOffSegment, HttpStatusCode.Conflict,
                $"That position is {distance:0.#} m from the pole's road segment; a survey only sees poles within "
                + $"{relocation.CorridorM:0.#} m of it. To put the pole on another segment, edit the pole.",
                new Dictionary<string, object?>
                {
                    ["pole_id"] = pole.PoleId, ["segment_id"] = pole.SegmentId,
                    ["distance_m"] = Math.Round(distance, 1), ["corridor_m"] = relocation.CorridorM,
                });
        }

        // COMMUNE-BOUNDARY-GUARD D-3: the corridor is the more specific complaint, so it wins the 409 above; only a move
        // that is still on the road can be refused for leaving the commune.
        await relocation.RequireInsideBoundaryAsync([measured], "location", ct);

        var moved = relocation.Stage(measured, workOrderId: null) ? measured.MovedM : 0;

        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        var name = await dbContext.Set<AppUser>().Where(user => user.UserId == pole.UpdatedBy).Select(user => user.FullName).FirstOrDefaultAsync(ct);
        return new PoleLocationResponse(pole.PoleId, lat, lng, moved is { } by ? Math.Round(by, 2) : null, pole.UpdatedAt, pole.UpdatedBy, name);
    }

    private static bool Finite(double value, double limit) => double.IsFinite(value) && Math.Abs(value) <= limit;

    /// <summary>The point must sit inside its own commune's outline (COMMUNE-BOUNDARY-GUARD D-1/D-2); a missing outline refuses.</summary>
    private async Task RequireInsideBoundaryAsync(string communeId, Point point, string field, CancellationToken ct)
    {
        var outline = await CommuneBoundaryGuard.ReadAsync(dbContext, communeId, ct)
            ?? throw new LuxMapException(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest,
                "That commune does not exist.",
                new Dictionary<string, object?> { ["commune_id"] = communeId });

        var verdict = CommuneBoundary.Verdict(outline.Boundary, point);
        if (verdict != BoundaryVerdict.Inside)
        {
            throw CommuneBoundaryGuard.Refused(outline, verdict, field);
        }
    }

    private void Touch(IUpdateStamped asset) => AssetStamp.Touch(dbContext, asset, actor);

    /// <summary>Replace only visible membership; all validation and locks precede changes to poles.</summary>
    private async Task ReplaceSegmentPolesAsync(RoadSegment segment, IReadOnlyList<string> ids, CancellationToken ct)
    {
        var creating = dbContext.Entry(segment).State == EntityState.Added;
        var requested = ids.ToArray();
        var visible = await dbContext.Set<Pole>().Where(pole => requested.Contains(pole.PoleId))
            .Select(pole => pole.PoleId).ToListAsync(ct);
        RequireAll(visible);

        var current = creating ? [] : await dbContext.Set<Pole>()
            .Where(pole => pole.SegmentId == segment.SegmentId).Select(pole => pole.PoleId).ToListAsync(ct);
        var locked = visible.Concat(current).Distinct(StringComparer.Ordinal).ToArray();
        if (locked.Length == 0) return;

        await dbContext.Database.ExecuteSqlRawAsync(
            "SELECT 1 FROM pole WHERE pole_id = ANY({0}) ORDER BY pole_id FOR UPDATE", [locked], ct);
        // The first read projected ids only: EF cannot return a stale tracked pole after waiting for a lock.
        var poles = await dbContext.Set<Pole>().Where(pole => locked.Contains(pole.PoleId)).ToListAsync(ct);
        RequireAll(poles.Select(pole => pole.PoleId));
        var wanted = requested.ToHashSet(StringComparer.Ordinal);
        foreach (var pole in poles.Where(pole => wanted.Contains(pole.PoleId)))
        {
            if (!creating && pole.SegmentId == segment.SegmentId) continue;
            if (pole.SegmentId is not null)
                throw new LuxMapException(ErrorCodes.AssetInUse, HttpStatusCode.Conflict,
                    "That pole already belongs to another road segment.",
                    new Dictionary<string, object?> { ["pole_id"] = pole.PoleId, ["segment_id"] = pole.SegmentId });
            if (pole.CommuneId != segment.CommuneId && segment.RoadClass != RoadClass.InterCommune)
                throw new LuxMapException(ErrorCodes.CrossCommuneReference, HttpStatusCode.Conflict,
                    "That pole belongs to a different commune than the road segment.",
                    new Dictionary<string, object?>
                    {
                        ["pole_commune_id"] = pole.CommuneId, ["segment_commune_id"] = segment.CommuneId,
                    });
        }

        var changed = new List<Pole>();
        foreach (var pole in poles)
        {
            if (wanted.Contains(pole.PoleId))
            {
                if (!creating && pole.SegmentId == segment.SegmentId) continue;
                // Navigation propagates the DB-generated segment id during the single SaveChanges on POST.
                pole.Segment = segment;
                changed.Add(pole);
            }
            else if (!creating && pole.SegmentId == segment.SegmentId)
            {
                pole.Segment = null;
                pole.SegmentId = null;
                changed.Add(pole);
            }
        }
        dbContext.ChangeTracker.DetectChanges();
        foreach (var pole in changed) Touch(pole);

        void RequireAll(IEnumerable<string> found)
        {
            var foundSet = found.ToHashSet(StringComparer.Ordinal);
            var missing = ids.FirstOrDefault(id => !foundSet.Contains(id));
            if (missing is not null) throw new LuxMapException(ErrorCodes.AssetNotFound, HttpStatusCode.NotFound,
                $"That pole {missing} does not exist, or it is outside your permitted commune scope.",
                new Dictionary<string, object?> { ["pole_id"] = missing });
        }
    }

    private const string FeederSourceField = "feeder_source";

    private const string CabinetSourceField = "cabinet_source";

    /// <summary>
    /// Corrects a fitting in service that was typed in wrong (FIXTURE-EDIT). Same pole, same ID, same baseline anchor —
    /// which is exactly why it is for corrections only: a fitting that was physically replaced, or whose lamp count
    /// really changed, is retired and recorded anew so the old baseline stops applying (LMC-4, OF-4).
    /// </summary>
    /// <remarks>
    /// A retired fitting is history and is not rewritten (400, the same answer as retiring it twice). Out of the
    /// caller's commune it is a 404 through the query filter. A save that changes nothing leaves <c>updated_by</c> alone.
    /// </remarks>
    public async Task UpdateFixtureAsync(string fixtureId, UpdateFixtureRequest request, CancellationToken ct)
    {
        // First, so a note that is not text is a 400 before anything is looked up.
        var (noteSent, note) = PoleNoteInput.Read(request.Note);

        var fixture = await RequireAsync<Fixture>(candidate => candidate.FixtureId == fixtureId, "fixture", ct);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        await FixtureInput.LockAsync(dbContext, fixture, ct);

        if (fixture.RemovedDate is { } removed)
        {
            throw new LuxMapException(
                ErrorCodes.ValidationFailed,
                HttpStatusCode.BadRequest,
                "That fitting is retired; its record is part of the equipment history and is not edited.",
                new Dictionary<string, object?> { ["removed_date"] = removed.ToString("yyyy-MM-dd") });
        }

        if (request.LampCodeSpecified)
            await FixtureInput.RequireLampCodeAsync(dbContext, fixture.CommuneId, request.LampCode, fixture.PoleId, fixtureId, ct);
        if (request.ManufacturerSpecified) fixture.Manufacturer = FixtureInput.Text(request.Manufacturer, 128, "manufacturer");
        if (request.LampModelSpecified) fixture.LampModel = FixtureInput.Text(request.LampModel, 128, "lamp_model");
        if (request.LampCodeSpecified) fixture.LampCode = FixtureInput.Text(request.LampCode, 64, "lamp_code");
        fixture.FixtureType = request.FixtureType!.Value;
        fixture.PowerSource = request.PowerSource!.Value;
        fixture.LampWatt = request.LampWatt!.Value;
        fixture.LampCount = request.LampCount!.Value;
        fixture.InstallDate = request.InstallDate!.Value;
        fixture.WarrantyExpiry = request.WarrantyExpiry;
        if (request.RatedLifetimeHoursSpecified) fixture.RatedLifetimeHours = request.RatedLifetimeHours;
        if (noteSent)
        {
            fixture.Note = note;
        }

        Touch(fixture);
        try { await dbContext.SaveChangesAsync(ct); }
        catch (DbUpdateException failure) when (FixtureInput.IsLampCodeCollision(failure))
        {
            dbContext.ChangeTracker.Clear();
            throw FixtureInput.LampCodeTaken([fixture.PoleId]);
        }
        await transaction.CommitAsync(ct);
    }

    /// <summary>Retires a lamp. The row stays: the pole's equipment history is the point of the table.</summary>
    /// <remarks>
    /// Once only, and never before the lamp was installed (BE-REVIEW-02, Q-4). A second retirement
    /// would silently rewrite a date that is part of the equipment history; the database CHECK
    /// <c>ck_fixture_removed_after_install</c> stands behind the ordering rule for every other writer.
    /// </remarks>
    public async Task RetireFixtureAsync(string fixtureId, DateOnly removedDate, CancellationToken ct)
    {
        var fixture = await RequireAsync<Fixture>(candidate => candidate.FixtureId == fixtureId, "fixture", ct);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        await FixtureInput.LockAsync(dbContext, fixture, ct);

        if (fixture.RemovedDate is { } already)
        {
            throw new LuxMapException(
                ErrorCodes.ValidationFailed,
                HttpStatusCode.BadRequest,
                "That lamp is already retired; its removed_date is part of the equipment history and is not rewritten.",
                new Dictionary<string, object?> { ["removed_date"] = already.ToString("yyyy-MM-dd") });
        }

        RequireRemovedAfterInstall(removedDate, fixture.InstallDate);

        fixture.RemovedDate = removedDate;
        Touch(fixture);
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // ── BE-13 topology ────────────────────────────────────────────────────────────────────────
    //
    // ⚠️ PROVISIONAL — the Contract specifies no topology endpoint. Proposed in
    // docs/review/BE-13-topology-shape.md, registered as drift 46, not stable until the next FW.

    /// <summary>Every pole hanging off one circuit. The query CV-15 clusters along.</summary>
    /// <remarks>
    /// The feeder is READ FIRST, and that is not a redundant round trip. It is what makes a feeder
    /// outside the caller's commune answer <b>404</b> rather than an empty page: the query filter
    /// makes the row not exist for them, and Contract section 7 wants absence, not 403. Returning an
    /// empty list instead would turn the endpoint into a probe for whether a given feeder id exists
    /// in some other commune — the same reasoning decision A settled for <c>GET /faults?pole_id=</c>.
    /// </remarks>
    public async Task<PagedResult<TopologyPole>> ListPolesOnFeederAsync(
        string feederId, PageRequest page, CancellationToken ct)
    {
        await RequireAsync<Feeder>(feeder => feeder.FeederId == feederId, "feeder", ct);

        return await TopologyPageAsync(pole => pole.FeederId == feederId, page, ct);
    }

    /// <summary>Every pole on one road segment.</summary>
    /// <remarks>
    /// ⚠️ These poles need NOT all be in the segment's own commune. <c>road_class =
    /// inter_commune</c> means the road runs between communes, so a pole belonging to a neighbour is
    /// correct data (BE-REVIEW-02, constraint 1). The caller still only sees what their own scope
    /// permits, because the query filter applies to <c>pole</c> independently of the segment.
    /// </remarks>
    public async Task<PagedResult<TopologyPole>> ListPolesOnSegmentAsync(
        string segmentId, PageRequest page, CancellationToken ct)
    {
        await RequireAsync<RoadSegment>(segment => segment.SegmentId == segmentId, "road segment", ct);

        return await TopologyPageAsync(pole => pole.SegmentId == segmentId, page, ct);
    }

    /// <summary>Poles on no circuit — what CV-05 still has to place.</summary>
    /// <remarks>
    /// ⚠️ This listing used to carry <c>power_source</c> so the caller could separate "solar, so it
    /// has no circuit" from "nobody has assigned it yet". Solar lighting left the project scope on
    /// 22/09/2026, so there is no longer a pole that legitimately has none — every row here is work
    /// still to do, and the field was removed rather than left returning one constant.
    /// </remarks>
    public Task<PagedResult<TopologyPole>> ListPolesWithoutFeederAsync(
        IReadOnlyList<string>? communes, PageRequest page, CancellationToken ct)
    {
        var scoped = communes is null
            ? (System.Linq.Expressions.Expression<Func<Pole, bool>>)(pole => pole.FeederId == null)
            : pole => pole.FeederId == null && communes.Contains(pole.CommuneId);

        return TopologyPageAsync(scoped, page, ct);
    }

    /// <summary>The one query body the three topology listings share.</summary>
    /// <remarks>
    /// <para>
    /// Projected in ONE query rather than loading poles and then reading anything per row: the N+1
    /// that BE-REVIEW-02 finding F-03 already had to remove once.
    /// </para>
    /// </remarks>
    private async Task<PagedResult<TopologyPole>> TopologyPageAsync(
        System.Linq.Expressions.Expression<Func<Pole, bool>> predicate,
        PageRequest page,
        CancellationToken ct)
    {
        var query = dbContext.Set<Pole>().AsNoTracking().Where(p => p.RetiredAt == null).Where(predicate);

        var total = await query.CountAsync(ct);
        var items = await query
            // created_at is the published order (Contract section 0.3), but it TIES for a whole
            // batch: PostgreSQL now() is transaction-start time, so all 103 mock poles share one
            // value and the tiebreaker is what actually orders them. Length first, then text — the
            // id width is a MINIMUM, so plain text sorts POLE-10000 between POLE-1000 and
            // POLE-9999. Sorting shorter ids first restores numeric order for one prefix.
            .OrderBy(pole => pole.CreatedAt)
            .ThenBy(pole => pole.PoleId.Length)
            .ThenBy(pole => pole.PoleId)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .Select(pole => new TopologyPole
            {
                PoleId = pole.PoleId,
                SegmentId = pole.SegmentId,
                FeederId = pole.FeederId,
                FeederSource = pole.FeederSource,
                // EPSG:4326 straight off the column. 3405 never leaves the SQL tree (BE-10, rule 3).
                // null for a pole without a position yet (POLE-GEOM-NULL G-3).
                Lat = pole.Geom == null ? (double?)null : pole.Geom.Y,
                Lng = pole.Geom == null ? (double?)null : pole.Geom.X,
            })
            .ToListAsync(ct);

        return PagedResult<TopologyPole>.From(page, total, items);
    }

    /// <summary>
    /// The one paginated list body all three asset types share.
    /// </summary>
    /// <remarks>
    /// Generic over the PROJECTION as well as the entity since BE-12b, so that the ordering rule
    /// below stays written down exactly once. It is a rule with a sharp edge and three call sites;
    /// three copies of it would be three chances to get it wrong.
    /// </remarks>
    private async Task<PagedResult<TItem>> ListAsync<TEntity, TItem>(
        IReadOnlyList<string>? communes,
        PageRequest page,
        System.Linq.Expressions.Expression<Func<TEntity, string>> id,
        System.Linq.Expressions.Expression<Func<TEntity, TItem>> projection,
        System.Linq.Expressions.Expression<Func<TEntity, bool>>? filter,
        CancellationToken ct)
        where TEntity : class, ICommuneScoped
    {
        var query = dbContext.Set<TEntity>().AsNoTracking();

        if (communes is not null)
        {
            query = query.Where(entity => communes.Contains(entity.CommuneId));
        }

        // Before the count and the page: `total` is the size of the filtered set.
        if (filter is not null)
        {
            query = query.Where(filter);
        }

        // The id's LENGTH, as an expression over the same parameter, so the tiebreaker below can
        // put shorter ids first without this method having to know which property it was handed.
        var idLength = System.Linq.Expressions.Expression.Lambda<Func<TEntity, int>>(
            System.Linq.Expressions.Expression.Property(id.Body, nameof(string.Length)),
            id.Parameters);

        var total = await query.CountAsync(ct);
        var items = await query
            // created_at is the stable published order (Contract section 0.3), reached by name
            // because the three asset types share the column but no common base type.
            //
            // ⚠️ It TIES for a whole batch — PostgreSQL now() is transaction-start time, so every
            // row of one import shares a value and the tiebreaker is what really orders them. The
            // display id alone will not do: its width is a MINIMUM, so as text POLE-10000 sorts
            // between POLE-1000 and POLE-9999. Length first restores numeric order for one prefix.
            .OrderBy(entity => EF.Property<DateTime>(entity, "CreatedAt"))
            .ThenBy(idLength)
            .ThenBy(id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .Select(projection)
            .ToListAsync(ct);

        return PagedResult<TItem>.From(page, total, items);
    }

    // ── BE-12b projections ────────────────────────────────────────────────────────────────────
    //
    // Held as expressions rather than methods so EF translates them into SQL, and shared between the
    // list and the detail read so one asset cannot describe itself two ways.

    /// <remarks>
    /// The active lamp is a correlated sub-query, not an Include: one row per pole either way, and
    /// a join would multiply the pole across its retired lamps before being collapsed again.
    /// <para>
    /// An instance member, not static, because the last editor's name is a sub-query on this context.
    /// </para>
    /// </remarks>
    /// <summary>
    /// BE-31: the status is worked out here, after the query, through <see cref="WarrantyWindow.Classify"/> — the one
    /// definition — rather than as a second copy of the rule inside the SQL projection. Every pole read goes through it.
    /// </summary>
    private static PoleListItem WithWarranty(PoleListItem item, WarrantyWindow window)
    {
        var lamps = item.ActiveFixtures
            .Select(lamp => lamp with { WarrantyStatus = window.Classify(lamp.WarrantyExpiry) })
            .ToArray();
        return item with { ActiveFixtures = lamps, ActiveFixture = lamps.FirstOrDefault() };
    }

    private System.Linq.Expressions.Expression<Func<Pole, PoleListItem>> PoleRow =>
        pole => new PoleListItem
        {
            PoleId = pole.PoleId,
            InstallDate = pole.InstallDate,
            ManagingUnit = pole.ManagingUnit,
            IsOwned = pole.IsOwned,
            Material = pole.Material,
            HeightM = pole.HeightM,
            CrossSectionSizeMm = pole.CrossSectionSizeMm,
            CrossSectionShape = pole.CrossSectionShape,

            ExternalRef = pole.ExternalRef,
            SegmentId = pole.SegmentId,
            FeederId = pole.FeederId,
            FeederSource = pole.FeederSource,

            // Through the feeder, as correlated sub-queries — both keys carry commune_id (O-7, CAB-2), so the filter never hides
            // the cabinet of a pole the caller can see.
            CabinetId = dbContext.Set<Feeder>().Where(feeder => feeder.FeederId == pole.FeederId).Select(feeder => feeder.CabinetId).FirstOrDefault(),
            CabinetName = dbContext.Set<Feeder>().Where(feeder => feeder.FeederId == pole.FeederId)
                .Join(dbContext.Set<ElectricalCabinet>(), feeder => feeder.CabinetId, cabinet => cabinet.CabinetId, (feeder, cabinet) => cabinet.CabinetName)
                .FirstOrDefault(),
            CabinetSource = dbContext.Set<Feeder>().Where(feeder => feeder.FeederId == pole.FeederId).Select(feeder => feeder.CabinetSource).FirstOrDefault(),
            CommuneId = pole.CommuneId,

            // administrative_unit is the scope anchor and never filtered; the asset's own commune_id is a real foreign key, so the
            // name is always there.
            CommuneName = dbContext.Set<AdministrativeUnit>().Where(unit => unit.CommuneId == pole.CommuneId).Select(unit => unit.Name).FirstOrDefault()!,
            DataSource = pole.DataSource,
            NearSensitivePoi = pole.NearSensitivePoi,
            Location = pole.Geom == null ? null : new AssetLocation { Lat = pole.Geom.Y, Lng = pole.Geom.X },
            ActiveFixtures = pole.Fixtures
                .Where(lamp => lamp.RemovedDate == null)
                .OrderBy(lamp => lamp.Slot)
                .Select(lamp => new ActiveFixture
                {
                    FixtureId = lamp.FixtureId,
                    LampCode = lamp.LampCode,
                    LampModel = lamp.LampModel,
                    Manufacturer = lamp.Manufacturer,
                    FixtureType = lamp.FixtureType,
                    PowerSource = lamp.PowerSource,
                    LampWatt = lamp.LampWatt,
                    LampCount = lamp.LampCount,
                    InstallDate = lamp.InstallDate,
                    WarrantyExpiry = lamp.WarrantyExpiry,
                    RatedLifetimeHours = lamp.RatedLifetimeHours,
                    TotalOnHours = lamp.TotalOnSeconds / 3600d,
                    RuntimeTrackedFrom = lamp.RuntimeTrackedFrom,
                    RuntimeUpdatedAt = lamp.RuntimeUpdatedAt,
                    DataSource = lamp.DataSource,
                    Note = lamp.Note,
                })
                .ToList(),
            Note = pole.Note,
            UpdatedAt = pole.UpdatedAt,
            UpdatedBy = pole.UpdatedBy,
            UpdatedByName = dbContext.Set<AppUser>().Where(user => user.UserId == pole.UpdatedBy).Select(user => user.FullName).FirstOrDefault(),
        };

    private System.Linq.Expressions.Expression<Func<RoadSegment, SegmentListItem>> SegmentRow =>
        segment => new SegmentListItem
        {
            SegmentId = segment.SegmentId,
            ExternalRef = segment.ExternalRef,
            SegmentName = segment.SegmentName,
            RoadClass = segment.RoadClass,
            LengthM = segment.LengthM,
            CommuneId = segment.CommuneId,
            CommuneName = dbContext.Set<AdministrativeUnit>().Where(unit => unit.CommuneId == segment.CommuneId).Select(unit => unit.Name).FirstOrDefault()!,
            DataSource = segment.DataSource,

            // ⚠️ Counted through the query filter, so it is the number of poles THIS CALLER can see.
            // On an inter_commune road that is not the whole road, and it must not be: reporting a
            // count the caller cannot then list would be a way to probe another commune's data.
            PoleCount = dbContext.Set<Pole>().Where(p => p.RetiredAt == null).Count(pole => pole.SegmentId == segment.SegmentId),
            HasGeometry = segment.Geom != null,
            UpdatedAt = segment.UpdatedAt,
            UpdatedBy = segment.UpdatedBy,
            UpdatedByName = dbContext.Set<AppUser>().Where(user => user.UserId == segment.UpdatedBy).Select(user => user.FullName).FirstOrDefault(),
        };

    private System.Linq.Expressions.Expression<Func<Feeder, FeederListItem>> FeederRow =>
        feeder => new FeederListItem
        {
            FeederId = feeder.FeederId,
            ExternalRef = feeder.ExternalRef,
            FeederName = feeder.FeederName,
            CommuneId = feeder.CommuneId,
            CommuneName = dbContext.Set<AdministrativeUnit>().Where(unit => unit.CommuneId == feeder.CommuneId).Select(unit => unit.Name).FirstOrDefault()!,
            HasGeometry = feeder.Geom != null,
            PoleCount = dbContext.Set<Pole>().Where(p => p.RetiredAt == null).Count(pole => pole.FeederId == feeder.FeederId),

            // Same commune as the feeder (composite key), so the query filter never hides it from a caller who
            // can see the feeder.
            Cabinet = dbContext.Set<ElectricalCabinet>()
                .Where(cabinet => cabinet.CabinetId == feeder.CabinetId)
                .Select(cabinet => new FeederCabinet
                {
                    CabinetId = cabinet.CabinetId,
                    CabinetName = cabinet.CabinetName,
                    Location = new AssetLocation { Lat = cabinet.Geom.Y, Lng = cabinet.Geom.X },

                    // Never null here: ck_feeder_cabinet_source_matches_cabinet ties it to cabinet_id.
                    CabinetSource = feeder.CabinetSource ?? TopologySource.Inferred,
                })
                .FirstOrDefault(),
            UpdatedAt = feeder.UpdatedAt,
            UpdatedBy = feeder.UpdatedBy,
            UpdatedByName = dbContext.Set<AppUser>().Where(user => user.UserId == feeder.UpdatedBy).Select(user => user.FullName).FirstOrDefault(),
        };

    /// <remarks>
    /// <c>iot_node_ids</c> is left empty here and filled by the caller from <see cref="ICabinetDeviceLookup"/>:
    /// <c>iot_node</c> belongs to IOT, which this module does not reference.
    /// </remarks>
    private System.Linq.Expressions.Expression<Func<ElectricalCabinet, CabinetListItem>> CabinetRow =>
        cabinet => new CabinetListItem
        {
            CabinetId = cabinet.CabinetId,
            RetiredAt = cabinet.RetiredAt,
            InstallDate = cabinet.InstallDate,
            ManagingUnit = cabinet.ManagingUnit,
            RatedCapacityKva = cabinet.RatedCapacityKva,
            MaintenanceIntervalMonths = cabinet.MaintenanceIntervalMonths,
            ExternalRef = cabinet.ExternalRef,
            WarrantyExpiry = cabinet.WarrantyExpiry,
            CabinetName = cabinet.CabinetName,
            CommuneId = cabinet.CommuneId,
            CommuneName = dbContext.Set<AdministrativeUnit>().Where(unit => unit.CommuneId == cabinet.CommuneId).Select(unit => unit.Name).FirstOrDefault()!,
            SegmentId = cabinet.SegmentId,
            SegmentName = dbContext.Set<RoadSegment>().Where(segment => segment.SegmentId == cabinet.SegmentId).Select(segment => segment.SegmentName).FirstOrDefault(),
            DataSource = cabinet.DataSource,
            Location = new AssetLocation { Lat = cabinet.Geom.Y, Lng = cabinet.Geom.X },

            // ⚠️ Through the query filter — the feeders THIS caller can see — and in id order, never the bare id
            // (created_at, length, id: CLAUDE.md, Quy ước API).
            FeederIds = dbContext.Set<Feeder>()
                .Where(feeder => feeder.CabinetId == cabinet.CabinetId)
                .OrderBy(feeder => feeder.CreatedAt)
                .ThenBy(feeder => feeder.FeederId.Length)
                .ThenBy(feeder => feeder.FeederId)
                .Select(feeder => feeder.FeederId)
                .ToList(),
            IotNodeIds = Array.Empty<string>(),
            UpdatedAt = cabinet.UpdatedAt,
            UpdatedBy = cabinet.UpdatedBy,
            UpdatedByName = dbContext.Set<AppUser>().Where(user => user.UserId == cabinet.UpdatedBy).Select(user => user.FullName).FirstOrDefault(),
        };

    /// <summary>Geometry as WKT for a detail read.</summary>
    /// <remarks>
    /// EPSG:4326, straight off the column. <c>WKTWriter</c> emits no SRID and none is wanted: every
    /// coordinate this API returns is 4326 (Contract section 1.5), and 3405 never leaves the SQL
    /// tree (BE-10, rule 3). The string is the shape a <c>PUT</c> body takes back, so an editor can
    /// round-trip a geometry it did not mean to change.
    /// </remarks>
    private static string Wkt(Geometry geometry) => new WKTWriter().Write(geometry);

    private static LuxMapException NotFound(string what)
        => new(
            ErrorCodes.AssetNotFound,
            HttpStatusCode.NotFound,
            $"That {what} does not exist, or it is outside your permitted commune scope.");

    /// <summary>The commune must exist AND be inside the caller's scope, or this is a 403.</summary>
    private async Task<string> CheckedCommuneAsync(string communeId, CancellationToken ct)
    {
        // Narrow is the entry-point check Contract section 7 asks for: it answers 403 naming the
        // rejected commune, where the query filter would only ever produce a silent empty result.
        CommuneFilter.Narrow(scopeAccessor.Scope, [communeId]);

        var exists = await dbContext.Set<AdministrativeUnit>().AsNoTracking()
            .AnyAsync(unit => unit.CommuneId == communeId, ct);

        return exists
            ? communeId
            : throw new LuxMapException(
                ErrorCodes.ValidationFailed,
                HttpStatusCode.BadRequest,
                "That commune does not exist.",
                new Dictionary<string, object?> { ["commune_id"] = communeId });
    }

    /// <param name="currentRef">
    /// What the row being updated already holds, so keeping the code unchanged does not collide with
    /// the row's own entry. <c>null</c> on the create path, where there is no row yet.
    /// </param>
    private async Task RejectDuplicateRefAsync<TEntity>(
        string communeId, string? externalRef, CancellationToken ct, string? currentRef = null)
        where TEntity : class, ICommuneScoped, IExternallyReferenced
    {
        if (externalRef is null || string.Equals(externalRef, currentRef, StringComparison.Ordinal))
        {
            return;
        }

        var taken = await dbContext.Set<TEntity>().AsNoTracking().HoldingTheirCode()
            .AnyAsync(entity => entity.CommuneId == communeId && entity.ExternalRef == externalRef, ct);

        if (taken)
        {
            throw new LuxMapException(
                ErrorCodes.ExternalRefTaken,
                HttpStatusCode.Conflict,
                "That inventory code is already used in this commune.",
                new Dictionary<string, object?> { ["external_ref"] = externalRef, ["commune_id"] = communeId });
        }
    }

    /// <summary>
    /// The feeder exists, the caller can see it, and it is in <paramref name="communeId"/>.
    /// </summary>
    /// <remarks>
    /// <c>null</c> passes: a <c>solar_all_in_one</c> pole is on no circuit at all, which is a fact
    /// rather than a missing value.
    /// <para>
    /// ⚠️ <b><c>CommuneWriteGuard</c> cannot do this one.</b> The guard reads the <c>commune_id</c> OF
    /// THE ROW BEING WRITTEN — the pole's own commune, which is in scope — so the write passes however
    /// foreign the feeder is. A caller holding two communes could otherwise wire a pole in one to a
    /// circuit in the other, and nothing downstream would notice.
    /// </para>
    /// <para>
    /// Shared by <see cref="CreatePoleAsync"/> and <see cref="SetPoleFeederAsync"/> deliberately. The
    /// check lived only on the PUT at first and the POST had the hole open; one function called from
    /// both is what stops the two paths from disagreeing again.
    /// </para>
    /// <para>
    /// <b>O-7 put a composite foreign key on <c>(feeder_id, commune_id)</c> underneath this, so a
    /// write path that forgets to call it no longer reopens the hole</b> — see
    /// <c>PoleConfiguration</c>. This check is still the one that ANSWERS: it names both communes in
    /// a 409 <c>CROSS_COMMUNE_REFERENCE</c>, where the constraint alone would surface as a bare
    /// <c>DbUpdateException</c> and a 500. Same two-layer shape as <c>CommuneFilter.Narrow</c> over
    /// <c>CommuneWriteGuard</c>: the readable refusal in front, the one that cannot be forgotten
    /// behind.
    /// </para>
    /// <para>
    /// <c>segment_id</c> gets NO such key, and that is not an omission: <c>road_class =
    /// inter_commune</c> means the road runs BETWEEN communes, so a pole in a different commune from
    /// its segment's owner is correct data (BE-REVIEW-02, constraint 1).
    /// </para>
    /// </remarks>
    private async Task RequireFeederInCommuneAsync(string? feederId, string communeId, CancellationToken ct)
    {
        if (feederId is null)
        {
            return;
        }

        var feeder = await RequireAsync<Feeder>(candidate => candidate.FeederId == feederId, "feeder", ct);

        if (!string.Equals(feeder.CommuneId, communeId, StringComparison.Ordinal))
        {
            // 409 CROSS_COMMUNE_REFERENCE, not 403 (BE-REVIEW-02, D-5): both communes may be inside
            // the caller's scope, so nothing is forbidden to them — the two rows just may not be
            // joined. That is a consistency conflict, the mirror of ASSET_IN_USE on the way out.
            throw new LuxMapException(
                ErrorCodes.CrossCommuneReference,
                HttpStatusCode.Conflict,
                "That feeder belongs to a different commune than the pole.",
                new Dictionary<string, object?>
                {
                    ["pole_commune_id"] = communeId,
                    ["feeder_commune_id"] = feeder.CommuneId,
                });
        }
    }

    /// <summary>
    /// The cabinet exists, the caller can see it, and it is in <paramref name="communeId"/> — the feeder's
    /// commune. <c>null</c> passes: no cabinet recorded.
    /// </summary>
    /// <remarks>
    /// Same two layers as <see cref="RequireFeederInCommuneAsync"/>: this answers a readable 409, the composite
    /// foreign key <c>(cabinet_id, commune_id)</c> refuses every path that forgets to call it.
    /// </remarks>
    private async Task RequireCabinetInCommuneAsync(string? cabinetId, string communeId, CancellationToken ct)
    {
        if (cabinetId is null)
        {
            return;
        }

        var cabinet = await RequireAsync<ElectricalCabinet>(candidate => candidate.CabinetId == cabinetId, "cabinet", ct);

        if (!string.Equals(cabinet.CommuneId, communeId, StringComparison.Ordinal))
        {
            throw new LuxMapException(
                ErrorCodes.CrossCommuneReference,
                HttpStatusCode.Conflict,
                "That cabinet belongs to a different commune than the feeder.",
                new Dictionary<string, object?>
                {
                    ["feeder_commune_id"] = communeId,
                    ["cabinet_commune_id"] = cabinet.CommuneId,
                });
        }
    }

    /// <summary>A feeder a device switches stays in that device's cabinet (CAB-4).</summary>
    private async Task RejectSwitchedFeederMoveAsync(string feederId, CancellationToken ct)
    {
        if ((await devices.ControllersAsync([feederId], ct)).TryGetValue(feederId, out var nodeId))
        {
            throw SwitchedFeeder(feederId, nodeId);
        }
    }

    private static LuxMapException SwitchedFeeder(string feederId, string? nodeId)
        => new(
            ErrorCodes.AssetInUse,
            HttpStatusCode.Conflict,
            "A device in this feeder's cabinet switches it, so the feeder cannot move to another cabinet or leave it.",
            new Dictionary<string, object?>
            {
                ["feeder_id"] = feederId,
                ["iot_node_id"] = nodeId,
                ["constraint"] = CabinetConstraints.RelayFeederSameCabinet,
            });

    /// <summary>The database refused the write through the constraint named <paramref name="name"/>.</summary>
    private static bool IsConstraint(DbUpdateException failure, string name)
        => failure.InnerException is PostgresException { ConstraintName: var constraint } && constraint == name;

    private static void RequireRemovedAfterInstall(DateOnly removedDate, DateOnly installDate)
    {
        if (removedDate < installDate)
        {
            throw new LuxMapException(
                ErrorCodes.ValidationFailed,
                HttpStatusCode.BadRequest,
                "removed_date must be on or after install_date.",
                new Dictionary<string, object?>
                {
                    ["removed_date"] = removedDate.ToString("yyyy-MM-dd"),
                    ["install_date"] = installDate.ToString("yyyy-MM-dd"),
                });
        }
    }

    /// <summary>The lowest free slot on the pole, or 409 when the pole already has a fitting in service.</summary>
    private async Task<short> FreeSlotOrRejectAsync(string poleId, CancellationToken ct)
    {
        var inUse = await dbContext.Set<Fixture>().AsNoTracking()
            .Where(fixture => fixture.PoleId == poleId && fixture.RemovedDate == null)
            .Select(fixture => fixture.Slot)
            .ToListAsync(ct);

        return FixtureSlots.FirstFree(inUse) ?? throw ActiveFixtureConflict(poleId);
    }

    private static LuxMapException ActiveFixtureConflict(string poleId)
        => new(
            ErrorCodes.PoleHasActiveFixture,
            HttpStatusCode.Conflict,
            "That pole already has a fitting in service. Retire it (PUT /assets/fixtures/{id}/removal) before recording its replacement.",
            new Dictionary<string, object?> { ["pole_id"] = poleId });

    /// <summary>PostgreSQL <c>23505</c> on the lamps-in-service index.</summary>
    private static bool IsActiveFixtureCollision(DbUpdateException failure)
        => failure.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ux_fixture_pole_slot_active",
        };

    /// <summary>What refused the delete, taken from the database's own answer.</summary>
    /// <remarks>
    /// Read off <c>PostgresException.ConstraintName</c> rather than counted with follow-up queries,
    /// and that is not only cheaper — it is the only version that cannot be wrong. A count is a second
    /// opinion formed after the fact and can disagree with the refusal it claims to explain; the
    /// constraint name IS the refusal.
    /// <para>
    /// It also keeps the module boundary intact. <c>fault</c> and <c>lux_reading</c> belong to Faults
    /// and Survey, which this module does not reference and must not start referencing to write an
    /// error message. Coupling between modules stays at the level of id strings.
    /// </para>
    /// <para>
    /// ⚠️ <c>table</c> can be <c>fixture</c> rather than <c>pole</c>, and that is the informative case:
    /// nothing referenced the pole, its lamp was cascaded into, and a fault on that lamp stopped the
    /// whole statement.
    /// </para>
    /// </remarks>
    private static Dictionary<string, object?> DescribeRefusal(PostgresException failure)
        => new()
        {
            ["constraint"] = failure.ConstraintName,
            ["table"] = failure.TableName,
        };

    /// <summary>PostgreSQL <c>23503</c> — foreign key violation.</summary>
    /// <remarks>
    /// Matched on SQLSTATE, not on the message: the message is localised and names tables that a
    /// migration can rename.
    /// </remarks>
    private static bool IsForeignKeyViolation(DbUpdateException failure)
        => failure.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };

    private async Task<TEntity> RequireAsync<TEntity>(
        System.Linq.Expressions.Expression<Func<TEntity, bool>> predicate, string what, CancellationToken ct)
        where TEntity : class
        => await dbContext.Set<TEntity>().FirstOrDefaultAsync(predicate, ct)
            ?? throw new LuxMapException(
                ErrorCodes.AssetNotFound,
                HttpStatusCode.NotFound,
                $"That {what} does not exist, or it is outside your permitted commune scope.");

    private static TGeometry Read<TGeometry>(string? wkt)
        where TGeometry : Geometry
    {
        if (!AssetGeometry.TryReadWkt(wkt, out var geometry, out var error))
        {
            throw new LuxMapException(
                ErrorCodes.ValidationFailed,
                HttpStatusCode.BadRequest,
                "The geometry could not be read.",
                new Dictionary<string, object?> { ["geom_wkt"] = error });
        }

        return geometry as TGeometry
            ?? throw new LuxMapException(
                ErrorCodes.ValidationFailed,
                HttpStatusCode.BadRequest,
                $"Expected a {typeof(TGeometry).Name}.",
                new Dictionary<string, object?> { ["geom_wkt"] = $"got {geometry!.GeometryType}" });
    }
}
