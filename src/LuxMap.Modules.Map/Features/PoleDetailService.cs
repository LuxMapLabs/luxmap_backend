using LuxMap.Modules.Assets.Photos;
using System.Net;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Warranty;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Survey.Entities;
using LuxMap.Modules.Survey.Processing;
using LuxMap.Modules.Survey.Review;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Settings;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Map.Features;

/// <summary>
/// The pole screen behind <c>GET /map/poles/{pole_id}</c> (BE-20). One method, a handful of small
/// queries on indexed keys that respect each module's query filter.
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>Read the pole FIRST.</b> The BE-08 commune filter is in that query's <c>WHERE</c>, so a pole
/// outside the caller's scope is simply not found: 404, not 403 (Contract section 7). Everything after
/// it is keyed on that pole.
/// </para>
/// <para>
/// 🔴 <b>Every list is capped</b> and every ordering is explicit. History is the newest
/// <see cref="HistoryPoints"/> rows by <c>evaluated_at</c> and then flipped to oldest-first, which is the
/// order a chart wants; ties break on the prefixed-ID rule <c>length(id), id</c> — never the bare ID.
/// </para>
/// </remarks>
public sealed class PoleDetailService(
    LuxMapDbContext db, SurveyMediaAccess mediaAccess, WarrantyCalendar warranty, LuxMap.Modules.Assets.Maintenance.PoleMaintenanceReader maintenance,
    Microsoft.Extensions.Options.IOptions<LuxProtocolOptions> stationaryProtocol, LuxMap.Modules.Assets.IFeederPowerLookup? feederPower = null)
{
    public const int HistoryPoints = 30;
    public const int RecentFrameCount = 10;
    public const int OpenFaultCap = 50;
    public const int FrameScanBatch = 30;
    public const int FrameScanLimit = 300;

    private static readonly FaultStatus[] OpenStatuses = [.. FaultStatusSets.Open];

    public async Task<PoleMapDetail> GetAsync(string poleId, CancellationToken ct)
    {
        var pole = await db.Set<Pole>().AsNoTracking()
            .Where(p => p.PoleId == poleId)
            .Select(p => new
            {
                p.PoleId, p.SegmentId, p.CommuneId, p.Geom, p.FeederId,
                SegmentName = db.Set<RoadSegment>().Where(s => s.SegmentId == p.SegmentId)
                    .Select(s => s.SegmentName).FirstOrDefault(),
                p.Note, p.IsOwned, p.Material, p.MaterialOther, p.HeightM, p.CrossSectionSizeMm, p.CrossSectionShape, p.CrossSectionShapeOther,
            })
            .SingleOrDefaultAsync(ct)
            ?? throw new LuxMapException(ErrorCodes.PoleNotFound, HttpStatusCode.NotFound,
                "That pole does not exist, or it is outside your permitted commune scope.");

        var lamps = await db.Set<Fixture>().AsNoTracking()
            .Where(f => f.PoleId == poleId && f.RemovedDate == null)
            .OrderBy(f => f.Slot)
            .Select(f => new PoleMapFixture
            {
                FixtureId = f.FixtureId, FixtureType = f.FixtureType, PowerSource = f.PowerSource,
                Manufacturer = f.Manufacturer, LampModel = f.LampModel, LampCode = f.LampCode,
                LampWatt = f.LampWatt, LampCount = f.LampCount,
                InstallDate = f.InstallDate, WarrantyExpiry = f.WarrantyExpiry, Note = f.Note,
                RatedLifetimeHours = f.RatedLifetimeHours, TotalOnHours = f.TotalOnSeconds / 3600d,
                RuntimeTrackedFrom = f.RuntimeTrackedFrom, RuntimeUpdatedAt = f.RuntimeUpdatedAt,
            })
            .ToListAsync(ct);
        var window = warranty.Window();
        var powerState = feederPower is not null && pole.FeederId is { } feederId
            ? (await feederPower.ReadAsync([feederId], ct)).GetValueOrDefault(feederId)
            : FeederPowerState.Unknown;
        PoleMapFixture[] fixtures = [.. lamps.Select(lamp => lamp with
        {
            WarrantyStatus = window.Classify(lamp.WarrantyExpiry), PowerState = powerState,
        })];

        // The baseline belongs to the pole; it is keyed to the newest lamp in service so replacing either lamp retires it.
        var anchorId = await db.Set<Fixture>().AsNoTracking()
            .Where(f => f.PoleId == poleId && f.RemovedDate == null)
            .NewestFirst().Select(f => f.FixtureId).FirstOrDefaultAsync(ct);

        var status = await db.Set<PoleCurrentStatus>().AsNoTracking()
            .Where(s => s.PoleId == poleId)
            .Select(s => new PoleMapStatus
            {
                FixtureStatus = s.FixtureStatus,
                StatusConfidence = s.StatusConfidence,
                DeterminedAt = s.LastEvaluatedAt ?? s.LastSeenAt,
                // An older writer can advance the status without refreshing the provenance.
                SourceChannel = s.StatusSourceRecordedAt == s.UpdatedAt ? s.StatusSourceChannel : null,
                WorkOrderId = s.StatusSourceRecordedAt == s.UpdatedAt
                    ? db.Set<WorkOrder>().Where(w => w.WorkOrderId == s.StatusWorkOrderId)
                        .Select(w => w.WorkOrderId).FirstOrDefault()
                    : null,
            })
            .SingleOrDefaultAsync(ct);

        var baselines = await CurrentBaselinesAsync(poleId, anchorId, ct);
        var maintained = (await maintenance.ReadAsync([poleId], ct)).GetValueOrDefault(poleId);

        return new PoleMapDetail
        {
            AssetPhotos = (await new AssetPhotoReader(db).PolesAsync([poleId], ct)).GetValueOrDefault(poleId) ?? [],
            PoleId = pole.PoleId,
            IsOwned = pole.IsOwned,
            Material = pole.Material,
            MaterialOther = pole.MaterialOther,
            HeightM = pole.HeightM,
            CrossSectionSizeMm = pole.CrossSectionSizeMm,
            CrossSectionShape = pole.CrossSectionShape,
            CrossSectionShapeOther = pole.CrossSectionShapeOther,

            LastMaintainedAt = maintained?.LastMaintainedAt,
            LastMaintenanceSource = maintained?.Source,
            LastMaintenanceWorkOrderId = maintained?.WorkOrderId,
            PowerState = powerState,
            SegmentId = pole.SegmentId,
            SegmentName = pole.SegmentName,
            CommuneId = pole.CommuneId,
            Location = pole.Geom is null ? null : new PoleMapLocation(pole.Geom.Y, pole.Geom.X),
            Fixture = fixtures.FirstOrDefault(),
            Fixtures = fixtures,
            CurrentStatus = status ?? new PoleMapStatus { FixtureStatus = FixtureStatus.Unknown },
            IotNode = null,
            LuminanceBaseline = baselines.OrderByDescending(b => b.ComputedAt).FirstOrDefault(),
            LuminanceBaselines = baselines,
            LuminanceHistory = await HistoryAsync(poleId, ct),
            StationaryLuminanceBaseline = await StationaryBaselineAsync(poleId, anchorId, ct),
            StationaryLuminanceHistory = await StationaryHistoryAsync(poleId, ct),
            RuntimeHistory = [],
            OpenFaults = await OpenFaultsAsync(poleId, ct),
            RecentFrames = await RecentFramesAsync(poleId, ct),
            RepairPhotos = await RepairPhotosAsync(poleId, ct),
            Note = pole.Note,
        };
    }

    /// <summary>
    /// The newest baseline per travel direction for the pole's current lamps — the same rule the classifier
    /// applies (<see cref="SurveyBaselineLookup.ForFixture"/>, anchored on <see cref="FixtureSlots.NewestFirst"/>):
    /// a baseline built on a lamp that has since been replaced is not shown as the pole's baseline.
    /// </summary>
    private async Task<IReadOnlyList<PoleMapBaseline>> CurrentBaselinesAsync(
        string poleId, string? fixtureId, CancellationToken ct)
    {
        var rows = await SurveyBaselineLookup.ForFixture(db.Set<LuminanceBaseline>().AsNoTracking(), fixtureId)
            .Where(b => b.PoleId == poleId)
            .OrderByDescending(b => b.Version)
            .ToListAsync(ct);
        var dimThresholdRatio = (await SystemSettingValues.ReadAsync(db, ct)).DimThresholdRatio;

        return [.. rows
            .GroupBy(b => b.Direction)
            .Select(g => g.First())
            .OrderBy(b => b.Direction, StringComparer.Ordinal)
            .Select(b => new PoleMapBaseline
            {
                BaselineValue = b.Value,
                BaselineWindowNights = b.MemberCount,
                DimThresholdRatio = dimThresholdRatio,
                OutThresholdRatio = null,
                ComputedAt = b.CreatedAt,
                Direction = b.Direction,
            })];
    }

    private async Task<PoleMapStationaryBaseline?> StationaryBaselineAsync(string poleId, string? fixtureId, CancellationToken ct)
    {
        var row = await db.Set<StationaryBaseline>().AsNoTracking()
            .Where(b => b.PoleId == poleId && b.FixtureId == fixtureId)
            .OrderByDescending(b => b.Version).FirstOrDefaultAsync(ct);
        return row is null ? null : new PoleMapStationaryBaseline
        {
            Value = row.Value, MemberCount = row.MemberCount, MemberCv = row.MemberCv,
            Stable = row.MemberCv <= stationaryProtocol.Value.MaxBaselineCv, ComputedAt = row.CreatedAt,
        };
    }

    private async Task<IReadOnlyList<PoleMapStationaryPoint>> StationaryHistoryAsync(string poleId, CancellationToken ct)
    {
        var rows = await db.Set<LuxEvaluation>().AsNoTracking()
            .Where(e => e.PoleId == poleId)
            .OrderByDescending(e => e.MeasuredAt).ThenByDescending(e => e.LuxId.Length).ThenByDescending(e => e.LuxId)
            .Take(HistoryPoints)
            .ToListAsync(ct);
        rows.Reverse();
        return [.. rows.Select(e => new PoleMapStationaryPoint
        {
            LuxId = e.LuxId, PhotoId = e.PhotoId, MeasuredAt = e.MeasuredAt, LuxValue = e.LuxValue, BaselineRatio = e.BaselineRatio,
            ClassifiedAs = e.ClassifiedAs, DimThresholdRatio = e.DimThresholdRatio, ExpectedRatio = e.ExpectedRatio,
            ReasonCodes = LuxEvaluationReads.Reasons(e.ReasonCodes),
        })];
    }

    private async Task<IReadOnlyList<PoleMapHistoryPoint>> HistoryAsync(string poleId, CancellationToken ct)
    {
        var rows = await db.Set<LuminanceHistory>().AsNoTracking()
            .Where(h => h.PoleId == poleId)
            .OrderByDescending(h => h.EvaluatedAt).ThenByDescending(h => h.SweepId.Length)
            .ThenByDescending(h => h.SweepId)
            .Take(HistoryPoints)
            .ToListAsync(ct);
        var runIds = rows.Select(h => h.RunId).Distinct().ToList();
        var thresholds = (await db.Set<SurveyProcessingRun>().AsNoTracking()
                .Where(r => runIds.Contains(r.RunId)).Select(r => new { r.RunId, r.SettingsSnapshot }).ToListAsync(ct))
            .ToDictionary(r => r.RunId, r => SurveySettingsSnapshot.DimThresholdRatioOf(r.SettingsSnapshot));

        rows.Reverse();
        return [.. rows.Select(h => new PoleMapHistoryPoint
        {
            ObservedAt = h.EvaluatedAt,
            SweepId = h.SweepId,
            NormalizedLuminance = h.BaselineRatio,
            BaselineRatio = h.BaselineRatio,
            ClassifiedAs = h.ClassifiedAs,
            DimThresholdRatio = thresholds.GetValueOrDefault(h.RunId),
            PeakLux = h.PeakLux,
            ReasonCodes = SurveyPublicationRules.Flags(h.ReasonCodes),
        })];
    }

    private async Task<IReadOnlyList<PoleMapOpenFault>> OpenFaultsAsync(string poleId, CancellationToken ct)
    {
        // 🔴 Severity is stored as TEXT: ordering by the column is alphabetical (critical, high, low,
        // medium). Rank it with an explicit CASE, and push never-scored faults (NULL priority) last.
        var rows = await db.Set<Fault>().AsNoTracking()
            .Where(f => f.PoleId == poleId && OpenStatuses.Contains(f.FaultStatus))
            .OrderByDescending(f => f.Severity == Severity.Critical ? 3
                : f.Severity == Severity.High ? 2 : f.Severity == Severity.Medium ? 1 : 0)
            .ThenBy(f => f.PriorityScore == null)
            .ThenByDescending(f => f.PriorityScore)
            .ThenBy(f => f.CreatedAt).ThenBy(f => f.FaultId.Length).ThenBy(f => f.FaultId)
            .Take(OpenFaultCap)
            .ToListAsync(ct);

        return [.. rows.Select(f => new PoleMapOpenFault
        {
            FaultId = f.FaultId,
            FaultType = f.OverrideFaultType ?? f.FaultType,
            Severity = f.Severity,
            FaultStatus = f.FaultStatus,
            PriorityScore = f.PriorityScore,
        })];
    }

    private async Task<IReadOnlyList<PoleMapRepairPhoto>> RepairPhotosAsync(string poleId, CancellationToken ct)
    {
        var links = db.Set<WorkOrderFault>().AsNoTracking();
        var faults = db.Set<Fault>().AsNoTracking();
        var evidence = db.Set<RepairEvidence>().AsNoTracking();

        // Resolution time identifies the order that actually fixed the fault, even if an older
        // order was verified with this pole marked not_fixed.
        var matches =
            from fault in faults
            join link in links on fault.FaultId equals link.FaultId
            join order in db.Set<WorkOrder>().AsNoTracking() on link.WorkOrderId equals order.WorkOrderId
            where fault.PoleId == poleId && fault.FaultStatus == FaultStatus.Verified
                && fault.ResolvedAt != null && fault.ResolvedAt == order.CompletedAt
                && order.TaskKind == TaskKind.Repair && order.WoStatus == WorkOrderStatus.Verified
            let singlePole = !links.Any(other => other.WorkOrderId == order.WorkOrderId
                && !faults.Any(target => target.FaultId == other.FaultId && target.PoleId == poleId))
            from photo in evidence.Where(photo => photo.WorkOrderId == order.WorkOrderId
                    && photo.Kind == EvidenceKind.After
                    && (photo.PoleId == poleId || (photo.PoleId == null && singlePole)))
                .OrderByDescending(photo => photo.CapturedAt).ThenByDescending(photo => photo.UploadedAt)
                .ThenByDescending(photo => photo.EvidenceId.Length).ThenByDescending(photo => photo.EvidenceId)
                .Take(1)
            orderby photo.CapturedAt descending, photo.EvidenceId.Length descending, photo.EvidenceId descending
            select new { fault.FaultId, order.WorkOrderId, photo.EvidenceId, photo.CapturedAt };

        var rows = await matches.Take(OpenFaultCap).ToListAsync(ct);
        return [.. rows.Select(row => new PoleMapRepairPhoto(row.FaultId, row.WorkOrderId, row.EvidenceId,
            row.CapturedAt, $"/api/v1/evidence/{row.EvidenceId}/thumbnail", $"/api/v1/evidence/{row.EvidenceId}/original"))];
    }

    /// <summary>
    /// Frames come only from PUBLISHED passes — the representative frame of each history row's
    /// observation — and only those the caller could open at <c>/frames/{id}/thumbnail</c>: a URL we
    /// list must not 404 when followed.
    /// </summary>
    /// <remarks>
    /// 🔴 <b>Authorization filters BEFORE the cut to ten.</b> Truncating the newest candidates first would
    /// show nothing for a caller whose newest sweeps belong to someone else, even with older readable ones.
    /// Candidates are scanned newest-first in batches until <see cref="RecentFrameCount"/> readable frames
    /// are found, the candidates run out, or <see cref="FrameScanLimit"/> have been examined — a bound,
    /// because every unseen sweep costs two access queries.
    /// </remarks>
    private async Task<IReadOnlyList<PoleMapFrame>> RecentFramesAsync(string poleId, CancellationToken ct)
    {
        var candidates = (
            from h in db.Set<LuminanceHistory>().AsNoTracking()
            join o in db.Set<PoleObservation>().AsNoTracking() on h.ObservationId equals o.ObservationId
            where h.PoleId == poleId && o.RepresentativeFrameId != null
            orderby h.EvaluatedAt descending, h.SweepId.Length descending, h.SweepId descending
            select new { FrameId = o.RepresentativeFrameId!, h.SweepId });

        // Per sweep, decided once: visible (work order + assignee) AND every commune of its runs in scope.
        var readable = new Dictionary<string, SurveySweep?>();
        var result = new List<PoleMapFrame>();

        for (var skip = 0; skip < FrameScanLimit && result.Count < RecentFrameCount; skip += FrameScanBatch)
        {
            var batch = await candidates.Skip(skip).Take(FrameScanBatch).ToListAsync(ct);
            if (batch.Count == 0) break;

            var unseen = batch.Select(c => c.SweepId).Distinct().Where(id => !readable.ContainsKey(id)).ToArray();
            if (unseen.Length > 0)
            {
                var visible = await mediaAccess.VisibleSweeps().AsNoTracking()
                    .Where(sweep => unseen.Contains(sweep.SweepId)).ToDictionaryAsync(sweep => sweep.SweepId, ct);
                foreach (var id in unseen)
                    readable[id] = visible.TryGetValue(id, out var sweep) && await mediaAccess.CanReadMedia(id, ct) ? sweep : null;
            }

            var frameIds = batch.Where(c => readable[c.SweepId] is not null).Select(c => c.FrameId).ToArray();
            var frames = await db.Set<SurveyFrame>().AsNoTracking()
                .Where(f => frameIds.Contains(f.FrameId)).ToDictionaryAsync(f => f.FrameId, ct);

            foreach (var c in batch)
            {
                if (readable[c.SweepId] is not { } sweep || !frames.TryGetValue(c.FrameId, out var frame)) continue;
                if (sweep.AtElapsed(frame.PhoneElapsedNs) is not { } capturedAt) continue;
                result.Add(new PoleMapFrame
                {
                    FrameId = frame.FrameId,
                    SweepId = c.SweepId,
                    CapturedAt = capturedAt,
                    ThumbnailUrl = $"/api/v1/frames/{frame.FrameId}/thumbnail",
                });
                if (result.Count == RecentFrameCount) break;
            }
        }
        return result;
    }
}
