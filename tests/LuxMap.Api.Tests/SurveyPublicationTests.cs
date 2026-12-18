using System.Net;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Citizen;
using LuxMap.Modules.Citizen.Entities;
using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Map.Features;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Modules.Survey.Entities;
using LuxMap.Modules.Survey.Processing.Frames;
using LuxMap.Modules.Survey.Review;
using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Settings;
using LuxMap.Persistence.Versions;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using LuxMap.Shared.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetTopologySuite.Geometries;
using Npgsql;

namespace LuxMap.Api.Tests;

/// <summary>PostGIS suite, compiled here only. Claude runs it on the migrated test database.</summary>
[Collection(nameof(AssetDatabaseCollection))]
public sealed class SurveyPublicationTests(AssetImportFixture factory) : IAsyncLifetime
{
    private NpgsqlDataSource source = null!;
    private ModuleAssemblyCatalog catalog = null!;
    private string a = null!, b = null!, road = null!, order = null!, user = null!;
    /// <summary>BE-27: a second manager who reviews, so the person holding the order is someone else to tell.</summary>
    private string reviewer = null!;
    private string[] poles = [];
    private long algorithm, clock, model, extractor;
    private readonly ObjectSpy objects = new();
    private sealed class Scope(string[] ids) : ICommuneScopeAccessor { public CommuneScope ScopeValue => CommuneScope.ForCommunes(ids); CommuneScope ICommuneScopeAccessor.Scope => ScopeValue; }
    private sealed class Actor(string id) : ICurrentActorAccessor { public string? UserId => id; public UserRole? Role => UserRole.Manager; }
    private sealed class Correlation : ICorrelationIdAccessor { public string CorrelationId => "survey-publication-test"; }
    private LuxMapDbContext Db(string[]? ids = null, Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? interceptor = null)
    {
        var builder = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(builder, source);
        if (interceptor is not null) builder.AddInterceptors(interceptor);
        return new(builder.Options, catalog, new Scope(ids ?? [a, b]), new Actor(user));
    }
    private SurveyReviewService Service(LuxMapDbContext db, string[]? ids = null, string? actor = null) => new(db, new Actor(actor ?? user),
        new Scope(ids ?? [a, b]), new AuditTrail(db, new Correlation()), objects, Options.Create(new SurveyReviewOptions()));

    public async Task InitializeAsync()
    {
        catalog = factory.Services.GetRequiredService<ModuleAssemblyCatalog>(); source = factory.Services.GetRequiredService<NpgsqlDataSource>();
        await using var db = Db([]); using var seed = db.EnterUnscopedSystemWriteBackdoor();
        var communes = new[] { new AdministrativeUnit { Name = "publication A" }, new AdministrativeUnit { Name = "publication B" } };
        db.AddRange(communes); await db.SaveChangesAsync(); a = communes[0].CommuneId; b = communes[1].CommuneId;
        var person = new AppUser { Username = "review" + Guid.NewGuid().ToString("N"), Email = Guid.NewGuid() + "@example.invalid",
            FullName = "Test manager", PasswordHash = "unused", PasswordAlgorithm = "pbkdf2-aspnetcore-v3", PasswordSetAt = DateTime.UtcNow, Role = UserRole.Manager };
        db.Add(person); await db.SaveChangesAsync(); user = person.UserId;
        var second = new AppUser { Username = "review" + Guid.NewGuid().ToString("N"), Email = Guid.NewGuid() + "@example.invalid",
            FullName = "Second manager", PasswordHash = "unused", PasswordAlgorithm = "pbkdf2-aspnetcore-v3", PasswordSetAt = DateTime.UtcNow, Role = UserRole.Manager };
        db.Add(second); await db.SaveChangesAsync(); reviewer = second.UserId;
        var segment = new RoadSegment { CommuneId = a, SegmentName = "Survey publication", RoadClass = RoadClass.InterVillage,
            DataSource = DataSource.Simulated, LengthM = 100, Geom = new LineString([new(108,16), new(108.001,16)]) { SRID = 4326 } };
        db.Add(segment); await db.SaveChangesAsync(); road = segment.SegmentId;
        var assets = new[] { new Pole { CommuneId = a, SegmentId = road, DataSource = DataSource.Simulated, NearSensitivePoi = true, Geom = new Point(108,16) { SRID = 4326 } },
            new Pole { CommuneId = b, SegmentId = road, DataSource = DataSource.Simulated, Geom = new Point(108.001,16) { SRID = 4326 } } };
        db.AddRange(assets); await db.SaveChangesAsync(); poles = assets.Select(p => p.PoleId).ToArray();
        var wo = new WorkOrder { CommuneId = a, CreatedBy = user, AssignedTo = user, AssignedAt = DateTime.UtcNow, TaskKind = TaskKind.Survey,
            WoStatus = WorkOrderStatus.InProgress, Title = "Survey", StartedAt = DateTime.UtcNow };
        db.Add(wo); await db.SaveChangesAsync(); order = wo.WorkOrderId;
        db.Add(new WorkOrderSegment { WorkOrderId = order, CommuneId = a, SegmentId = road });
        var versions = new[] { "association_algorithm", "clock_algorithm", "cv_model", "frame_extractor" }.Select(c => new ArtifactVersion
            { Component = c, Version = Guid.NewGuid().ToString("N"), ArtifactHash = new('a', 64), CreatedAt = DateTime.UtcNow }).ToArray();
        db.AddRange(versions); await db.SaveChangesAsync();
        algorithm = versions[0].VersionId; clock = versions[1].VersionId; model = versions[2].VersionId; extractor = versions[3].VersionId;
    }

    private sealed record Capture(string Id, long Run, uint Version, string Frame, DateTime At);
    private async Task<Capture> Plant(int day, double lux = 100, string state = "on", string direction = "forward", bool halfCovered = false, string? alsoTouches = null, string? workOrder = null, double threshold = .8)
    {
        await using var db = Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
        var at = DateTime.UnixEpoch.AddDays(20000 + day);
        var sweep = new SurveySweep { WorkOrderId = workOrder ?? order, CommuneId = a, CapturedBy = user, ClientOpId = Guid.NewGuid(), BootSessionId = Guid.NewGuid(),
            CreateRequestHash = new('a',64), UtcAnchor = at, EndedElapsedNs = 10_000_000_000L, DataSource = DataSource.Simulated,
            Status = SweepStatus.AwaitingReview, ProcessingStatus = SweepProcessingStatus.Succeeded };
        db.Add(sweep); await db.SaveChangesAsync();
        var run = new SurveyProcessingRun { SweepId = sweep.SweepId, CommuneId = a, Attempt = 1, LeaseOwner = Guid.NewGuid(),
            LeaseExpiresAt = at.AddMinutes(1), InputHash = new('b',64),
            SettingsSnapshot = System.Text.Json.JsonSerializer.Serialize(new { frames = new { dim_threshold_ratio = threshold } }), GisSnapshot = System.Text.Json.JsonSerializer.Serialize(new {
                communes = alsoTouches is null ? new[] { a, b } : new[] { a, b, alsoTouches },
                poles = poles.Select((id, i) => new { pole_id = id, commune_id = i == 0 ? a : b }) }),
            AlgorithmVersionId = algorithm, ClockVersionId = clock, ModelVersionId = model, ExtractorVersionId = extractor,
            ResultState = "succeeded", Stage = "complete", StartedAt = at, FinishedAt = at.AddSeconds(10) };
        db.Add(run);
        var clip = new SurveyVideoClip { SweepId = sweep.SweepId, ClipNo = 0, ObjectKey = "test", Sha256 = new('c',64), ByteCount = 4, ContentType = "video/mp4", StoredAt = at };
        db.Add(clip); await db.SaveChangesAsync();
        var frame = new SurveyFrame { SweepId = sweep.SweepId, ClipId = clip.ClipId, ExtractorVersionId = extractor, ObjectKey = "original",
            ThumbnailKey = "thumb", Sha256 = new('d',64), ByteCount = 4, ThumbnailBytes = 4, Width = 1, Height = 1, DataSource = DataSource.Simulated };
        var pass = new SurveyPass { Run = run, SegmentId = road, Direction = direction, FromFraction = direction == "forward" ? 0 : 1,
            ToFraction = direction == "forward" ? 1 : 0, EndElapsedNs = 10_000_000_000L, QualityFlags = "{}" };
        db.AddRange(frame, pass); await db.SaveChangesAsync();
        for (int i = 0; i < (halfCovered ? 1 : poles.Length); i++)
        {
            var baseline = await new SurveyBaselineLookup(db).FindAsync(new(poles[i], direction, sweep.SweepId, at, DataSource.Simulated), default);
            var cv = i == 0 ? state : "off";
            var classification = FrameClassification.Classify(new(cv, .95, frame.FrameId, 1, "associated"), lux, baseline?.Value, [], threshold);
            db.Add(new PoleObservation { Run = run, Pass = pass, PoleId = poles[i], CommuneId = i == 0 ? a : b, DataSource = DataSource.Simulated,
                ObservedAt = at.AddSeconds(5), ObservedElapsedNs = 5_000_000_000L, PeakAtElapsedNs = 5_000_000_000L, PeakLux = lux,
                AssociationConfidence = .9, CvState = cv, CvConfidence = .95, RepresentativeFrameId = frame.FrameId,
                ClassifiedAs = classification.Status, BaselineRatio = classification.BaselineRatio, BaselineId = baseline?.Id, BaselineValue = baseline?.Value,
                DimEvaluationEligible = classification.DimEvaluationEligible, QualityFlags = "[]", ReasonCodes = System.Text.Json.JsonSerializer.Serialize(classification.Reasons) });
        }
        await db.SaveChangesAsync(); return new(sweep.SweepId, run.RunId, sweep.Version, frame.FrameId, at);
    }
    private async Task<ReviewSweepResponse> Accept(Capture c, Guid? operation = null)
    {
        await using var db = Db(); return await Service(db).Review(c.Id, new(operation ?? Guid.NewGuid(), c.Run, "accept", null, c.Version), default);
    }

    [Fact]
    public async Task A_retired_pole_stays_in_the_old_run_but_is_skipped_when_publishing_and_in_new_survey_candidates()
    {
        var capture = await Plant(1, state: "off");
        string snapshot;
        await using (var db = Db())
        {
            snapshot = await db.Set<SurveyProcessingRun>().Where(r => r.RunId == capture.Run).Select(r => r.GisSnapshot).SingleAsync();
            // Isolate publication from the HTTP blocker's separate tests: the old run already exists at retirement.
            using var seed = db.EnterUnscopedSystemWriteBackdoor();
            var pole = await db.Set<Pole>().SingleAsync(p => p.PoleId == poles[0]);
            pole.RetiredAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        await Accept(capture);
        await using (var db = Db())
        {
            Assert.False(await db.Set<LuminanceHistory>().AnyAsync(h => h.PoleId == poles[0]));
            Assert.False(await db.Set<LuminanceBaseline>().AnyAsync(h => h.PoleId == poles[0]));
            Assert.False(await db.Set<PoleCurrentStatus>().AnyAsync(h => h.PoleId == poles[0]));
            Assert.False(await db.Set<Fault>().AnyAsync(h => h.PoleId == poles[0]));
            Assert.True(await db.Set<Fault>().AnyAsync(h => h.PoleId == poles[1]));
            Assert.Equal(2, await db.Set<PoleObservation>().CountAsync(o => o.RunId == capture.Run));
            Assert.Equal(snapshot, await db.Set<SurveyProcessingRun>().Where(r => r.RunId == capture.Run).Select(r => r.GisSnapshot).SingleAsync());
            var audits = await db.Set<AuditEvent>().Where(e => e.EntityId == capture.Id).ToArrayAsync();
            Assert.Contains(audits, e => e.AfterState?.Contains("pole_retired", StringComparison.Ordinal) == true);
            var candidates = await LuxMap.Modules.Survey.Processing.SurveyChainageQuery.Poles(db, [road], [a, b], "simulated",
                new LuxMap.Modules.Survey.Processing.SurveyProcessingOptions(), default);
            Assert.DoesNotContain(candidates, p => p.PoleId == poles[0]);
            Assert.Contains(candidates, p => p.PoleId == poles[1]);
        }
    }

    [Fact]
    public async Task Accept_publishes_all_communes_audits_faults_and_preserves_the_order_then_retry_is_idempotent()
    {
        var c = await Plant(1, state: "off"); var operation = Guid.NewGuid();
        var first = await Accept(c, operation); var retry = await Accept(c, operation);
        Assert.Equal(first, retry);
        await using var db = Db();
        Assert.Equal(2, await db.Set<LuminanceHistory>().CountAsync(h => h.SweepId == c.Id));
        Assert.Equal(2, await db.Set<PoleCurrentStatus>().CountAsync(h => h.LastSweepId == c.Id));
        var faults = await db.Set<Fault>().Where(f => poles.Contains(f.PoleId!)).ToArrayAsync(); Assert.Equal(2, faults.Length);
        Assert.All(faults, f => { Assert.Equal(SourceChannel.Cv, f.SourceChannel); Assert.NotNull(f.OriginObservationId); Assert.NotNull(f.DetectionModelVersion); Assert.Null(f.PriorityScore); });
        Assert.Equal(Severity.High, faults.Single(f => f.PoleId == poles[0]).Severity);
        Assert.Equal(2, await db.Set<AuditEvent>().CountAsync(e => e.ActorKind == AuditActorKind.Cv && e.EntityType == AuditEntityType.Fault && (e.CommuneId == a || e.CommuneId == b)));
        Assert.Equal(WorkOrderStatus.InProgress, (await db.Set<WorkOrder>().SingleAsync(w => w.WorkOrderId == order)).WoStatus);
        Assert.All(await db.Set<LuminanceHistory>().Where(h => h.SweepId == c.Id).ToArrayAsync(), h => Assert.Equal(c.At.AddSeconds(5), h.EvaluatedAt));
    }

    [Fact]
    public async Task Survey_publication_after_unassigning_a_pole_keeps_the_old_snapshot_and_nullable_fault()
    {
        var capture = await Plant(1, state: "off");
        string snapshot;
        await using (var db = Db())
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            snapshot = await db.Set<SurveyProcessingRun>().Where(r => r.RunId == capture.Run).Select(r => r.GisSnapshot).SingleAsync();
            var pole = await db.Set<Pole>().SingleAsync(p => p.PoleId == poles[0]);
            pole.SegmentId = null; await db.SaveChangesAsync();
        }
        await Accept(capture);
        await using (var db = Db())
        {
            var fault = await db.Set<Fault>().SingleAsync(f => f.PoleId == poles[0]);
            Assert.Null(fault.SegmentId);
            Assert.Equal(a, fault.CommuneId);
            Assert.Equal(DataSource.Simulated, fault.DataSource);
            Assert.Equal(SourceChannel.Cv, fault.SourceChannel);
            Assert.NotNull(fault.OriginObservationId);
            Assert.Single(await db.Set<AuditEvent>().Where(e => e.EntityType == AuditEntityType.Fault && e.EntityId == fault.FaultId).ToArrayAsync());
            var history = await db.Set<LuminanceHistory>().SingleAsync(h => h.PoleId == poles[0] && h.SweepId == capture.Id);
            var pole = await db.Set<Pole>().SingleAsync(p => p.PoleId == poles[0]);
            using (db.EnterUnscopedSystemWriteBackdoor())
            {
                pole.SegmentId = road; await db.SaveChangesAsync();
            }
            db.ChangeTracker.Clear();
            Assert.Null((await db.Set<Fault>().SingleAsync(f => f.FaultId == fault.FaultId)).SegmentId);
            Assert.Equal(snapshot, await db.Set<SurveyProcessingRun>().Where(r => r.RunId == capture.Run).Select(r => r.GisSnapshot).SingleAsync());
            var preserved = await db.Set<LuminanceHistory>().SingleAsync(h => h.PoleId == poles[0] && h.SweepId == capture.Id);
            Assert.Equal(history.ClassifiedAs, preserved.ClassifiedAs);
            Assert.Equal(history.RunId, preserved.RunId);
        }
    }

    [Fact]
    public async Task Late_and_equal_capture_only_add_history_and_do_not_create_historical_faults()
    {
        var late = await Plant(1, state: "off"); var newer = await Plant(2); var equal = await Plant(2, state: "off");
        await Accept(newer); await Accept(late); await Accept(equal);
        await using var db = Db();
        var current = await db.Set<PoleCurrentStatus>().SingleAsync(p => p.PoleId == poles[0]);
        Assert.Equal(newer.Id, current.LastSweepId); Assert.Equal(FixtureStatus.Normal, current.FixtureStatus);
        Assert.False(await db.Set<Fault>().AnyAsync(f => f.PoleId == poles[0]));
        Assert.Equal(6, await db.Set<LuminanceHistory>().CountAsync(h => poles.Contains(h.PoleId)));
    }

    [Fact]
    public async Task Existing_open_effective_type_suppresses_duplicate_and_normal_does_not_close_fault()
    {
        await Accept(await Plant(1, state: "off"));
        await using (var setup = Db())
        {
            using var seed = setup.EnterUnscopedSystemWriteBackdoor();
            var existing = await setup.Set<Fault>().SingleAsync(f => f.PoleId == poles[0]);
            existing.FaultType = FaultType.LampDim; existing.OverrideFaultType = FaultType.LampOut;
            await setup.SaveChangesAsync();
        }
        await Accept(await Plant(2, state: "off")); await Accept(await Plant(3));
        await using var db = Db(); Assert.Equal(2, await db.Set<Fault>().CountAsync(f => poles.Contains(f.PoleId!)));
        Assert.All(await db.Set<Fault>().Where(f => poles.Contains(f.PoleId!)).ToArrayAsync(), f => Assert.Equal(FaultStatus.Confirmed, f.FaultStatus));
    }

    [Fact]
    public async Task Concurrent_different_decisions_have_exactly_one_winner()
    {
        var c = await Plant(1);
        async Task<bool> Try(string decision)
        {
            await using var db = Db();
            try { await Service(db).Review(c.Id, new(Guid.NewGuid(), c.Run, decision, "review", c.Version), default); return true; }
            catch (LuxMapException e) when (e.StatusCode == HttpStatusCode.Conflict) { return false; }
        }
        var outcomes = await Task.WhenAll(Try("accept"), Try("return")); Assert.Single(outcomes, x => x);
    }

    [Fact]
    public async Task Missing_commune_refuses_review_and_thumbnail_before_object_access()
    {
        var c = await Plant(1); await using var db = Db([a]); var service = Service(db, [a]);
        var review = await Assert.ThrowsAsync<LuxMapException>(() => service.Review(c.Id, new(Guid.NewGuid(), c.Run, "accept", null, c.Version), default));
        Assert.Equal(HttpStatusCode.Forbidden, review.StatusCode);
        var thumbnail = await Assert.ThrowsAsync<LuxMapException>(() => service.Thumbnail(c.Frame, default));
        Assert.Equal(HttpStatusCode.NotFound, thumbnail.StatusCode); Assert.Equal(0, objects.Reads);
    }

    [Fact]
    public async Task Return_requires_note_and_publishes_nothing()
    {
        var c = await Plant(1); await using var db = Db(); var service = Service(db);
        var invalid = await Assert.ThrowsAsync<LuxMapException>(() => service.Review(c.Id, new(Guid.NewGuid(), c.Run, "return", " ", c.Version), default));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var result = await service.Review(c.Id, new(Guid.NewGuid(), c.Run, "return", "Capture again", c.Version), default);
        Assert.Equal(SweepStatus.Returned, result.Status); Assert.Null(result.AcceptedRunId);
        Assert.False(await db.Set<LuminanceHistory>().AnyAsync(h => h.SweepId == c.Id));
        Assert.False(await db.Set<PoleCurrentStatus>().AnyAsync(h => poles.Contains(h.PoleId)));
        // The reviewer here also holds the order and filmed it: nobody is told about their own decision.
        Assert.False(await db.Set<Notification>().IgnoreQueryFilters().AnyAsync(n => n.EntityId == c.Id));
    }

    [Fact]
    public async Task Return_by_another_manager_tells_the_person_holding_the_order_once()
    {
        var c = await Plant(1); await using var db = Db();
        await Service(db, actor: reviewer).Review(c.Id, new(Guid.NewGuid(), c.Run, "return", "Quay lại đoạn cuối", c.Version), default);

        var notice = Assert.Single(await db.Set<Notification>().IgnoreQueryFilters().Where(n => n.EntityId == c.Id).ToListAsync());
        Assert.Equal((user, NotificationType.SurveyReturned, NotificationEntityType.SurveySweep, a),
            (notice.RecipientUserId, notice.Type, notice.EntityType, notice.CommuneId));
        Assert.Equal($"Phiếu {order}. Lý do: Quay lại đoạn cuối", notice.Body);
    }

    [Fact]
    public async Task A_corrected_pole_blocks_accept_but_not_return()
    {
        var c = await Plant(1);
        await using (var edit = Db())
        {
            var pole = await edit.Set<Pole>().SingleAsync(p => p.PoleId == poles[0]);
            pole.DataSource = DataSource.CalibrationRig; await edit.SaveChangesAsync();
        }
        await using var db = Db(); var service = Service(db);
        var accept = await Assert.ThrowsAsync<LuxMapException>(() => service.Review(c.Id, new(Guid.NewGuid(), c.Run, "accept", null, c.Version), default));
        Assert.Equal(("SURVEY_SCOPE_CHANGED", HttpStatusCode.Conflict), (accept.Code, accept.StatusCode));
        db.ChangeTracker.Clear();
        var returned = await service.Review(c.Id, new(Guid.NewGuid(), c.Run, "return", "Pole data source was corrected", c.Version), default);
        Assert.Equal(SweepStatus.Returned, returned.Status);
        Assert.False(await db.Set<LuminanceHistory>().AnyAsync(h => h.SweepId == c.Id));
    }

    [Fact]
    public async Task Accepted_simulated_captures_build_median_then_next_capture_can_be_dim_or_normal_without_self_scoring()
    {
        var captures = new[] { await Plant(1, 100), await Plant(2, 110), await Plant(3, 90) };
        foreach (var c in captures) await Accept(c);
        await using (var db = Db())
        {
            var baseline = await db.Set<LuminanceBaseline>().SingleAsync(baseline => baseline.PoleId == poles[0]);
            Assert.Equal(100, baseline.Value); Assert.Equal(3, baseline.MemberCount);
            Assert.Equal(3, await db.Set<BaselineMember>().CountAsync(m => m.BaselineId == baseline.BaselineId));
            var lookup = new SurveyBaselineLookup(db);
            Assert.Null(await lookup.FindAsync(new(poles[0], "forward", captures[2].Id, captures[2].At.AddDays(20), DataSource.Simulated), default));
            Assert.Null(await lookup.FindAsync(new(poles[0], "reverse", "other", captures[2].At.AddDays(20), DataSource.Simulated), default));
            Assert.Null(await lookup.FindAsync(new(poles[0], "forward", "other", captures[1].At, DataSource.Simulated), default));
        }
        var dim = await Plant(4, 50); var normal = await Plant(5, 100);
        await Accept(dim); await Accept(normal);
        await using var verify = Db();
        var histories = await verify.Set<LuminanceHistory>().Where(h => h.PoleId == poles[0] && (h.SweepId == dim.Id || h.SweepId == normal.Id)).ToArrayAsync();
        Assert.All(histories, h => { Assert.True(h.DimEvaluationEligible); Assert.NotNull(h.BaselineId); });
        Assert.Equal(FixtureStatus.Dim, histories.Single(h => h.SweepId == dim.Id).ClassifiedAs);
        Assert.Equal(FixtureStatus.Normal, histories.Single(h => h.SweepId == normal.Id).ClassifiedAs);
        Assert.Single(await verify.Set<Fault>().Where(f => f.PoleId == poles[0] && f.FaultType == FaultType.LampDim).ToArrayAsync());
    }

    [Fact]
    public async Task Result_page_exposes_stored_baseline_and_thumbnail_is_proxy_stream()
    {
        var c = await Plant(1); await using var db = Db();
        var page = await Service(db).Results(c.Id, null, PageRequest.Create(1, 1), default);
        Assert.Equal(2, page.Total); Assert.Single(page.Items);
        await using var stream = await Service(db).Thumbnail(c.Frame, default); Assert.Equal(1, objects.Reads); Assert.Equal(4, stream.Length);
    }

    [Fact]
    public async Task Wrong_run_stale_version_and_changed_retry_body_are_conflicts()
    {
        var c = await Plant(1); var other = await Plant(2);
        await using (var db = Db())
        {
            var error = await Assert.ThrowsAsync<LuxMapException>(() => Service(db).Review(c.Id, new(Guid.NewGuid(), other.Run, "accept", null, c.Version), default));
            Assert.Equal("INVALID_REVIEW_RUN", error.Code);
        }
        await using (var db = Db())
        {
            var error = await Assert.ThrowsAsync<LuxMapException>(() => Service(db).Review(c.Id, new(Guid.NewGuid(), c.Run, "accept", null, c.Version + 1), default));
            Assert.Equal("VERSION_CONFLICT", error.Code);
        }
        var key = Guid.NewGuid(); await Accept(c, key);
        await using (var db = Db())
        {
            var error = await Assert.ThrowsAsync<LuxMapException>(() => Service(db).Review(c.Id, new(key, c.Run, "return", "changed", c.Version), default));
            Assert.Equal("IDEMPOTENCY_CONFLICT", error.Code);
        }
    }

    [Fact]
    public async Task Baseline_history_and_members_reject_database_mutation()
    {
        foreach (var day in new[] { 1, 2, 3 }) await Accept(await Plant(day));
        await using var db = Db();
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE luminance_baseline SET value = value + 1 WHERE pole_id = {poles[0]}"));
        Assert.Equal("55000", error.SqlState);
        error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM luminance_history WHERE pole_id = {poles[0]}"));
        Assert.Equal("55000", error.SqlState);
        error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM baseline_member WHERE baseline_id IN (SELECT baseline_id FROM luminance_baseline WHERE pole_id = {poles[0]})"));
        Assert.Equal("55000", error.SqlState);
    }

    private sealed class FailFaultSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<Fault>().Any(e => e.State == EntityState.Added))
                throw new InvalidOperationException("Injected failure after publication batch");
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task Failure_after_history_batch_rolls_back_review_status_history_and_faults_together()
    {
        var c = await Plant(1);
        await using (var db = Db(interceptor: new FailFaultSave()))
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).Review(c.Id,
                new(Guid.NewGuid(), c.Run, "accept", null, c.Version), default));
        await using var verify = Db();
        Assert.Equal(SweepStatus.AwaitingReview, (await verify.Set<SurveySweep>().SingleAsync(s => s.SweepId == c.Id)).Status);
        Assert.False(await verify.Set<LuminanceHistory>().AnyAsync(h => h.SweepId == c.Id));
        Assert.False(await verify.Set<PoleCurrentStatus>().AnyAsync(p => poles.Contains(p.PoleId)));
        Assert.False(await verify.Set<Fault>().AnyAsync(f => poles.Contains(f.PoleId!)));
    }

    [Fact]
    public async Task Accepted_dim_sweeps_do_not_move_the_baseline()
    {
        foreach (int day in new[] { 1, 2, 3 }) await Accept(await Plant(day, 100));
        for (int day = 4; day < 12; day++)
        {
            var capture = await Plant(day, day < 9 ? 60 : 70);
            await Accept(capture);
            await using var db = Db();
            Assert.Equal(FixtureStatus.Dim, (await db.Set<LuminanceHistory>().SingleAsync(h => h.SweepId == capture.Id && h.PoleId == poles[0])).ClassifiedAs);
            var baseline = await db.Set<LuminanceBaseline>().SingleAsync(baseline => baseline.PoleId == poles[0]);
            Assert.Equal(100, baseline.Value); Assert.Equal(3, baseline.MemberCount);
        }
    }

    [Fact]
    public async Task Replacing_fixture_invalidates_old_baseline_until_three_new_members()
    {
        async Task<string> Install(int day)
        {
            await using var db = Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
            var date = DateOnly.FromDateTime(DateTime.UnixEpoch.AddDays(20000 + day));
            var old = await db.Set<Fixture>().SingleOrDefaultAsync(f => f.PoleId == poles[0] && f.RemovedDate == null);
            if (old is not null) { old.RemovedDate = date; await db.SaveChangesAsync(); }
            var fixture = new Fixture { PoleId = poles[0], CommuneId = a, InstallDate = date,
                FixtureType = FixtureType.LedRoadLamp, PowerSource = PowerSource.Grid, LampWatt = 100, DataSource = DataSource.Simulated };
            db.Add(fixture); await db.SaveChangesAsync(); return fixture.FixtureId;
        }
        var first = await Install(0);
        foreach (int day in new[] { 1, 2, 3 }) await Accept(await Plant(day, 100));
        var replacement = await Install(4);
        for (int day = 4; day <= 6; day++)
        {
            var capture = await Plant(day, 200);
            await using (var db = Db())
                Assert.Null((await db.Set<PoleObservation>().SingleAsync(o => o.RunId == capture.Run && o.PoleId == poles[0])).BaselineId);
            await Accept(capture);
            await using var verify = Db();
            Assert.Equal(day == 6 ? 1 : 0, await verify.Set<LuminanceBaseline>().CountAsync(baseline => baseline.FixtureId == replacement));
        }
        var next = await Plant(7, 100);
        await using var check = Db();
        var result = await check.Set<PoleObservation>().SingleAsync(o => o.RunId == next.Run && o.PoleId == poles[0]);
        Assert.Equal(FixtureStatus.Dim, result.ClassifiedAs); Assert.Equal(200, result.BaselineValue);
        Assert.True(await check.Set<LuminanceBaseline>().AnyAsync(baseline => baseline.FixtureId == first));
    }

    [Fact]
    public async Task A_pole_with_only_not_observed_history_cannot_be_deleted()
    {
        await Accept(await Plant(1, halfCovered: true));
        await using var db = Db();
        // Untracked, like DeletePoleAsync: the database, not the change tracker, must refuse.
        Assert.Null((await db.Set<LuminanceHistory>().AsNoTracking().SingleAsync(h => h.PoleId == poles[1])).ObservationId);
        Assert.False(await db.Set<PoleObservation>().AnyAsync(o => o.PoleId == poles[1]));
        db.Remove(await db.Set<Pole>().SingleAsync(p => p.PoleId == poles[1]));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, "fk_luminance_history_pole_pole_id"), (postgres.SqlState, postgres.ConstraintName));
    }

    [Fact]
    public async Task Half_covered_sweep_publishes_unknown_for_expected_pole_at_sweep_end()
    {
        await Accept(await Plant(1));
        var capture = await Plant(2, halfCovered: true);
        await Accept(capture);
        await using var db = Db();
        var history = await db.Set<LuminanceHistory>().SingleAsync(h => h.SweepId == capture.Id && h.PoleId == poles[1]);
        Assert.Null(history.ObservationId); Assert.Null(history.PeakLux); Assert.Null(history.CvState);
        Assert.Null(history.BaselineId); Assert.Null(history.BaselineRatio); Assert.Null(history.StatusConfidence);
        Assert.Equal(FixtureStatus.Unknown, history.ClassifiedAs); Assert.Equal(b, history.CommuneId);
        Assert.Equal(capture.At.AddSeconds(10), history.EvaluatedAt); Assert.Equal("[\"not_observed\"]", history.ReasonCodes.Replace(" ", ""));
        var current = await db.Set<PoleCurrentStatus>().SingleAsync(p => p.PoleId == poles[1]);
        Assert.Equal(FixtureStatus.Unknown, current.FixtureStatus); Assert.Null(current.LastSeenAt);
        Assert.Equal(history.EvaluatedAt, current.LastEvaluatedAt); Assert.Equal(capture.Id, current.LastSweepId);
        Assert.Equal(capture.Run, current.LastRunId); Assert.Null(current.StatusConfidence);
        Assert.Single(await db.Set<Fault>().Where(f => f.PoleId == poles[1]).ToArrayAsync()); // Existing fault stays open.
        Assert.False(await db.Set<LuminanceBaseline>().AnyAsync(baseline => baseline.PoleId == poles[1]));
        Assert.Equal(2, await db.Set<LuminanceHistory>().CountAsync(h => h.SweepId == capture.Id));
    }

    [Fact]
    public async Task Late_unobserved_publication_keeps_newer_current_status_but_adds_history()
    {
        var old = await Plant(1, halfCovered: true); var recent = await Plant(2);
        await Accept(recent); await Accept(old);
        await using var db = Db();
        var current = await db.Set<PoleCurrentStatus>().SingleAsync(p => p.PoleId == poles[1]);
        Assert.Equal(recent.Id, current.LastSweepId); Assert.Equal(FixtureStatus.Out, current.FixtureStatus);
        Assert.Equal(FixtureStatus.Unknown, (await db.Set<LuminanceHistory>().SingleAsync(h => h.SweepId == old.Id && h.PoleId == poles[1])).ClassifiedAs);
    }

    [Fact]
    public async Task Unobserved_pole_commune_is_required_for_review_results_and_thumbnail()
    {
        var capture = await Plant(1, halfCovered: true);
        await using var db = Db([a]); var service = Service(db, [a]);
        var error = await Assert.ThrowsAsync<LuxMapException>(() => service.Review(capture.Id,
            new(Guid.NewGuid(), capture.Run, "accept", null, capture.Version), default));
        Assert.Equal("COMMUNE_FORBIDDEN", error.Code);
        error = await Assert.ThrowsAsync<LuxMapException>(() => service.Results(capture.Id, null, PageRequest.Create(1, 10), default));
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        error = await Assert.ThrowsAsync<LuxMapException>(() => service.Thumbnail(capture.Frame, default));
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode); Assert.Equal(0, objects.Reads);
    }

    [Fact]
    public async Task Results_append_one_unobserved_item_and_page_across_the_boundary()
    {
        var capture = await Plant(1, halfCovered: true);
        await using var db = Db(); var service = Service(db);
        var first = await service.Results(capture.Id, null, PageRequest.Create(1, 1), default);
        Assert.Equal(2, first.Total); Assert.NotNull(Assert.Single(first.Items).ObservationId);
        var second = await service.Results(capture.Id, null, PageRequest.Create(2, 1), default);
        var missing = Assert.Single(second.Items);
        Assert.Equal(poles[1], missing.PoleId); Assert.Null(missing.ObservationId); Assert.Null(missing.PassId);
        Assert.Equal(FixtureStatus.Unknown, missing.PublishedAs); Assert.Equal(new[] { "not_observed" }, missing.ReasonCodes);
        Assert.Null(missing.PeakLux); Assert.Null(missing.CvConfidence); Assert.Null(missing.AssociationConfidence);
        Assert.Equal(capture.At.AddSeconds(10), missing.EvaluatedAt);
        var all = await service.Results(capture.Id, null, PageRequest.Create(1, 10), default);
        Assert.Equal(new[] { poles[0], poles[1] }, all.Items.Select(x => x.PoleId));
        Assert.Empty((await service.Results(capture.Id, null, PageRequest.Create(3, 1), default)).Items);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Missing_or_corrected_unobserved_pole_blocks_only_accept(bool deleted)
    {
        var capture = await Plant(1, halfCovered: true);
        await using (var setup = Db())
        {
            using var seed = setup.EnterUnscopedSystemWriteBackdoor();
            var pole = await setup.Set<Pole>().SingleAsync(p => p.PoleId == poles[1]);
            if (deleted) setup.Remove(pole); else pole.DataSource = DataSource.Field;
            await setup.SaveChangesAsync();
        }
        var error = await Assert.ThrowsAsync<LuxMapException>(() => Accept(capture));
        Assert.Equal("SURVEY_SCOPE_CHANGED", error.Code);
        await using var db = Db();
        var returned = await Service(db).Review(capture.Id, new(Guid.NewGuid(), capture.Run, "return", "Correct assets", capture.Version), default);
        Assert.Equal(SweepStatus.Returned, returned.Status);
        Assert.False(await db.Set<LuminanceHistory>().AnyAsync(h => h.SweepId == capture.Id));
    }

    [Fact]
    public async Task Check_rejects_known_history_without_observation()
    {
        var capture = await Plant(1, halfCovered: true);
        await using var db = Db();
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO luminance_history (sweep_id, pole_id, commune_id, run_id, observation_id,
                evaluated_at, cv_state, peak_lux, status_confidence, association_confidence,
                classified_as, dim_evaluation_eligible, data_source, published_at, published_by, reason_codes)
            VALUES ({capture.Id}, {poles[1]}, {b}, {capture.Run}, NULL, {capture.At}, 'on', 100, 0.9, 0,
                'normal', false, 'simulated', {capture.At}, {user}, '[]'::jsonb)
            """));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("ck_luminance_history_unobserved", error.ConstraintName);
    }

    private PoleDetailService Detail(LuxMapDbContext db, string[]? ids = null)
        => new(db, new SurveyMediaAccess(db, new Scope(ids ?? [a, b])),
            new LuxMap.Modules.Assets.Warranty.WarrantyCalendar(new(), TimeProvider.System),
            new LuxMap.Modules.Assets.Maintenance.PoleMaintenanceReader(db,
                new LuxMap.Modules.WorkOrders.PoleMaintenanceLookup(db, new LuxMap.Modules.WorkOrders.WorkOrderPoleService(db))),
            Options.Create(new LuxProtocolOptions()));

    /// <summary>
    /// BE-33 D-4: a point keeps the threshold its run classified it with; the baseline carries the one in force now. A ratio of 0.7
    /// under a run at 0.6 stays <c>normal</c> beside a 0.75 line drawn today — and the front end can tell why.
    /// </summary>
    [Fact]
    public async Task Each_history_point_carries_its_runs_threshold_and_the_baseline_the_current_one()
    {
        foreach (var day in new[] { 1, 2, 3 }) await Accept(await Plant(day, 100));
        await Accept(await Plant(4, 70, threshold: .6));

        await factory.WithSettingAsync(SystemSettingKeys.DimThresholdRatio, .75, async () =>
        {
            await using var db = Db();
            var detail = await Detail(db).GetAsync(poles[0], default);

            Assert.Equal([.8, .8, .8, .6], detail.LuminanceHistory.Select(h => h.DimThresholdRatio));
            var last = detail.LuminanceHistory[^1];
            Assert.Equal((FixtureStatus.Normal, .7), (last.ClassifiedAs, Math.Round(last.BaselineRatio!.Value, 6)));
            Assert.Equal(.75, Assert.Single(detail.LuminanceBaselines).DimThresholdRatio);
        });
    }

    [Fact]
    public async Task Pole_detail_shows_published_history_baseline_status_faults_and_frames()
    {
        var captures = new List<Capture>();
        // One at a time: a capture is classified against the baselines that exist WHEN IT IS PLANTED, so the
        // dim one must come after the three that build the baseline have been accepted.
        foreach (var (day, lux) in new[] { (1, 100d), (2, 110d), (3, 90d), (4, 50d) })
        {
            var capture = await Plant(day, lux);
            await Accept(capture);
            captures.Add(capture);
        }

        await using var db = Db();
        var detail = await Detail(db).GetAsync(poles[0], default);

        // History: oldest first, one point per accepted sweep. The first three have no baseline yet,
        // so no ratio — they are `normal` and not evaluated, not `dim`.
        Assert.Equal(captures.Select(c => c.Id), detail.LuminanceHistory.Select(h => h.SweepId));
        Assert.Equal(captures.Select(c => c.At.AddSeconds(5)), detail.LuminanceHistory.Select(h => h.ObservedAt));
        Assert.All(detail.LuminanceHistory.Take(3), h => { Assert.Null(h.BaselineRatio); Assert.Equal(FixtureStatus.Normal, h.ClassifiedAs); });
        var last = detail.LuminanceHistory[^1];
        Assert.Equal(FixtureStatus.Dim, last.ClassifiedAs);
        Assert.Equal(.5, last.BaselineRatio!.Value, 6);
        Assert.Equal(last.BaselineRatio, last.NormalizedLuminance);
        Assert.Equal(50, last.PeakLux);
        Assert.All(detail.LuminanceHistory, h => Assert.Equal(.8, h.DimThresholdRatio)); // the run's threshold, per point (BE-33 D-4)

        // Baseline: median of 100/110/90 over three accepted sweeps, forward, with the configured dim ratio.
        var baseline = Assert.Single(detail.LuminanceBaselines);
        Assert.Equal(("forward", 100d, 3, .8), (baseline.Direction, baseline.BaselineValue, baseline.BaselineWindowNights, baseline.DimThresholdRatio));
        Assert.Null(baseline.OutThresholdRatio);
        Assert.Equal(baseline, detail.LuminanceBaseline);

        Assert.Equal(FixtureStatus.Dim, detail.CurrentStatus.FixtureStatus);
        Assert.Equal(PoleStatusSourceChannel.Cv, detail.CurrentStatus.SourceChannel);
        Assert.Null(detail.CurrentStatus.WorkOrderId);
        Assert.Equal(captures[3].At.AddSeconds(5), detail.CurrentStatus.DeterminedAt);

        var fault = Assert.Single(detail.OpenFaults);
        Assert.Equal((FaultType.LampDim, FaultStatus.Confirmed, true), (fault.FaultType, fault.FaultStatus, fault.PriorityScore is null));

        // Frames: newest first, relative thumbnail path, captured_at from the sweep clock; the two fields
        // the frame table does not store stay null rather than invented.
        Assert.Equal(Enumerable.Reverse(captures).Select(c => c.Frame), detail.RecentFrames.Select(f => f.FrameId));
        Assert.All(detail.RecentFrames, f =>
        {
            Assert.Equal($"/api/v1/frames/{f.FrameId}/thumbnail", f.ThumbnailUrl);
            Assert.Null(f.DistanceM); Assert.Null(f.HeadingDeg);
        });
        Assert.Equal(captures[3].At, detail.RecentFrames[0].CapturedAt);
    }

    [Fact]
    public async Task Pole_detail_lists_no_frame_the_caller_could_not_open_but_keeps_the_history()
    {
        var capture = await Plant(1, 100, state: "off");
        await Accept(capture);

        // Commune B only: the work order (commune A) is invisible, so the sweep is too.
        await using (var db = Db([b]))
        {
            var detail = await Detail(db, [b]).GetAsync(poles[1], default);
            Assert.Single(detail.LuminanceHistory);
            Assert.Empty(detail.RecentFrames);
        }

        // Commune A only: the sweep is visible but its run also covers pole B's commune, and a frame can
        // show the neighbouring commune — so it is not listed, because opening it would be a 404.
        await using (var db = Db([a]))
        {
            var detail = await Detail(db, [a]).GetAsync(poles[0], default);
            Assert.Single(detail.LuminanceHistory);
            Assert.Empty(detail.RecentFrames);
            Assert.True(await new SurveyMediaAccess(db, new Scope([a, b])).CanReadMedia(capture.Id, default));
            Assert.False(await new SurveyMediaAccess(db, new Scope([a])).CanReadMedia(capture.Id, default));
        }

        // A pole outside the scope is not found at all.
        await using var narrow = Db([a]);
        var missing = await Assert.ThrowsAsync<LuxMapException>(() => Detail(narrow, [a]).GetAsync(poles[1], default));
        Assert.Equal((HttpStatusCode.NotFound, "POLE_NOT_FOUND"), (missing.StatusCode, missing.Code));
    }

    [Fact]
    public async Task Pole_detail_finds_older_readable_frames_behind_a_wall_of_newer_unreadable_ones()
    {
        // The newest 31 sweeps also touch a commune the caller does not have; only the oldest is readable.
        var readable = await Plant(1, 100); await Accept(readable);
        for (int day = 2; day <= 32; day++) await Accept(await Plant(day, 100, alsoTouches: "COM-NOT-MINE"));

        await using var db = Db();
        var detail = await Detail(db).GetAsync(poles[0], default);

        // Cutting to the newest 30 candidates BEFORE the access check would leave this empty.
        var frame = Assert.Single(detail.RecentFrames);
        Assert.Equal(readable.Frame, frame.FrameId);
        Assert.Equal(PoleDetailService.HistoryPoints, detail.LuminanceHistory.Count);
    }

    [Fact]
    public async Task Pole_detail_history_is_the_newest_thirty_points_oldest_first()
    {
        var captures = new List<Capture>();
        for (int day = 1; day <= 32; day++) { var c = await Plant(day, 100); await Accept(c); captures.Add(c); }

        await using var db = Db();
        var detail = await Detail(db).GetAsync(poles[0], default);

        Assert.Equal(PoleDetailService.HistoryPoints, detail.LuminanceHistory.Count);
        Assert.Equal(captures.Skip(2).Select(c => c.Id), detail.LuminanceHistory.Select(h => h.SweepId));
        Assert.Equal(PoleDetailService.RecentFrameCount, detail.RecentFrames.Count);
        Assert.Equal(captures[^1].Frame, detail.RecentFrames[0].FrameId);
    }

    [Fact]
    public async Task Pole_detail_stops_showing_a_baseline_once_the_lamp_it_was_built_on_is_replaced()
    {
        async Task Install(int day)
        {
            await using var db = Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
            var date = DateOnly.FromDateTime(DateTime.UnixEpoch.AddDays(20000 + day));
            var old = await db.Set<Fixture>().SingleOrDefaultAsync(f => f.PoleId == poles[0] && f.RemovedDate == null);
            if (old is not null) { old.RemovedDate = date; await db.SaveChangesAsync(); }
            db.Add(new Fixture { PoleId = poles[0], CommuneId = a, InstallDate = date,
                FixtureType = FixtureType.LedRoadLamp, PowerSource = PowerSource.Grid, LampWatt = 100, DataSource = DataSource.Simulated });
            await db.SaveChangesAsync();
        }
        await Install(0);
        foreach (int day in new[] { 1, 2, 3 }) await Accept(await Plant(day, 100));

        await using (var db = Db())
        {
            var before = await Detail(db).GetAsync(poles[0], default);
            Assert.Single(before.LuminanceBaselines);
            Assert.Equal(100, before.Fixture!.LampWatt);
        }

        await Install(4);
        await using var after = Db();
        var detail = await Detail(after).GetAsync(poles[0], default);
        Assert.Empty(detail.LuminanceBaselines);
        Assert.Null(detail.LuminanceBaseline);
        Assert.Equal(3, detail.LuminanceHistory.Count); // history belongs to the pole, not the lamp
    }

    // WO-SURVEY-CHAIN (drift WSC-1…WSC-5): a verified survey follows up into an inspection carrying the open faults
    // on the poles its latest accepted result found out / dim, in its anchor commune only.
    private WorkOrderService Orders(LuxMapDbContext db) => new(db, new Actor(user), new AuditTrail(db, new Correlation()),
        new FaultTransitions(), new SurveyFindingLookup(db), new LuxMap.Modules.Assets.Crud.PoleRelocation(db, new Actor(user),
            new LuxMap.Modules.Survey.Processing.SurveyCorridor(Options.Create(new LuxMap.Modules.Survey.Processing.SurveyProcessingOptions())), new AuditTrail(db, new Correlation())),
        new RepairStatusPublisher(db),
        new LampStatePublisher(db, new AuditTrail(db, new Correlation()), new Actor(user), Options.Create(new SurveyReviewOptions())),
        new WorkOrderFaultEligibility(db, new CitizenFaultLookup(db)),
        new LuxMap.Modules.Assets.Maintenance.AssetMaintenanceService(db, new LuxMap.Modules.IOT.MaintenanceNodeLookup(),
            new Actor(user), new Scope([a, b]), new AuditTrail(db, new Correlation()), TimeProvider.System,
            new LuxMap.Modules.Assets.Warranty.WarrantyOptions(), new ActiveAssetMaintenanceLookup()), new WorkOrderAgendaOptions(), new FixtureChangePolicy(true), new LuxMap.Modules.IOT.IotInspectionDeviceLookup(db));

    private async Task VerifyOrder()
    {
        await using var db = Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
        var wo = await db.Set<WorkOrder>().SingleAsync(w => w.WorkOrderId == order);
        wo.WoStatus = WorkOrderStatus.Verified; wo.CompletedAt = wo.ClosedAt = DateTime.UtcNow; wo.ReportNote = "Surveyed both roads";
        await db.SaveChangesAsync();
    }

    private async Task<string> PlantFault(FaultType type, FaultStatus status, FaultType? overridden = null, string? heldBy = null,
        DataSource source = DataSource.Simulated)
    {
        await using var db = Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
        var fault = new Fault { CommuneId = a, SegmentId = road, PoleId = poles[0], FaultType = type, OverrideFaultType = overridden,
            FaultStatus = status, Severity = Severity.Medium, SourceChannel = SourceChannel.FieldReport, ReportedBy = user,
            DataSource = source, DetectedAt = DateTime.UnixEpoch.AddDays(19990) };
        db.Add(fault); await db.SaveChangesAsync();
        if (heldBy is not null) db.Add(new WorkOrderFault { WorkOrderId = heldBy, FaultId = fault.FaultId, CommuneId = a, LinkedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(); return fault.FaultId;
    }

    private async Task<string> RunningInspection()
    {
        await using var db = Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
        var now = DateTime.UtcNow;
        var wo = new WorkOrder { CommuneId = a, CreatedBy = user, AssignedTo = user, AssignedAt = now, TaskKind = TaskKind.Inspection,
            WoStatus = WorkOrderStatus.Assigned, Title = "Already running", SegmentId = road, CreatedAt = now, UpdatedAt = now };
        db.Add(wo); await db.SaveChangesAsync(); return wo.WorkOrderId;
    }

    private async Task<WorkOrderDetail> FollowUp(TaskKind kind = TaskKind.Inspection, IInterceptor? interceptor = null)
    {
        await using var db = Db(interceptor: interceptor);
        return await Orders(db).FollowUp(order, new FollowUpWorkOrderRequest { TaskKind = kind }, default);
    }

    [Fact]
    public async Task A_verified_survey_follows_up_into_an_inspection_carrying_the_anchor_communes_new_fault_on_one_case()
    {
        await Accept(await Plant(1, state: "off"));
        await using (var db = Db())
            Assert.DoesNotContain("follow_up", (await Orders(db).Detail(order, default)).AllowedActions);
        await VerifyOrder();
        await using (var db = Db())
            Assert.Contains("follow_up", (await Orders(db).Detail(order, default)).AllowedActions);

        var child = await FollowUp();

        await using var check = Db();
        var created = await check.Set<Fault>().SingleAsync(f => f.PoleId == poles[0]);
        Assert.Equal(TaskKind.Inspection, child.TaskKind);
        Assert.Equal(order, child.ParentWorkOrderId);
        Assert.Equal(order, child.CaseId);
        Assert.Equal(a, child.CommuneId);
        // The commune B pole was out too, but only the anchor commune's fault is carried (WSC-4).
        Assert.Equal([created.FaultId], child.FaultIds);
        Assert.True(await check.Set<Fault>().AnyAsync(f => f.PoleId == poles[1] && f.FaultStatus == FaultStatus.Confirmed));
        // The survey itself stays without fault links (WSC-5).
        Assert.False(await check.Set<WorkOrderFault>().AnyAsync(l => l.WorkOrderId == order));
    }

    [Fact]
    public async Task A_fault_opened_before_the_survey_is_carried_by_effective_type_and_busy_rejected_or_other_type_ones_are_not()
    {
        var running = await RunningInspection();
        var earlier = await PlantFault(FaultType.LampDim, FaultStatus.Confirmed, overridden: FaultType.LampOut);
        await PlantFault(FaultType.LampDim, FaultStatus.Detected);
        await PlantFault(FaultType.LampOut, FaultStatus.Rejected);
        await PlantFault(FaultType.LampOut, FaultStatus.Detected, heldBy: running);
        await PlantFault(FaultType.LampOut, FaultStatus.Detected, source: DataSource.Field);
        await Accept(await Plant(1, state: "off"));
        await VerifyOrder();

        var child = await FollowUp();

        Assert.Equal([earlier], child.FaultIds);
        await using var check = Db();
        // The earlier fault suppressed a new one at publication: carrying only faults the survey created would lose it.
        Assert.Equal(5, await check.Set<Fault>().CountAsync(f => f.PoleId == poles[0]));
    }

    [Fact]
    public async Task The_latest_accepted_result_decides_so_an_older_out_followed_by_normal_carries_nothing()
    {
        // Accepted in reverse capture order: the later night (normal) is still the latest result.
        await Accept(await Plant(2)); await Accept(await Plant(1, state: "off"));
        await VerifyOrder();
        await PlantFault(FaultType.LampOut, FaultStatus.Detected);

        var refused = await Assert.ThrowsAsync<LuxMapException>(() => FollowUp());
        Assert.Equal("NOTHING_TO_FOLLOW_UP", refused.Code);
    }

    [Fact]
    public async Task Another_survey_orders_later_normal_does_not_take_this_orders_finding_away()
    {
        await Accept(await Plant(1, state: "off"));
        string other;
        await using (var db = Db())
        {
            using var seed = db.EnterUnscopedSystemWriteBackdoor();
            var wo = new WorkOrder { CommuneId = a, CreatedBy = user, AssignedTo = user, AssignedAt = DateTime.UtcNow, TaskKind = TaskKind.Survey,
                WoStatus = WorkOrderStatus.InProgress, Title = "Second survey", StartedAt = DateTime.UtcNow };
            db.Add(wo); await db.SaveChangesAsync(); other = wo.WorkOrderId;
        }
        await Accept(await Plant(2, workOrder: other));
        await VerifyOrder();

        var child = await FollowUp();

        await using var check = Db();
        Assert.Equal([await check.Set<Fault>().Where(f => f.PoleId == poles[0]).Select(f => f.FaultId).SingleAsync()], child.FaultIds);
    }

    [Fact]
    public async Task A_survey_can_follow_up_into_repair_only_after_verification()
    {
        await Accept(await Plant(1, state: "off"));
        // WSR-4: accepting the sweep confirms its fault — the Manager who accepted it is the confirmer.
        await using (var accepted = Db())
        {
            var raised = await accepted.Set<Fault>().SingleAsync(f => f.PoleId == poles[0]);
            Assert.Equal((FaultStatus.Confirmed, user), (raised.FaultStatus, raised.ConfirmedBy));
            Assert.NotNull(raised.ConfirmedAt);
        }
        var early = await Assert.ThrowsAsync<LuxMapException>(() => FollowUp(TaskKind.Repair));
        Assert.Equal("INVALID_STATE_TRANSITION", early.Code);
        await VerifyOrder();
        var repair = await FollowUp(TaskKind.Repair);
        Assert.Equal(TaskKind.Repair, repair.TaskKind);
        Assert.Equal(order, repair.ParentWorkOrderId);
        Assert.Equal(order, repair.CaseId);

        await using var db = Db();
        var fault = await db.Set<Fault>().SingleAsync(f => f.PoleId == poles[0]);
        Assert.Equal([fault.FaultId], repair.FaultIds);
        Assert.Equal(FaultStatus.Confirmed, fault.FaultStatus);
        // Already confirmed at acceptance, so creating the repair changes no fault.
        var created = await db.Set<AuditEvent>().SingleAsync(e => e.EntityId == repair.WorkOrderId && e.Action == AuditAction.Created);
        using var state = JsonDocument.Parse(created.AfterState!);
        Assert.Empty(state.RootElement.GetProperty("fault_changes").EnumerateArray());

        var duplicate = await Assert.ThrowsAsync<LuxMapException>(() => FollowUp(TaskKind.Repair));
        Assert.Equal("NOTHING_TO_FOLLOW_UP", duplicate.Code);
    }

    [Fact]
    public async Task A_survey_finding_stands_in_for_the_inspection_of_a_QR_fault_on_the_same_pole()
    {
        var faultId = await PlantFault(FaultType.LampOut, FaultStatus.Detected);
        await using (var db = Db())
        {
            using var seed = db.EnterUnscopedSystemWriteBackdoor();
            var now = DateTime.UnixEpoch.AddDays(20000);
            db.Add(new CitizenReport
            {
                PoleId = poles[0], CommuneId = a, DataSource = DataSource.Simulated,
                Status = CitizenReportStatus.Accepted, FaultId = faultId, DecidedBy = user, DecidedAt = now,
                CreatedAt = now, LastSubmittedAt = now, NightOf = DateOnly.FromDateTime(now),
            });
            await db.SaveChangesAsync();
        }
        await Accept(await Plant(1, state: "off"));
        await using (var accepted = Db())
        {
            // The open QR fault suppresses a CV duplicate and stays detected: acceptance confirms only faults it raises.
            var only = await accepted.Set<Fault>().SingleAsync(f => f.PoleId == poles[0]);
            Assert.Equal((faultId, FaultStatus.Detected), (only.FaultId, only.FaultStatus));
        }
        await VerifyOrder();

        var repair = await FollowUp(TaskKind.Repair);

        Assert.Equal([faultId], repair.FaultIds);
        await using var check = Db();
        var fault = await check.Set<Fault>().SingleAsync(f => f.FaultId == faultId);
        Assert.Equal((FaultStatus.Confirmed, user), (fault.FaultStatus, fault.ConfirmedBy));
        var created = await check.Set<AuditEvent>().SingleAsync(e => e.EntityId == repair.WorkOrderId && e.Action == AuditAction.Created);
        using var state = JsonDocument.Parse(created.AfterState!);
        var change = Assert.Single(state.RootElement.GetProperty("fault_changes").EnumerateArray());
        Assert.Equal((faultId, "confirmed"), (change.GetProperty("fault_id").GetString(), change.GetProperty("to").GetString()));
    }

    // WSR-6: accepting a sweep confirms all its faults and cannot leave poles out, so a CV false positive stays rejectable.
    private FaultReviewService Review(LuxMapDbContext db)
    {
        var lookup = new ActiveWorkOrderLookup(db);
        var inspections = new WorkOrderFaultEligibility(db, new CitizenFaultLookup(db));
        return new(db, new Actor(user), new AuditTrail(db, new Correlation()), new FaultTransitions(), lookup, inspections,
            Faults(db));
    }

    private FaultQueryService Faults(LuxMapDbContext db) => new(db, new ActiveWorkOrderLookup(db),
        new WorkOrderFaultEligibility(db, new CitizenFaultLookup(db)), new Actor(user));

    private static PatchFaultRequest Reject(string? note = "AI read a lit lamp as off") => new()
    {
        FaultStatus = JsonSerializer.SerializeToElement("rejected"),
        Note = note is null ? default : JsonSerializer.SerializeToElement(note),
    };

    [Fact]
    public async Task A_confirmed_sweep_fault_can_still_be_rejected_as_a_false_positive()
    {
        await Accept(await Plant(1, state: "off"));
        string id;
        await using (var db = Db())
        {
            var fault = await db.Set<Fault>().SingleAsync(f => f.PoleId == poles[0]);
            Assert.Equal(FaultStatus.Confirmed, fault.FaultStatus);
            id = fault.FaultId;
            Assert.Contains("reject", (await Faults(db).ItemAsync(id, default))!.AllowedActions);
        }

        foreach (var missing in new[] { null, "   " })
        {
            await using var db = Db();
            var unexplained = await Assert.ThrowsAsync<LuxMapException>(() => Review(db).ReviewAsync(id, Reject(missing), default));
            Assert.Equal("VALIDATION_FAILED", unexplained.Code);
        }

        await using (var db = Db())
            Assert.Equal(FaultStatus.Rejected, (await Review(db).ReviewAsync(id, Reject(), default)).FaultStatus);

        await using var check = Db();
        var rejected = await check.Set<AuditEvent>().SingleAsync(e => e.EntityId == id && e.Action == AuditAction.Rejected);
        Assert.Equal("confirmed", JsonDocument.Parse(rejected.BeforeState!).RootElement.GetProperty("fault_status").GetString());
        Assert.Equal(user, rejected.ActorUserId);
        await VerifyOrder();
        var nothing = await Assert.ThrowsAsync<LuxMapException>(() => FollowUp(TaskKind.Repair));
        Assert.Equal("NOTHING_TO_FOLLOW_UP", nothing.Code);
    }

    // WSR-6: the Web confirms undecided photos in bulk and a photo decision is final, so a photo fault is rejectable too.
    [Theory]
    [InlineData("off", null, SourceChannel.Cv)]
    [InlineData("on", "off", SourceChannel.FieldReport)]
    public async Task A_confirmed_photo_fault_can_still_be_rejected(string ai, string? final, SourceChannel channel)
    {
        var other = await PlantFault(FaultType.LampDim, FaultStatus.Detected);
        var photo = await FindingPhoto(DateTime.UnixEpoch.AddDays(20001), ai, final: final);
        string id;
        await using (var db = Db())
        {
            var fault = await db.Set<Fault>().SingleAsync(f => f.OriginPolePhotoId == photo);
            Assert.Equal((FaultStatus.Confirmed, channel), (fault.FaultStatus, fault.SourceChannel));
            id = fault.FaultId;
            Assert.Contains("reject", (await Faults(db).ItemAsync(id, default))!.AllowedActions);
        }

        await using (var db = Db())
            Assert.Equal(FaultStatus.Rejected, (await Review(db).ReviewAsync(id, Reject(), default)).FaultStatus);

        await using (var db = Db())
        {
            // Rejecting is a decision about this fault only: the pole keeps its published status and its other faults.
            Assert.Equal(FixtureStatus.Out, (await db.Set<PoleCurrentStatus>().SingleAsync(s => s.PoleId == poles[0])).FixtureStatus);
            Assert.Equal(FaultStatus.Detected, (await db.Set<Fault>().SingleAsync(f => f.FaultId == other)).FaultStatus);
        }

        await VerifyOrder();
        var nothing = await Assert.ThrowsAsync<LuxMapException>(() => FollowUp(TaskKind.Repair));
        Assert.Equal("NOTHING_TO_FOLLOW_UP", nothing.Code);
    }

    [Fact]
    public async Task A_confirmed_sweep_fault_held_by_a_repair_cannot_be_rejected()
    {
        await Accept(await Plant(1, state: "off"));
        await VerifyOrder();
        var repair = await FollowUp(TaskKind.Repair);
        var id = Assert.Single(repair.FaultIds);

        await using var db = Db();
        var refused = await Assert.ThrowsAsync<LuxMapException>(() => Review(db).ReviewAsync(id, Reject(), default));
        Assert.Equal("FAULT_IN_ACTIVE_REPAIR", refused.Code);
    }

    [Fact]
    public async Task A_fault_taken_by_another_order_while_waiting_for_its_lock_is_dropped_not_a_409()
    {
        var running = await RunningInspection();
        var taken = await PlantFault(FaultType.LampOut, FaultStatus.Confirmed);
        var kept = await PlantFault(FaultType.LampOut, FaultStatus.Detected);
        await Accept(await Plant(1, state: "off"));
        await VerifyOrder();

        var child = await FollowUp(interceptor: new TakeBeforeLock(this, taken, running));

        Assert.Equal([kept], child.FaultIds);
        await using var db = Db();
        Assert.Equal(running, await db.Set<WorkOrderFault>().Where(l => l.FaultId == taken).Select(l => l.WorkOrderId).SingleAsync());
    }

    // WSC-PHOTO: exercise the real publisher and database lookup, with the existing WSC fixture/collection.
    private async Task<string> FindingPhoto(DateTime at, string state = "off", string? decision = "confirm", string? final = null,
        string? workOrder = null, int poleIndex = 0)
    {
        string photoId;
        await using (var db = Db())
        {
            using var seed = db.EnterUnscopedSystemWriteBackdoor();
            var photo = new WorkOrderPolePhoto
            {
                WorkOrderId = workOrder ?? order, PoleId = poles[poleIndex], CommuneId = poleIndex == 0 ? a : b,
                DataSource = DataSource.Simulated, UploadedBy = user, UploadedAt = at, CapturedAt = at,
                Lat = 16, Lng = 108, ClientOpId = Guid.NewGuid(), RequestHash = new('a', 64),
                ObjectKey = "finding-photo", ThumbnailKey = "finding-thumb", ByteCount = 4, ThumbnailBytes = 4, Width = 1, Height = 1,
                CvState = state, Confidence = .95, ModelVersion = "finding-model", ArtifactVersion = "finding-artifact", AnalyzedAt = at,
                FinalCvState = final, ReviewedBy = final is null ? null : user, ReviewedAt = final is null ? null : at,
                ReviewNote = final is null ? null : "Verified at pole"
            };
            db.Add(photo); await db.SaveChangesAsync(); photoId = photo.PhotoId;
        }
        if (decision is not null)
        {
            await using var db = Db();
            var audit = new AuditTrail(db, new Correlation());
            var publisher = new ReviewedPolePhotoPublisher(db, audit, new Actor(user), Options.Create(new SurveyReviewOptions()),
                new StationaryLuxEvaluator(db, Options.Create(new LuxProtocolOptions()), Options.Create(new SurveyReviewOptions())));
            var service = new WorkOrderPolePhotoService(db, new Actor(user), objects, null!, null!, audit, null!, publisher, null!, null!, TimeProvider.System,
                new LuxMap.Modules.Survey.LuxReadings.PhotoLuxLookup(db));
            await service.DecideAsync(workOrder ?? order, photoId, new() { Decision = decision }, default);
        }
        return photoId;
    }

    private async Task<WorkOrderDetail> PhotoFollowUpCreated()
    {
        await using var db = Db();
        var controller = new WorkOrdersController(Orders(db), null!, null!, null!, null!, null!);
        var response = await controller.FollowUp(order, new() { TaskKind = TaskKind.Inspection }, default);
        var created = Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedResult>(response.Result);
        Assert.Equal(201, created.StatusCode);
        return Assert.IsType<WorkOrderDetail>(created.Value);
    }

    [Theory]
    [InlineData("off", null, SourceChannel.Cv)]
    [InlineData("on", "off", SourceChannel.FieldReport)]
    public async Task Photo_only_survey_carries_the_confirmed_photo_fault(string ai, string? final, SourceChannel channel)
    {
        var photo = await FindingPhoto(DateTime.UnixEpoch.AddDays(20001), ai, final: final);
        await VerifyOrder();
        var child = await PhotoFollowUpCreated();
        await using var db = Db();
        var fault = await db.Set<Fault>().SingleAsync(f => f.OriginPolePhotoId == photo);
        Assert.Equal((FaultType.LampOut, FaultStatus.Confirmed, channel), (fault.FaultType, fault.FaultStatus, fault.SourceChannel));
        Assert.Equal([fault.FaultId], child.FaultIds);
        Assert.False(await db.Set<SurveySweep>().AnyAsync(w => w.WorkOrderId == order));
    }

    [Theory]
    [InlineData(null)] [InlineData("reject")]
    public async Task Undecided_or_rejected_photo_cannot_supply_a_follow_up_finding(string? decision)
    {
        await FindingPhoto(DateTime.UnixEpoch.AddDays(20001), decision: decision);
        await PlantFault(FaultType.LampOut, FaultStatus.Confirmed);
        await VerifyOrder();
        var error = await Assert.ThrowsAsync<LuxMapException>(() => FollowUp());
        Assert.Equal((HttpStatusCode.Conflict, "NOTHING_TO_FOLLOW_UP"), (error.StatusCode, error.Code));
    }

    [Fact]
    public async Task Confirmed_photo_findings_stay_in_their_order_and_anchor_commune()
    {
        var other = await RunningInspection();
        await FindingPhoto(DateTime.UnixEpoch.AddDays(20001), workOrder: other);
        await FindingPhoto(DateTime.UnixEpoch.AddDays(20001), poleIndex: 1);
        await VerifyOrder();
        var error = await Assert.ThrowsAsync<LuxMapException>(() => FollowUp());
        Assert.Equal((HttpStatusCode.Conflict, "NOTHING_TO_FOLLOW_UP"), (error.StatusCode, error.Code));
    }

    [Fact]
    public async Task Confirmed_photo_not_applied_globally_still_counts_for_its_own_order()
    {
        var fault = await PlantFault(FaultType.LampOut, FaultStatus.Confirmed);
        var other = await RunningInspection();
        await FindingPhoto(DateTime.UnixEpoch.AddDays(20002), "on", workOrder: other);
        var photo = await FindingPhoto(DateTime.UnixEpoch.AddDays(20001));
        await using (var db = Db())
        {
            var row = await db.Set<WorkOrderPolePhoto>().SingleAsync(p => p.PhotoId == photo);
            Assert.False(row.StatusApplied); Assert.Equal("not_newer", row.StatusReason);
        }
        await VerifyOrder();
        Assert.Equal([fault], (await PhotoFollowUpCreated()).FaultIds);
    }

    [Fact]
    public async Task Sweep_out_then_newer_photo_on_carries_nothing()
    {
        await Accept(await Plant(1, state: "off"));
        await FindingPhoto(DateTime.UnixEpoch.AddDays(20002), "on");
        await VerifyOrder();
        var error = await Assert.ThrowsAsync<LuxMapException>(() => FollowUp());
        Assert.Equal((HttpStatusCode.Conflict, "NOTHING_TO_FOLLOW_UP"), (error.StatusCode, error.Code));
    }

    [Fact]
    public async Task Sweep_dim_then_newer_photo_on_still_carries_lamp_dim()
    {
        foreach (var day in new[] { 1, 2, 3 }) await Accept(await Plant(day, 100));
        await Accept(await Plant(4, 50));
        await FindingPhoto(DateTime.UnixEpoch.AddDays(20005), "on");
        await VerifyOrder();
        var child = await PhotoFollowUpCreated();
        await using var db = Db();
        var fault = await db.Set<Fault>().SingleAsync(f => f.PoleId == poles[0]);
        Assert.Equal(FaultType.LampDim, fault.FaultType);
        Assert.Equal([fault.FaultId], child.FaultIds);
    }

    [Fact]
    public async Task Older_photo_off_cannot_outlive_a_newer_normal_sweep()
    {
        await FindingPhoto(DateTime.UnixEpoch.AddDays(20001));
        await Accept(await Plant(2));
        await VerifyOrder();
        var error = await Assert.ThrowsAsync<LuxMapException>(() => FollowUp());
        Assert.Equal((HttpStatusCode.Conflict, "NOTHING_TO_FOLLOW_UP"), (error.StatusCode, error.Code));
    }

    /// <summary>Links the fault to another order on a separate connection just before the follow-up takes the fault locks.</summary>
    private sealed class TakeBeforeLock(SurveyPublicationTests test, string fault, string holder) : DbCommandInterceptor
    {
        private bool done;
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(System.Data.Common.DbCommand command,
            CommandEventData data, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (!done && command.CommandText.Contains("FROM fault WHERE fault_id = ANY", StringComparison.Ordinal))
            {
                done = true;
                await using var db = test.Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
                db.Add(new WorkOrderFault { WorkOrderId = holder, FaultId = fault, CommuneId = test.a, LinkedAt = DateTime.UtcNow });
                await db.SaveChangesAsync(ct);
            }
            return result;
        }
    }

    public async Task DisposeAsync()
    {
        await using var db = Db(); await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SET LOCAL luxmap.audit_purge = 'on'");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM audit_event WHERE commune_id = {a} OR commune_id = {b}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM work_order_fault WHERE commune_id = {a} OR commune_id = {b}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM citizen_report WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM fault WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM work_order_pole_photo WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pole_current_status WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM luminance_history WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM baseline_member WHERE baseline_id IN (SELECT baseline_id FROM luminance_baseline WHERE pole_id = ANY({poles}))");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pole_observation WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM luminance_baseline WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE survey_sweep SET status = 'awaiting_review', accepted_run_id = NULL, reviewed_at = NULL, reviewed_by = NULL, review_client_op_id = NULL, review_request_hash = NULL WHERE work_order_id IN (SELECT work_order_id FROM work_order WHERE commune_id = {a} OR commune_id = {b})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_pass WHERE run_id IN (SELECT run_id FROM survey_processing_run WHERE sweep_id IN (SELECT sweep_id FROM survey_sweep WHERE work_order_id IN (SELECT work_order_id FROM work_order WHERE commune_id = {a} OR commune_id = {b})))");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_processing_run WHERE sweep_id IN (SELECT sweep_id FROM survey_sweep WHERE work_order_id IN (SELECT work_order_id FROM work_order WHERE commune_id = {a} OR commune_id = {b}))");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_frame WHERE sweep_id IN (SELECT sweep_id FROM survey_sweep WHERE work_order_id IN (SELECT work_order_id FROM work_order WHERE commune_id = {a} OR commune_id = {b}))");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_video_clip WHERE sweep_id IN (SELECT sweep_id FROM survey_sweep WHERE work_order_id IN (SELECT work_order_id FROM work_order WHERE commune_id = {a} OR commune_id = {b}))");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_sweep WHERE work_order_id IN (SELECT work_order_id FROM work_order WHERE commune_id = {a} OR commune_id = {b})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM work_order_segment WHERE work_order_id IN (SELECT work_order_id FROM work_order WHERE commune_id = {a} OR commune_id = {b})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM work_order WHERE (commune_id = {a} OR commune_id = {b}) AND work_order_id <> {order}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM work_order WHERE work_order_id = {order}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM fixture WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pole WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM road_segment WHERE segment_id = {road}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM artifact_version WHERE version_id = {algorithm} OR version_id = {clock} OR version_id = {model} OR version_id = {extractor}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM notification WHERE commune_id = {a} OR commune_id = {b}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM app_user WHERE user_id = {user} OR user_id = {reviewer}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM administrative_unit WHERE commune_id = {a} OR commune_id = {b}");
        await tx.CommitAsync();
    }

    private sealed class ObjectSpy : IObjectStore
    {
        public int Reads { get; private set; }
        public Task<Stream> OpenAsync(StorageBucket bucket, string key, CancellationToken cancellationToken = default)
        { Reads++; return Task.FromResult<Stream>(new MemoryStream([255,216,255,217])); }
        public Task<Stream> OpenRangeAsync(StorageBucket bucket, string key, long from, long to, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(StorageBucket bucket, string key, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<StoredImage> StoreImageAsync(StorageBucket bucket, string id, Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<StoredObject> StoreStreamAsync(StorageBucket bucket, string key, Stream content, StreamUpload upload, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
