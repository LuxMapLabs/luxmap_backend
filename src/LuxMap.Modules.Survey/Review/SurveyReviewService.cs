using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Notifications;
using LuxMap.Modules.Survey.Entities;
using LuxMap.Modules.Survey.Processing;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Settings;
using LuxMap.Persistence.Versions;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using LuxMap.Shared.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LuxMap.Modules.Survey.Review;

public sealed record ReviewSweepRequest(Guid ClientOpId, long RunId, [Required] string Decision,
    string? Note, [Required] uint? ExpectedVersion);
public sealed record ReviewSweepResponse(string SweepId, SweepStatus Status, long? AcceptedRunId,
    string? ReviewedBy, DateTime? ReviewedAt, string? Note, uint Version);
public sealed record SurveyResultItem(long? ObservationId, string PoleId, long RunId, long? PassId, string? Direction,
    DateTime EvaluatedAt, string? CvState, double? CvConfidence, double? PeakLux, long? BaselineId,
    double? BaselineValue, double? BaselineRatio, FixtureStatus ClassifiedAs, bool DimEvaluationEligible,
    string[] ReasonCodes, string[] QualityFlags, string? FrameId, double? AssociationConfidence, FixtureStatus PublishedAs, bool IsRepresentative);

public sealed class SurveyReviewService(LuxMapDbContext db, ICurrentActorAccessor actor,
    ICommuneScopeAccessor scope, IAuditTrail audit, IObjectStore store, IOptions<SurveyReviewOptions> options)
{
    private string ActorId => actor.UserId ?? throw Error("UNAUTHENTICATED", HttpStatusCode.Unauthorized);
    private readonly SurveyMediaAccess access = new(db, scope);
    private IQueryable<SurveySweep> Visible() => access.VisibleSweeps();
    private async Task<SurveySweep> Find(string id, CancellationToken ct) => await Visible().AsNoTracking()
        .SingleOrDefaultAsync(s => s.SweepId == id, ct) ?? throw Error("SWEEP_NOT_FOUND", HttpStatusCode.NotFound);

    private async Task RequireWholeRun(SurveyProcessingRun run, bool review, CancellationToken ct)
    {
        if (!await access.CoversWholeRun(run, ct))
            throw Error(review ? "COMMUNE_FORBIDDEN" : "SWEEP_NOT_FOUND", review ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound);
    }

    public async Task<PagedResult<SurveyResultItem>> Results(string id, long? runId, PageRequest page, CancellationToken ct)
    {
        var sweep = await Find(id, ct);
        var runs = db.Set<SurveyProcessingRun>().Where(r => r.SweepId == id && r.ResultState == "succeeded");
        var run = await (runId.HasValue ? runs.Where(r => r.RunId == runId) : runs.OrderByDescending(r => r.Attempt))
            .FirstOrDefaultAsync(ct) ?? throw Error("RUN_NOT_FOUND", HttpStatusCode.NotFound);
        await RequireWholeRun(run, false, ct);
        var query = db.Set<PoleObservation>().AsNoTracking().Where(o => o.RunId == run.RunId);
        var count = await query.CountAsync(ct);
        var rows = await query.Include(o => o.Pass).OrderBy(o => o.ObservedAt).ThenBy(o => o.PoleId.Length)
            .ThenBy(o => o.PoleId).ThenBy(o => o.Pass.PassNo).Skip(page.Skip).Take(page.PageSize).ToArrayAsync(ct);
        // Fetch all passes for the page's poles before choosing: a conflicting pass can be on another page.
        var poleIds = rows.Select(o => o.PoleId).Distinct().ToArray();
        var allPasses = await query.Where(o => poleIds.Contains(o.PoleId)).ToArrayAsync(ct);
        var observedIds = await query.Select(o => o.PoleId).Distinct().ToArrayAsync(ct);
        var unobserved = SurveyPublicationRules.UnobservedPoles(run.GisSnapshot, observedIds);
        var missingPage = unobserved.Skip(Math.Max(0, page.Skip - count)).Take(page.PageSize - rows.Length)
            .Select(poleId => UnobservedPreview(poleId, run.RunId, sweep)).ToArray();
        return PagedResult<SurveyResultItem>.From(page, count + unobserved.Length, Preview(rows, allPasses).Concat(missingPage).ToArray());
    }

    /// <summary>
    /// BE-17 (D-1…D-4): which stretches of each segment of the job a run drove, which it did not, and which expected poles it never
    /// observed. The run is chosen as <see cref="Results"/> chooses it; the segments and expected poles are the run's GIS snapshot,
    /// so the answer describes what the run saw, not today's assets.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Access is the media rule (<see cref="SurveyMediaAccess.CanReadMedia"/>) for this one run: every commune of its poles AND every
    /// commune of its job. The coverage draws the job's segments, and an inter-commune road can belong to a commune whose poles the
    /// run never touched. Short of either: the same 404 as an unknown sweep.
    /// </para>
    /// <para>
    /// Gap geometry is cut in SQL on the projection the fractions were measured on (3405) and transformed back to 4326 before it
    /// leaves the database — no 3405 coordinate ever reaches .NET (BE-10 rule 3). Raw SQL skips the query filter, so it is bounded
    /// to the snapshot's communes, all of which the caller was just checked to hold.
    /// </para>
    /// </remarks>
    public async Task<SweepCoverageResponse> Coverage(string id, long? runId, CancellationToken ct)
    {
        var sweep = await Find(id, ct);
        var runs = db.Set<SurveyProcessingRun>().AsNoTracking().Where(r => r.SweepId == id && r.ResultState == "succeeded");
        var run = await (runId.HasValue ? runs.Where(r => r.RunId == runId) : runs.OrderByDescending(r => r.Attempt))
            .FirstOrDefaultAsync(ct) ?? throw Error("RUN_NOT_FOUND", HttpStatusCode.NotFound);
        await RequireWholeRun(run, false, ct);

        using var snapshot = JsonDocument.Parse(run.GisSnapshot);
        var root = snapshot.RootElement;
        string[] Strings(string name) => root.TryGetProperty(name, out var array)
            ? [.. array.EnumerateArray().Select(x => x.GetString()!)] : [];
        var segmentIds = Strings("segments");
        var communes = Strings("communes");
        if (communes.Any(c => !scope.Scope.Allows(c))) throw Error("SWEEP_NOT_FOUND", HttpStatusCode.NotFound);

        var expected = root.TryGetProperty("poles", out var poles)
            ? poles.EnumerateArray().Select(p => (Segment: p.GetProperty("segment_id").GetString()!, Pole: p.GetProperty("pole_id").GetString()!))
                .Distinct().ToArray()
            : [];
        var observed = (await db.Set<PoleObservation>().AsNoTracking().Where(o => o.RunId == run.RunId)
            .Select(o => o.PoleId).Distinct().ToArrayAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var passes = await db.Set<SurveyPass>().AsNoTracking().Where(p => p.RunId == run.RunId).OrderBy(p => p.PassNo).ToArrayAsync(ct);
        var lengths = await db.Set<RoadSegment>().AsNoTracking().Where(r => segmentIds.Contains(r.SegmentId))
            .ToDictionaryAsync(r => r.SegmentId, r => (double?)r.LengthM, ct);

        var plans = segmentIds.Select(segment =>
        {
            var length = lengths.GetValueOrDefault(segment);
            var driven = passes.Where(p => p.SegmentId == segment).ToArray();
            var gaps = SweepCoverage.Gaps(SweepCoverage.Union(driven.Select(p => (p.FromFraction, p.ToFraction))), length);
            return (Segment: segment, Length: length, Passes: driven, Gaps: gaps);
        }).ToArray();
        var geometries = await GapGeometriesAsync(plans.SelectMany(p => p.Gaps.Select(g => (p.Segment, g.From, g.To))).ToArray(), communes, ct);

        double? Metres(double fraction, double? length) => length is { } l ? Math.Round(fraction * l, 1) : null;
        var segments = plans.Select(plan =>
        {
            var mine = expected.Where(e => e.Segment == plan.Segment).Select(e => e.Pole).Distinct().ToArray();
            var missing = mine.Where(p => !observed.Contains(p)).OrderBy(p => p.Length).ThenBy(p => p, StringComparer.Ordinal).ToArray();
            return new SegmentCoverage(plan.Segment, plan.Length, Math.Round(SweepCoverage.CoveredRatio(plan.Gaps), 4),
                [.. plan.Passes.Select(p => new PassCoverage(p.PassNo, p.Direction, Metres(p.FromFraction, plan.Length), Metres(p.ToFraction, plan.Length)))],
                [.. plan.Gaps.Select(g => new CoverageGap(Metres(g.From, plan.Length), Metres(g.To, plan.Length),
                    geometries.GetValueOrDefault((plan.Segment, g.From, g.To))))],
                mine.Length, mine.Length - missing.Length, missing);
        }).ToArray();
        return new SweepCoverageResponse(sweep.SweepId, run.RunId, run.CoveragePct, segments);
    }

    private async Task<Dictionary<(string Segment, double From, double To), LuxMap.Shared.Contracts.GeoJson.Geometry>> GapGeometriesAsync(
        (string Segment, double From, double To)[] gaps, string[] communes, CancellationToken ct)
    {
        if (gaps.Length == 0) return [];
        var segments = gaps.Select(g => g.Segment).ToArray();
        var froms = gaps.Select(g => g.From).ToArray();
        var tos = gaps.Select(g => g.To).ToArray();
        var rows = await db.Database.SqlQuery<GapGeometryRow>($"""
            SELECT g.ordinal AS ordinal,
                ST_AsGeoJSON(ST_Transform(ST_LineSubstring(ST_Transform(r.geom, 3405), g.from_fraction, g.to_fraction), 4326)) AS geo_json
            FROM unnest({segments}::text[], {froms}::float8[], {tos}::float8[]) WITH ORDINALITY AS g(segment_id, from_fraction, to_fraction, ordinal)
            JOIN road_segment r ON r.segment_id = g.segment_id AND r.commune_id = ANY({communes})
            """).ToArrayAsync(ct);
        var result = new Dictionary<(string, double, double), LuxMap.Shared.Contracts.GeoJson.Geometry>();
        foreach (var row in rows)
        {
            using var json = JsonDocument.Parse(row.GeoJson);
            var coordinates = json.RootElement.GetProperty("coordinates");
            if (json.RootElement.GetProperty("type").GetString() != "LineString") continue;
            result[gaps[row.Ordinal - 1]] = LuxMap.Shared.Contracts.GeoJson.Geometry.LineString(
                coordinates.EnumerateArray().Select(c => (c[0].GetDouble(), c[1].GetDouble())));
        }

        return result;
    }

    private sealed class GapGeometryRow
    {
        public long Ordinal { get; set; }
        public string GeoJson { get; set; } = "";
    }

    public static SurveyResultItem[] Preview(PoleObservation[] page, PoleObservation[] allPasses)
    {
        var choices = allPasses.GroupBy(o => o.PoleId).ToDictionary(g => g.Key, SurveyPublicationRules.Choose);
        return page.Select(o => new SurveyResultItem(o.ObservationId,
            o.PoleId, o.RunId, o.PassId, o.Pass.Direction, o.ObservedAt, o.CvState, o.CvConfidence, o.PeakLux,
            o.BaselineId, o.BaselineValue, o.BaselineRatio, o.ClassifiedAs, o.DimEvaluationEligible,
            SurveyPublicationRules.Flags(o.ReasonCodes), SurveyPublicationRules.Flags(o.QualityFlags),
            o.RepresentativeFrameId, o.AssociationConfidence, choices[o.PoleId].Status,
            choices[o.PoleId].Observation.ObservationId == o.ObservationId)).ToArray();
    }

    public static SurveyResultItem UnobservedPreview(string poleId, long runId, SurveySweep sweep)
        => new(null, poleId, runId, null, null,
            sweep.AtElapsed(sweep.EndedElapsedNs) ?? throw new InvalidOperationException("A completed sweep must have a valid end time."),
            null, null, null, null, null, null, FixtureStatus.Unknown, false,
            ["not_observed"], [], null, null, FixtureStatus.Unknown, false);

    public async Task<Stream> Thumbnail(string frameId, CancellationToken ct)
    {
        var visible = Visible();
        var frame = await db.Set<SurveyFrame>().AsNoTracking().Where(f => f.FrameId == frameId
            && visible.Any(s => s.SweepId == f.SweepId)).SingleOrDefaultAsync(ct)
            ?? throw Error("FRAME_NOT_FOUND", HttpStatusCode.NotFound);
        // The whole image can show neighbouring communes: SurveyMediaAccess checks every run and the
        // snapshot communes before the object is opened. Assignee scope was applied by Visible().
        if (!await access.CanReadMedia(frame.SweepId, ct)) throw Error("FRAME_NOT_FOUND", HttpStatusCode.NotFound);
        return await store.OpenAsync(StorageBucket.Survey, frame.ThumbnailKey, ct);
    }

    public async Task<ReviewSweepResponse> Review(string id, ReviewSweepRequest request, CancellationToken ct)
    {
        if (request.ClientOpId == Guid.Empty || request.RunId <= 0 || request.ExpectedVersion is null
            || request.Decision is not ("accept" or "return") || request.Decision == "return" && string.IsNullOrWhiteSpace(request.Note))
            throw Error("VALIDATION_FAILED", HttpStatusCode.BadRequest);
        request = request with { Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim() };
        var actorId = ActorId;
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { id, actorId, request }, LuxMapJsonOptions.Default)));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var initial = await Find(id, ct);
        // Match ingest/worker lock ordering. Re-read after every lock to avoid stale tracked xmin.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM work_order WHERE work_order_id = {initial.WorkOrderId} FOR UPDATE", ct);
        await Find(id, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM survey_sweep WHERE sweep_id = {id} FOR UPDATE", ct);
        var sweep = await db.Set<SurveySweep>().SingleAsync(s => s.SweepId == id, ct);
        await db.Entry(sweep).ReloadAsync(ct);
        var run = await db.Set<SurveyProcessingRun>().SingleOrDefaultAsync(r => r.RunId == request.RunId && r.SweepId == id && r.ResultState == "succeeded", ct)
            ?? throw Error("INVALID_REVIEW_RUN", HttpStatusCode.Conflict);
        await RequireWholeRun(run, true, ct);
        if (sweep.ReviewClientOpId == request.ClientOpId)
        {
            if (sweep.ReviewRequestHash != hash) throw Error("IDEMPOTENCY_CONFLICT", HttpStatusCode.Conflict);
            return Response(sweep);
        }
        if (sweep.Status != SweepStatus.AwaitingReview) throw Error("SWEEP_ALREADY_REVIEWED", HttpStatusCode.Conflict);
        if (sweep.Version != request.ExpectedVersion) throw Error("VERSION_CONFLICT", HttpStatusCode.Conflict);
        if (await db.Set<SurveySweep>().AnyAsync(s => s.ReviewedBy == actorId && s.ReviewClientOpId == request.ClientOpId, ct))
            throw Error("IDEMPOTENCY_CONFLICT", HttpStatusCode.Conflict);
        var observations = await db.Set<PoleObservation>().Include(o => o.Pass).Where(o => o.RunId == run.RunId).ToArrayAsync(ct);
        var targets = SurveyPublicationRules.PublicationSet(run.GisSnapshot, observations);
        // Only accepting publishes, so only accepting needs the poles locked and still compatible with the
        // run. A return records a decision; refusing it after an asset correction would strand the sweep.
        var poles = new Dictionary<string, Pole>();
        if (request.Decision == "accept")
        {
            // SF-3: two accepts over one road would each raise the same outage. Segments before poles, the order a segment
            // edit takes them in. NO KEY UPDATE: it serialises the accepts without blocking a pole insert's key-share.
            foreach (var segmentId in SegmentOutageRules.Poles(run.GisSnapshot).Select(p => p.SegmentId).Distinct().Order(StringComparer.Ordinal))
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM road_segment WHERE segment_id = {segmentId} FOR NO KEY UPDATE", ct);
            // Lock the parent pole, including poles without a current-status row, in a global order.
            foreach (var poleId in targets.Select(c => c.PoleId).Order(StringComparer.Ordinal))
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM pole WHERE pole_id = {poleId} FOR UPDATE", ct);
            var ids = targets.Select(c => c.PoleId).ToArray();
            poles = await db.Set<Pole>().AsNoTracking().Where(p => ids.Contains(p.PoleId)).ToDictionaryAsync(p => p.PoleId, ct);
            if (targets.Any(c => !poles.TryGetValue(c.PoleId, out var pole) || pole.DataSource != sweep.DataSource
                || c.Choice is { } choice && pole.CommuneId != choice.Observation.CommuneId)
                || SurveyPublicationRules.ExpectedPoles(run.GisSnapshot).Any(p => poles[p.PoleId].CommuneId != p.CommuneId))
                throw Error("SURVEY_SCOPE_CHANGED", HttpStatusCode.Conflict);
        }
        var now = UtcMicrosecondClock.UtcNow();
        var before = new { sweep.Status };
        sweep.Status = request.Decision == "accept" ? SweepStatus.Accepted : SweepStatus.Returned;
        sweep.AcceptedRunId = request.Decision == "accept" ? run.RunId : null;
        sweep.ReviewClientOpId = request.ClientOpId; sweep.ReviewRequestHash = hash;
        sweep.ReviewedBy = actorId; sweep.ReviewedAt = now; sweep.ReviewNote = request.Note; sweep.UpdatedAt = now;
        audit.Record(new(now, AuditActorKind.User, actorId, actor.Role, sweep.CommuneId, AuditEntityType.SurveySweep,
            id, request.Decision == "accept" ? AuditAction.Confirmed : AuditAction.Returned, before,
            new { sweep.Status, sweep.AcceptedRunId, request.RunId, request.ClientOpId }, request.Note));
        if (request.Decision == "return")
        {
            // BE-27: whoever holds the work order NOW acts on it; the engineer who filmed it learns too.
            var holder = await db.Set<WorkOrder>().Where(w => w.WorkOrderId == sweep.WorkOrderId).Select(w => w.AssignedTo).SingleOrDefaultAsync(ct);
            Notifier.Stage(db, SurveyNotices.Returned(sweep, request.Note), [holder, sweep.CapturedBy], actorId, now);
        }
        try
        {
            await db.SaveChangesAsync(ct);
            if (request.Decision == "accept") await Publish(sweep, run, targets, observations, poles, now, ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { throw Error("IDEMPOTENCY_CONFLICT", HttpStatusCode.Conflict); }
        return Response(sweep);
    }

    private async Task Publish(SurveySweep sweep, SurveyProcessingRun run, PublicationTarget[] targets,
        PoleObservation[] observations, Dictionary<string, Pole> poles, DateTime now, CancellationToken ct)
    {
        var settings = options.Value;
        var modelVersion = run.ModelVersionId is null ? null : await db.Set<ArtifactVersion>()
            .Where(v => v.VersionId == run.ModelVersionId).Select(v => v.Version).SingleAsync(ct);
        var faults = new List<(PublicationChoice Choice, FaultType Type)>();
        // Retired targets remain in the immutable run, but never receive a new publication or fault.
        var skipped = targets.Where(t => poles[t.PoleId].RetiredAt != null).Select(t => t.PoleId).ToArray();
        if (skipped.Length > 0)
        {
            audit.Record(new(now, AuditActorKind.User, ActorId, actor.Role, sweep.CommuneId, AuditEntityType.SurveySweep,
                sweep.SweepId, AuditAction.Completed, null, new { run.RunId, skipped_pole_ids = skipped, reason = "pole_retired" }));
            await db.SaveChangesAsync(ct);
        }
        targets = targets.Where(t => poles[t.PoleId].RetiredAt == null).ToArray();
        foreach (var commune in targets.GroupBy(c => poles[c.PoleId].CommuneId).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            foreach (var target in commune)
            {
                var choice = target.Choice;
                var history = SurveyPublicationRules.History(target, sweep, run.RunId, poles[target.PoleId].CommuneId, now, ActorId);
                db.Add(history);
                if (await PoleStatusPublication.StageAsync(db, target.PoleId, history.CommuneId,
                    history.ClassifiedAs, history.StatusConfidence, history.EvaluatedAt, now, sweep.SweepId, run.RunId,
                    PoleStatusSourceChannel.Cv, ct)
                    && choice is not null && SurveyPublicationRules.FaultFor(choice.Status) is { } type)
                    faults.Add((choice, type));
                if (choice is not null && choice.Status != FixtureStatus.Unknown)
                    await BuildBaselines(sweep, run, observations.Where(x => x.PoleId == target.PoleId).ToArray(), now, ct);
            }
            audit.Record(new(now, AuditActorKind.User, ActorId, actor.Role, commune.Key, AuditEntityType.SurveySweep,
                sweep.SweepId, AuditAction.Completed, null,
                new { run.RunId, pole_ids = commune.Select(c => c.PoleId).ToArray(), settings.BaselineMinimumMembers }));
            await db.SaveChangesAsync(ct);
        }
        // Every commune's statuses are published before any fault: an outage is read off what is published along the whole
        // segment, and a lamp fault must be born carrying the cluster it belongs to.
        var clusters = await RaiseSegmentOutages(sweep, run, poles, modelVersion, now, ct);
        foreach (var (choice, type) in faults)
        {
            var o = choice.Observation;
            if (await LampFaults.HasOpenAsync(db, o.PoleId, type, ct)) continue;
            if (modelVersion is null) throw Error("SURVEY_MODEL_MISSING", HttpStatusCode.Conflict);
            var faultId = await LampFaults.NextIdAsync(db, ct);
            var pole = poles[o.PoleId];
            // WSR-4: the Manager accepting the sweep is the confirmation, so a survey finding goes straight to repair.
            var fault = new Fault { FaultId = faultId, PoleId = o.PoleId, CommuneId = o.CommuneId, SegmentId = pole.SegmentId,
                FaultType = type, FaultStatus = FaultStatus.Confirmed, SourceChannel = SourceChannel.Cv,
                DataSource = sweep.DataSource, OriginObservationId = o.ObservationId, DetectionModelVersion = modelVersion,
                Severity = SurveyPublicationRules.SeverityFor(type, pole.NearSensitivePoi, settings),
                StatusConfidence = choice.Confidence, ClusterId = clusters.GetValueOrDefault(o.PoleId),
                DetectedAt = o.ObservedAt, CreatedAt = now, UpdatedAt = now,
                ConfirmedBy = ActorId, ConfirmedAt = now };
            db.Add(fault);
            audit.Record(new(now, AuditActorKind.Cv, null, null, o.CommuneId, AuditEntityType.Fault, faultId,
                AuditAction.Created, null, new { fault.FaultId, fault.PoleId, fault.FaultType, fault.FaultStatus,
                    fault.Severity, fault.DataSource, fault.OriginObservationId, fault.DetectionModelVersion, fault.ClusterId, run.RunId,
                    fault.ConfirmedBy, fault.ConfirmedAt }));
            await db.SaveChangesAsync(ct);
        }
        await JoinOpenLampFaults(clusters, sweep.DataSource, run.RunId, now, ct);
    }

    // SQL is constructed exclusively from the server's immutable prefixed-ID specification.
    private Task<string> NewId(PrefixedIdSpec spec, CancellationToken ct)
    {
        var sql = $"SELECT {spec.DefaultValueSql} AS \"Value\"";
        return db.Database.SqlQueryRaw<string>(sql).SingleAsync(ct);
    }

    /// <summary>
    /// SF-3: one <c>segment_outage</c> per run of dark poles along a segment. Returns the cluster of every member pole.
    /// </summary>
    /// <remarks>
    /// Read off the statuses just published, in the order the RUN froze (its GIS snapshot) — never today's geometry, and never
    /// the list of lamp faults, which leaves out a pole whose newer status was kept. A chain that overlaps or touches an open
    /// outage of the same segment and <c>data_source</c> (one of its poles, or of the two poles next to it, already carries
    /// that cluster) joins it; any other chain is a new cause. The cluster
    /// keeps the rule's version and the N in force, so the grouping can be derived again after the setting changes.
    /// </remarks>
    private async Task<Dictionary<string, string>> RaiseSegmentOutages(SurveySweep sweep, SurveyProcessingRun run,
        Dictionary<string, Pole> poles, string? modelVersion, DateTime now, CancellationToken ct)
    {
        var clusters = new Dictionary<string, string>();
        var snapshot = SegmentOutageRules.Poles(run.GisSnapshot);
        if (snapshot.Length == 0) return clusters;
        var ids = snapshot.Where(p => poles.TryGetValue(p.PoleId, out var pole) && pole.RetiredAt == null).Select(p => p.PoleId).ToArray();
        var statuses = await db.Set<PoleCurrentStatus>().AsNoTracking().Where(s => ids.Contains(s.PoleId))
            .Select(s => new { s.PoleId, s.FixtureStatus, s.LastSweepId, s.LastRunId, s.LastEvaluatedAt }).ToArrayAsync(ct);
        var publishedNow = statuses.Where(s => s.LastSweepId == sweep.SweepId && s.LastRunId == run.RunId)
            .ToDictionary(s => s.PoleId, s => s.LastEvaluatedAt);
        var minPoles = (await SystemSettingValues.ReadAsync(db, ct)).SegmentOutageMinPoles;
        var chains = SegmentOutageRules.Chains(snapshot, statuses.ToDictionary(s => s.PoleId, s => s.FixtureStatus),
            publishedNow.Keys.ToHashSet(), minPoles);
        if (chains.Length == 0) return clusters;
        if (modelVersion is null) throw Error("SURVEY_MODEL_MISSING", HttpStatusCode.Conflict);
        var ruleVersion = await SurveyProcessor.AssemblyHash(ct);
        var (_, registered) = await ArtifactRegistry.EnsureAsync(db, ArtifactComponents.ClusteringAlgorithm, ruleVersion, ruleVersion, "{}", ct);
        if (registered != ruleVersion) throw Error("ARTIFACT_VERSION_CONFLICT", HttpStatusCode.Conflict);
        var open = FaultStatusSets.Open.ToArray();
        // One ordered lock over every open fault this can read or change — the outages of these segments and the faults on
        // the member poles — so a review closing one of them waits, and no later lock is taken out of fault_id order.
        var segmentIds = chains.Select(c => c.SegmentId).Distinct().ToArray();
        var memberIds = chains.SelectMany(c => c.Members).Select(m => m.PoleId).ToArray();
        await FaultLocks.LockAsync(db, await db.Set<Fault>().Where(f => f.DataSource == sweep.DataSource && open.Contains(f.FaultStatus)
            && (f.FaultType == FaultType.SegmentOutage && segmentIds.Contains(f.SegmentId)
                || f.PoleId != null && memberIds.Contains(f.PoleId))).Select(f => f.FaultId).ToArrayAsync(ct), ct);
        foreach (var chain in chains)
        {
            var segment = await db.Set<RoadSegment>().AsNoTracking().SingleOrDefaultAsync(s => s.SegmentId == chain.SegmentId, ct);
            if (segment is null)
            {
                // The sweep is visible only with every segment still ON its work order in scope, and CoversWholeRun looks at
                // the poles' communes. A snapshot segment since taken off the order can therefore be out of scope here. The
                // outage belongs to the segment's commune: refuse, rather than publish the lamp faults and lose their cause.
                if (await db.Set<RoadSegment>().IgnoreQueryFilters().AnyAsync(s => s.SegmentId == chain.SegmentId, ct))
                    throw Error("COMMUNE_FORBIDDEN", HttpStatusCode.Forbidden);
                continue; // Deleted since the run: nowhere to hang an outage.
            }
            var members = chain.Members.Select(m => m.PoleId).ToArray();
            var near = members.Concat(chain.Neighbours).ToArray();
            var clusterId = await db.Set<Fault>().Where(f => f.SegmentId == chain.SegmentId && f.FaultType == FaultType.SegmentOutage
                    && f.DataSource == sweep.DataSource && f.ClusterId != null && open.Contains(f.FaultStatus)
                    && db.Set<Fault>().Any(m => m.ClusterId == f.ClusterId && m.PoleId != null && near.Contains(m.PoleId)))
                .OrderBy(f => f.CreatedAt).ThenBy(f => f.FaultId.Length).ThenBy(f => f.FaultId)
                .Select(f => f.ClusterId).FirstOrDefaultAsync(ct);
            if (clusterId is null)
            {
                clusterId = await NewId(PrefixedIds.FaultCluster, ct);
                var faultId = await NewId(PrefixedIds.Fault, ct);
                var (lat, lng) = chain.Location;
                db.Add(new FaultCluster { ClusterId = clusterId, SegmentId = segment.SegmentId, CommuneId = segment.CommuneId,
                    ClusteredAt = now, ClusteringModelVersion = ruleVersion, MinMembers = minPoles, CreatedAt = now });
                // No pole, so no origin observation (ck_fault_observation_source) and no single CV confidence: the
                // evidence is the member lamp faults that carry this cluster, and the audit record below.
                var fault = new Fault { FaultId = faultId, CommuneId = segment.CommuneId, SegmentId = segment.SegmentId, Lat = lat, Lng = lng,
                    FaultType = FaultType.SegmentOutage, FaultStatus = FaultStatus.Detected, SourceChannel = SourceChannel.Cv,
                    DataSource = sweep.DataSource, DetectionModelVersion = $"{modelVersion}+{ruleVersion}", ClusterId = clusterId,
                    Severity = options.Value.SegmentOutageSeverity,
                    DetectedAt = members.Where(publishedNow.ContainsKey).Min(id => publishedNow[id]) ?? now, CreatedAt = now, UpdatedAt = now };
                db.Add(fault);
                audit.Record(new(now, AuditActorKind.Cv, null, null, segment.CommuneId, AuditEntityType.Fault, faultId,
                    AuditAction.Created, null, new { fault.FaultId, fault.SegmentId, fault.FaultType, fault.FaultStatus, fault.Severity,
                        fault.DataSource, fault.DetectionModelVersion, fault.ClusterId, run.RunId, min_poles = minPoles, pole_ids = members,
                        chainage_from_m = chain.Members[0].ChainageM, chainage_to_m = chain.Members[^1].ChainageM,
                        // Grouped along the road, not the circuit: how many members have a confirmed feeder says how far to trust it.
                        verified_feeder_poles = members.Count(id => poles[id].FeederSource == TopologySource.Verified) }));
                await db.SaveChangesAsync(ct);
            }
            foreach (var member in members) clusters[member] = clusterId;
        }
        return clusters;
    }

    /// <summary>An open lamp fault that predates the outage on a member pole joins its cluster; one already in a cluster stays there.</summary>
    private async Task JoinOpenLampFaults(Dictionary<string, string> clusters, DataSource source, long runId, DateTime now, CancellationToken ct)
    {
        if (clusters.Count == 0) return;
        var members = clusters.Keys.ToArray();
        var open = FaultStatusSets.Open.ToArray();
        FaultType[] lamp = [FaultType.LampOut, FaultType.LampDim];
        var ids = await db.Set<Fault>().Where(f => f.PoleId != null && members.Contains(f.PoleId) && f.ClusterId == null
            && f.DataSource == source && open.Contains(f.FaultStatus) && lamp.Contains(f.FaultType)).Select(f => f.FaultId).ToArrayAsync(ct);
        await FaultLocks.LockAsync(db, ids, ct);
        foreach (var id in ids)
        {
            // Read after the lock: a review may have closed or clustered it while this accept waited.
            var fault = await db.Set<Fault>().SingleAsync(f => f.FaultId == id, ct);
            await db.Entry(fault).ReloadAsync(ct);
            if (fault.ClusterId is not null || !FaultStatusSets.IsOpen(fault.FaultStatus)) continue;
            fault.ClusterId = clusters[fault.PoleId!];
            fault.UpdatedAt = now;
            audit.Record(new(now, AuditActorKind.Cv, null, null, fault.CommuneId, AuditEntityType.Fault, fault.FaultId,
                AuditAction.DetailsChanged, new { cluster_id = (string?)null }, new { fault.ClusterId, run_id = runId }));
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task BuildBaselines(SurveySweep sweep, SurveyProcessingRun run, PoleObservation[] current, DateTime now, CancellationToken ct)
    {
        var poleId = current[0].PoleId;
        var fixture = await db.Set<Fixture>().AsNoTracking().Where(f => f.PoleId == poleId && f.RemovedDate == null)
            .NewestFirst().FirstOrDefaultAsync(ct);
        var candidates = await db.Set<PoleObservation>().Include(o => o.Pass).Include(o => o.Run)
            .Where(o => o.PoleId == poleId && o.DataSource == sweep.DataSource
                && db.Set<SurveySweep>().Any(s => s.SweepId == o.Run.SweepId && s.Status == SweepStatus.Accepted && s.AcceptedRunId == o.RunId)
                && db.Set<LuminanceHistory>().Any(h => h.PoleId == poleId && h.RunId == o.RunId && h.ClassifiedAs != FixtureStatus.Unknown))
            .ToArrayAsync(ct);
        int version = await db.Set<LuminanceBaseline>().Where(b => b.PoleId == poleId).Select(b => (int?)b.Version).MaxAsync(ct) ?? 0;
        foreach (var direction in current.Where(SurveyPublicationRules.Eligible).Select(o => o.Pass.Direction).Distinct())
        {
            if (!SurveyPublicationRules.Members(current, direction, fixture?.InstallDate).Any()) continue;
            var members = SurveyPublicationRules.Members(candidates.Concat(current).DistinctBy(o => o.ObservationId),
                direction, fixture?.InstallDate).ToArray();
            var value = SurveyPublicationRules.Median(members, direction, options.Value.BaselineMinimumMembers);
            if (value is null) continue;
            var baseline = new LuminanceBaseline { PoleId = poleId, CommuneId = current[0].CommuneId,
                FixtureId = fixture?.FixtureId, Version = ++version, DataSource = sweep.DataSource, Direction = direction, Value = value.Value,
                MemberCount = members.Length, AlgorithmVersionId = run.ClassificationVersionId ?? run.AlgorithmVersionId,
                CreatedAt = now, CreatedBy = ActorId };
            db.Add(baseline);
            db.AddRange(members.Select(o => new BaselineMember { Baseline = baseline, ObservationId = o.ObservationId }));
        }
    }

    private static ReviewSweepResponse Response(SurveySweep s) => new(s.SweepId, s.Status, s.AcceptedRunId, s.ReviewedBy, s.ReviewedAt, s.ReviewNote, s.Version);
    private static LuxMapException Error(string code, HttpStatusCode status) => new(code, status, code.Replace('_', ' '));
}
