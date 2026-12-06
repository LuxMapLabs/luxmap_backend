using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Survey.Entities;
using LuxMap.Modules.Survey.Processing.Frames;
using LuxMap.Modules.Survey.Review;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Settings;
using LuxMap.Persistence.Versions;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Http;
using LuxMap.Shared.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetTopologySuite.Geometries;
using Npgsql;

namespace LuxMap.Api.Tests;

/// <summary>
/// SF-3 on PostGIS: accepting a sweep raises ONE <c>segment_outage</c> per run of dark poles. Eight poles 10 m apart on one
/// road, the first six in commune A and the last two in commune B; every row is planted by this class and removed by it.
/// </summary>
[Collection(nameof(AssetDatabaseCollection))]
public sealed class SegmentOutagePublicationTests(AssetImportFixture factory) : IAsyncLifetime
{
    private const string O = "out", N = "normal", U = "unknown";
    private NpgsqlDataSource source = null!;
    private ModuleAssemblyCatalog catalog = null!;
    private string a = null!, b = null!, road = null!, order = null!, user = null!;
    private string[] poles = [];
    private long algorithm, clock, model, extractor;
    private string modelVersion = null!;

    private sealed class Communes(string[] ids) : ICommuneScopeAccessor { public CommuneScope Scope => CommuneScope.ForCommunes(ids); }
    private sealed class Actor(string id) : ICurrentActorAccessor { public string? UserId => id; public UserRole? Role => UserRole.Manager; }
    private sealed class Correlation : ICorrelationIdAccessor { public string CorrelationId => "segment-outage-test"; }
    private sealed class NoObjects : IObjectStore
    {
        public Task<Stream> OpenAsync(StorageBucket bucket, string key, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Stream> OpenRangeAsync(StorageBucket bucket, string key, long from, long to, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(StorageBucket bucket, string key, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<StoredImage> StoreImageAsync(StorageBucket bucket, string id, Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<StoredObject> StoreStreamAsync(StorageBucket bucket, string key, Stream content, StreamUpload upload, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private LuxMapDbContext Db()
    {
        var builder = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(builder, source);
        return new(builder.Options, catalog, new Communes([a, b]), new Actor(user));
    }

    public async Task InitializeAsync()
    {
        catalog = factory.Services.GetRequiredService<ModuleAssemblyCatalog>(); source = factory.Services.GetRequiredService<NpgsqlDataSource>();
        a = b = user = "";
        await using var db = Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
        var communes = new[] { new AdministrativeUnit { Name = "outage A" }, new AdministrativeUnit { Name = "outage B" } };
        db.AddRange(communes); await db.SaveChangesAsync(); a = communes[0].CommuneId; b = communes[1].CommuneId;
        var person = new AppUser { Username = "outage" + Guid.NewGuid().ToString("N"), Email = Guid.NewGuid() + "@example.invalid",
            FullName = "Outage manager", PasswordHash = "unused", PasswordAlgorithm = "pbkdf2-aspnetcore-v3", PasswordSetAt = DateTime.UtcNow, Role = UserRole.Manager };
        db.Add(person); await db.SaveChangesAsync(); user = person.UserId;
        var segment = new RoadSegment { CommuneId = a, SegmentName = "Segment outage", RoadClass = RoadClass.InterCommune,
            DataSource = DataSource.Simulated, LengthM = 100, Geom = new LineString([new(108, 16), new(108.001, 16)]) { SRID = 4326 } };
        db.Add(segment); await db.SaveChangesAsync(); road = segment.SegmentId;
        var assets = Enumerable.Range(0, 8).Select(i => new Pole { CommuneId = i < 6 ? a : b, SegmentId = road, DataSource = DataSource.Simulated,
            Geom = new Point(108 + i * .0001, 16) { SRID = 4326 } }).ToArray();
        db.AddRange(assets); await db.SaveChangesAsync(); poles = assets.Select(p => p.PoleId).ToArray();
        var wo = new WorkOrder { CommuneId = a, CreatedBy = user, AssignedTo = user, AssignedAt = DateTime.UtcNow, TaskKind = TaskKind.Survey,
            WoStatus = WorkOrderStatus.InProgress, Title = "Outage survey", StartedAt = DateTime.UtcNow };
        db.Add(wo); await db.SaveChangesAsync(); order = wo.WorkOrderId;
        db.Add(new WorkOrderSegment { WorkOrderId = order, CommuneId = a, SegmentId = road });
        var versions = new[] { "association_algorithm", "clock_algorithm", "cv_model", "frame_extractor" }.Select(c => new ArtifactVersion
            { Component = c, Version = Guid.NewGuid().ToString("N"), ArtifactHash = new('a', 64), CreatedAt = DateTime.UtcNow }).ToArray();
        db.AddRange(versions); await db.SaveChangesAsync();
        algorithm = versions[0].VersionId; clock = versions[1].VersionId; model = versions[2].VersionId; extractor = versions[3].VersionId;
        modelVersion = versions[2].Version;
    }

    private sealed record Capture(string Id, long Run, uint Version);

    /// <summary>One sweep on <paramref name="day"/>. A null status leaves the pole unobserved; <paramref name="expected"/> narrows the snapshot.</summary>
    private async Task<Capture> Plant(int day, string?[] statuses, int[]? expected = null)
    {
        await using var db = Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
        var at = DateTime.UnixEpoch.AddDays(21000 + day);
        var sweep = new SurveySweep { WorkOrderId = order, CommuneId = a, CapturedBy = user, ClientOpId = Guid.NewGuid(), BootSessionId = Guid.NewGuid(),
            CreateRequestHash = new('a', 64), UtcAnchor = at, EndedElapsedNs = 10_000_000_000L, DataSource = DataSource.Simulated,
            Status = SweepStatus.AwaitingReview, ProcessingStatus = SweepProcessingStatus.Succeeded };
        db.Add(sweep); await db.SaveChangesAsync();
        var run = new SurveyProcessingRun { SweepId = sweep.SweepId, CommuneId = a, Attempt = 1, LeaseOwner = Guid.NewGuid(),
            LeaseExpiresAt = at.AddMinutes(1), InputHash = new('b', 64),
            SettingsSnapshot = JsonSerializer.Serialize(new { frames = new { dim_threshold_ratio = .8 } }),
            GisSnapshot = JsonSerializer.Serialize(new { communes = new[] { a, b },
                // Written in REVERSE: only the stored chainage may put the poles back in road order.
                poles = (expected ?? Enumerable.Range(0, poles.Length).ToArray()).Reverse().Select(i => new { pole_id = poles[i],
                    commune_id = i < 6 ? a : b, segment_id = road, chainage_m = i * 10.0,
                    geometry_json = JsonSerializer.Serialize(new { type = "Point", coordinates = new[] { 108 + i * .0001, 16 } }) }) }),
            AlgorithmVersionId = algorithm, ClockVersionId = clock, ModelVersionId = model, ExtractorVersionId = extractor,
            ResultState = "succeeded", Stage = "complete", StartedAt = at, FinishedAt = at.AddSeconds(10) };
        db.Add(run);
        var clip = new SurveyVideoClip { SweepId = sweep.SweepId, ClipNo = 0, ObjectKey = "test", Sha256 = new('c', 64), ByteCount = 4, ContentType = "video/mp4", StoredAt = at };
        db.Add(clip); await db.SaveChangesAsync();
        var frame = new SurveyFrame { SweepId = sweep.SweepId, ClipId = clip.ClipId, ExtractorVersionId = extractor, ObjectKey = "original",
            ThumbnailKey = "thumb", Sha256 = new('d', 64), ByteCount = 4, ThumbnailBytes = 4, Width = 1, Height = 1, DataSource = DataSource.Simulated };
        var pass = new SurveyPass { Run = run, SegmentId = road, Direction = "forward", FromFraction = 0, ToFraction = 1,
            EndElapsedNs = 10_000_000_000L, QualityFlags = "{}" };
        db.AddRange(frame, pass); await db.SaveChangesAsync();
        for (var i = 0; i < statuses.Length; i++)
        {
            if (statuses[i] is not { } status) continue;
            var cv = status switch { O => "off", N => "on", _ => null };
            var classification = FrameClassification.Classify(new(cv, cv is null ? null : .95, cv is null ? null : frame.FrameId, 1,
                cv is null ? "no_track" : "associated"), 100, null, [], .8);
            Assert.Equal(status, classification.Status.ToString().ToLowerInvariant());
            db.Add(new PoleObservation { Run = run, Pass = pass, PoleId = poles[i], CommuneId = i < 6 ? a : b, DataSource = DataSource.Simulated,
                ObservedAt = at.AddSeconds(i), ObservedElapsedNs = 1_000_000_000L * i, PeakAtElapsedNs = 1_000_000_000L * i, PeakLux = 100,
                ChainageM = i * 10.0, AssociationConfidence = .9, CvState = cv, CvConfidence = cv is null ? null : .95,
                RepresentativeFrameId = cv is null ? null : frame.FrameId, ClassifiedAs = classification.Status,
                DimEvaluationEligible = classification.DimEvaluationEligible, QualityFlags = "[]",
                ReasonCodes = JsonSerializer.Serialize(classification.Reasons) });
        }
        await db.SaveChangesAsync(); return new(sweep.SweepId, run.RunId, sweep.Version);
    }

    private async Task Accept(Capture c, Guid? operation = null)
    {
        await using var db = Db();
        await new SurveyReviewService(db, new Actor(user), new Communes([a, b]), new AuditTrail(db, new Correlation()), new NoObjects(),
            Options.Create(new SurveyReviewOptions())).Review(c.Id, new(operation ?? Guid.NewGuid(), c.Run, "accept", null, c.Version), default);
    }

    private async Task<Fault[]> Outages()
    {
        await using var db = Db();
        return await db.Set<Fault>().AsNoTracking().Where(f => f.SegmentId == road && f.FaultType == FaultType.SegmentOutage)
            .OrderBy(f => f.CreatedAt).ThenBy(f => f.FaultId.Length).ThenBy(f => f.FaultId).ToArrayAsync();
    }

    /// <summary>The cluster of the lamp fault on each pole, in pole order: "-" for no lamp fault, "none" for one outside any cluster.</summary>
    private async Task<string[]> LampClusters()
    {
        await using var db = Db();
        var faults = await db.Set<Fault>().AsNoTracking().Where(f => poles.Contains(f.PoleId!)).ToArrayAsync();
        return poles.Select(id => faults.SingleOrDefault(f => f.PoleId == id) is { } fault ? fault.ClusterId ?? "none" : "-").ToArray();
    }

    [Fact]
    public async Task Three_dark_poles_in_a_row_raise_one_outage_that_its_lamp_faults_carry()
    {
        var capture = await Plant(1, [N, O, O, O, N, O, N, N]); var operation = Guid.NewGuid();
        await Accept(capture, operation); await Accept(capture, operation);

        var outage = Assert.Single(await Outages());
        Assert.Null(outage.PoleId); Assert.Null(outage.OriginObservationId); Assert.Null(outage.StatusConfidence);
        Assert.Equal(a, outage.CommuneId); Assert.Equal(Severity.High, outage.Severity);
        Assert.Equal((FaultStatus.Detected, SourceChannel.Cv, DataSource.Simulated), (outage.FaultStatus, outage.SourceChannel, outage.DataSource));
        // Midpoint of the first and last member (poles 2 and 4 → the third pole's place), from the snapshot.
        Assert.Equal(16, outage.Lat!.Value, 9); Assert.Equal(108.0002, outage.Lng!.Value, 9);
        Assert.Equal(DateTime.UnixEpoch.AddDays(21001).AddSeconds(1), outage.DetectedAt);

        // The dark pole standing alone (the sixth) has its lamp fault and no cluster; lit poles have neither.
        Assert.Equal(["-", outage.ClusterId!, outage.ClusterId!, outage.ClusterId!, "-", "none", "-", "-"], await LampClusters());

        await using var db = Db();
        // WSR-4 confirms the lamp faults a sweep raises; the outage above them stays for the Manager to decide.
        Assert.All(await db.Set<Fault>().AsNoTracking().Where(f => poles.Contains(f.PoleId!)).ToArrayAsync(),
            f => Assert.Equal(FaultStatus.Confirmed, f.FaultStatus));
        var cluster = await db.Set<FaultCluster>().SingleAsync(c => c.ClusterId == outage.ClusterId);
        Assert.Equal((road, a, 3), (cluster.SegmentId, cluster.CommuneId, cluster.MinMembers));
        // The version is what was RUN: a registered clustering_algorithm row, named by the cluster and by the fault after the model.
        var rule = await db.Set<ArtifactVersion>().SingleAsync(v => v.Component == ArtifactComponents.ClusteringAlgorithm && v.Version == cluster.ClusteringModelVersion);
        Assert.Equal(rule.Version, rule.ArtifactHash);
        Assert.Equal($"{modelVersion}+{rule.Version}", outage.DetectionModelVersion);

        var created = await db.Set<AuditEvent>().SingleAsync(e => e.EntityType == AuditEntityType.Fault && e.EntityId == outage.FaultId);
        Assert.Equal((AuditAction.Created, AuditActorKind.Cv), (created.Action, created.ActorKind));
        using var after = JsonDocument.Parse(created.AfterState!);
        Assert.Equal(poles[1..4], after.RootElement.GetProperty("pole_ids").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(3, after.RootElement.GetProperty("min_poles").GetInt32());
        Assert.Equal((10, 30), (after.RootElement.GetProperty("chainage_from_m").GetDouble(), after.RootElement.GetProperty("chainage_to_m").GetDouble()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(U)]
    [InlineData(N)]
    public async Task A_pole_that_is_not_dark_between_two_pairs_leaves_no_outage(string? between)
    {
        await Accept(await Plant(1, [O, O, between, O, O, N, N, N]));
        Assert.Empty(await Outages());
        Assert.All(await LampClusters(), cluster => Assert.Contains(cluster, new[] { "-", "none" }));
    }

    [Fact]
    public async Task The_threshold_is_read_from_the_setting_and_kept_on_the_cluster()
    {
        await using var db = Db();
        try
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE system_setting SET value = 2 WHERE key = 'segment_outage_min_poles'");
            await Accept(await Plant(1, [O, O, N, N, N, N, N, N]));
        }
        finally { await db.Database.ExecuteSqlRawAsync("UPDATE system_setting SET value = 3 WHERE key = 'segment_outage_min_poles'"); }
        var outage = Assert.Single(await Outages());
        Assert.Equal(2, (await db.Set<FaultCluster>().SingleAsync(c => c.ClusterId == outage.ClusterId)).MinMembers);
    }

    [Fact]
    public async Task A_later_chain_over_the_same_poles_joins_the_open_outage_and_a_separate_stretch_is_a_new_one()
    {
        await Accept(await Plant(1, [O, O, O, N, N, N, N, N]));
        var first = Assert.Single(await Outages());

        // The outage grew by one pole, and three poles went dark further along, past a lit one.
        await Accept(await Plant(2, [O, O, O, O, N, O, O, O]));
        var outages = await Outages();
        Assert.Equal(2, outages.Length);
        Assert.Equal(first.FaultId, outages[0].FaultId);
        var second = outages[1].ClusterId!;
        Assert.NotEqual(first.ClusterId, second);
        Assert.Equal([first.ClusterId!, first.ClusterId!, first.ClusterId!, first.ClusterId!, "-", second, second, second], await LampClusters());
    }

    [Fact]
    public async Task A_chain_touching_an_open_outage_joins_it_even_without_a_pole_in_common()
    {
        await Accept(await Plant(1, [O, O, O, N, N, N, N, N]));
        var first = Assert.Single(await Outages());
        // The first three are lit again but nobody closed the outage; the dark stretch now starts at the very next pole.
        await Accept(await Plant(2, [N, N, N, O, O, O, N, N]));
        Assert.Equal(first.FaultId, Assert.Single(await Outages()).FaultId);
        Assert.Equal([first.ClusterId!, first.ClusterId!, first.ClusterId!, first.ClusterId!, first.ClusterId!, first.ClusterId!, "-", "-"], await LampClusters());
    }

    [Fact]
    public async Task The_order_is_the_runs_snapshot_even_after_a_pole_is_moved()
    {
        var capture = await Plant(1, [O, O, N, O, N, N, N, N]);
        await using (var db = Db())
        {
            // By today's geometry the lit third pole now stands past the end, leaving three dark poles in a row.
            using var seed = db.EnterUnscopedSystemWriteBackdoor();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE pole SET geom = ST_SetSRID(ST_MakePoint(108.0009, 16), 4326) WHERE pole_id = {poles[2]}");
        }
        await Accept(capture);
        Assert.Empty(await Outages());
    }

    [Fact]
    public async Task A_reviewer_who_cannot_see_the_segments_commune_is_refused_and_nothing_is_published()
    {
        var capture = await Plant(1, [O, O, O, N, N, N, N, N]);
        string elsewhere;
        await using (var db = Db())
        {
            // Every pole is still in A or B, so the reviewer covers the run — but the road now belongs to a third commune and
            // is off the work order (a road still ON the order already hides the sweep: SWEEP_NOT_FOUND).
            using var seed = db.EnterUnscopedSystemWriteBackdoor();
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM work_order_segment WHERE work_order_id = {order}");
            var commune = new AdministrativeUnit { Name = "outage elsewhere" };
            db.Add(commune); await db.SaveChangesAsync(); elsewhere = commune.CommuneId;
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE road_segment SET commune_id = {elsewhere} WHERE segment_id = {road}");
        }
        try
        {
            var refused = await Assert.ThrowsAsync<LuxMapException>(() => Accept(capture));
            Assert.Equal("COMMUNE_FORBIDDEN", refused.Code);
            await using var verify = Db();
            Assert.False(await verify.Set<PoleCurrentStatus>().AnyAsync(s => poles.Contains(s.PoleId)));
            Assert.False(await verify.Set<Fault>().AnyAsync(f => poles.Contains(f.PoleId!)));
        }
        finally
        {
            await using var db = Db(); using var seed = db.EnterUnscopedSystemWriteBackdoor();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE road_segment SET commune_id = {a} WHERE segment_id = {road}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM administrative_unit WHERE commune_id = {elsewhere}");
        }
    }

    [Fact]
    public async Task An_open_lamp_fault_from_before_the_outage_joins_the_cluster_with_an_audit_record()
    {
        await Accept(await Plant(1, [O, O, N, N, N, N, N, N]));
        Assert.Empty(await Outages());
        await Accept(await Plant(2, [O, O, O, N, N, N, N, N]));

        var outage = Assert.Single(await Outages());
        Assert.Equal([outage.ClusterId!, outage.ClusterId!, outage.ClusterId!, "-", "-", "-", "-", "-"], await LampClusters());
        await using var db = Db();
        var joined = await db.Set<AuditEvent>().Where(e => e.EntityType == AuditEntityType.Fault && e.Action == AuditAction.DetailsChanged && e.CommuneId == a).ToArrayAsync();
        Assert.Equal(2, joined.Length);
        Assert.All(joined, e => Assert.Contains(outage.ClusterId!, e.AfterState!));
    }

    [Theory]
    [InlineData(O, 1)]
    [InlineData(N, 0)]
    public async Task A_late_accept_counts_a_pole_by_the_newer_status_that_was_kept(string newer, int expected)
    {
        // The newer sweep saw only the second pole. The older one, accepted afterwards, saw three dark poles.
        await Accept(await Plant(5, [null, newer, null, null, null, null, null, null], expected: [1]));
        await Accept(await Plant(3, [O, O, O, N, N, N, N, N]));

        Assert.Equal(expected, (await Outages()).Length);
        await using var db = Db();
        Assert.Equal(newer, (await db.Set<PoleCurrentStatus>().SingleAsync(s => s.PoleId == poles[1])).FixtureStatus.ToString().ToLowerInvariant());
        // The stale pole gets no second lamp fault from the old sweep.
        Assert.Equal(newer == O ? 1 : 0, await db.Set<Fault>().CountAsync(f => f.PoleId == poles[1]));
    }

    [Fact]
    public async Task A_chain_across_the_commune_border_is_one_outage_in_the_segments_commune()
    {
        await Accept(await Plant(1, [N, N, N, N, O, O, O, O]));
        var outage = Assert.Single(await Outages());
        Assert.Equal(a, outage.CommuneId);
        Assert.Equal(["-", "-", "-", "-", outage.ClusterId!, outage.ClusterId!, outage.ClusterId!, outage.ClusterId!], await LampClusters());
        await using var db = Db();
        Assert.Equal([a, a, b, b], (await db.Set<Fault>().Where(f => poles.Contains(f.PoleId!)).ToArrayAsync())
            .OrderBy(f => Array.IndexOf(poles, f.PoleId)).Select(f => f.CommuneId));
    }

    [Fact]
    public async Task An_open_outage_of_another_data_source_is_never_joined()
    {
        string field;
        await using (var db = Db())
        {
            using var seed = db.EnterUnscopedSystemWriteBackdoor();
            var cluster = new FaultCluster { SegmentId = road, CommuneId = a, ClusteredAt = DateTime.UtcNow };
            db.Add(cluster); await db.SaveChangesAsync(); field = cluster.ClusterId;
            db.AddRange(new Fault { CommuneId = a, SegmentId = road, Lat = 16, Lng = 108, FaultType = FaultType.SegmentOutage, FaultStatus = FaultStatus.Confirmed,
                    SourceChannel = SourceChannel.Cv, DataSource = DataSource.Field, Severity = Severity.High, ClusterId = field, DetectedAt = DateTime.UtcNow },
                new Fault { CommuneId = a, SegmentId = road, PoleId = poles[0], FaultType = FaultType.LampOut, FaultStatus = FaultStatus.Confirmed,
                    SourceChannel = SourceChannel.FieldReport, DataSource = DataSource.Field, Severity = Severity.Medium, ClusterId = field, DetectedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        await Accept(await Plant(1, [O, O, O, N, N, N, N, N]));

        var outages = await Outages();
        Assert.Equal(2, outages.Length);
        var simulated = Assert.Single(outages, f => f.DataSource == DataSource.Simulated);
        Assert.NotEqual(field, simulated.ClusterId);
        Assert.Equal(DataSource.Field, Assert.Single(outages, f => f.ClusterId == field).DataSource);
    }

    [Fact]
    public async Task Accept_waits_for_the_segment_before_it_reads_what_is_open_on_it()
    {
        var capture = await Plant(1, [O, O, O, N, N, N, N, N]);
        await using var holder = Db();
        await using var held = await holder.Database.BeginTransactionAsync();
        await holder.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM road_segment WHERE segment_id = {road} FOR NO KEY UPDATE");
        var accept = Accept(capture);
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await using var monitor = Db();
            // Not a sleep: the accept must be seen WAITING on the segment row. Without the lock it never waits and this times out.
            while (await monitor.Database.SqlQueryRaw<int>("""
                SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE datname = current_database()
                AND wait_event_type = 'Lock' AND query LIKE 'SELECT 1 FROM road_segment WHERE segment_id = %FOR NO KEY UPDATE%'
                """).SingleAsync(deadline.Token) == 0)
            {
                Assert.False(accept.IsCompleted, "The accept finished without waiting for the segment.");
                await Task.Delay(20, deadline.Token);
            }
        }
        finally { await held.RollbackAsync(); }
        await accept.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(await Outages());
    }

    public async Task DisposeAsync()
    {
        await using var db = Db(); await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SET LOCAL luxmap.audit_purge = 'on'");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM audit_event WHERE commune_id = {a} OR commune_id = {b}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM fault WHERE segment_id = {road} OR pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM fault_cluster WHERE segment_id = {road}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pole_current_status WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM luminance_history WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pole_observation WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE survey_sweep SET status = 'awaiting_review', accepted_run_id = NULL, reviewed_at = NULL, reviewed_by = NULL, review_client_op_id = NULL, review_request_hash = NULL WHERE work_order_id = {order}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_pass WHERE run_id IN (SELECT run_id FROM survey_processing_run WHERE sweep_id IN (SELECT sweep_id FROM survey_sweep WHERE work_order_id = {order}))");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_processing_run WHERE sweep_id IN (SELECT sweep_id FROM survey_sweep WHERE work_order_id = {order})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_frame WHERE sweep_id IN (SELECT sweep_id FROM survey_sweep WHERE work_order_id = {order})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_video_clip WHERE sweep_id IN (SELECT sweep_id FROM survey_sweep WHERE work_order_id = {order})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM survey_sweep WHERE work_order_id = {order}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM work_order_segment WHERE work_order_id = {order}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM work_order WHERE work_order_id = {order}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pole WHERE pole_id = ANY({poles})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM road_segment WHERE segment_id = {road}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM artifact_version WHERE version_id = {algorithm} OR version_id = {clock} OR version_id = {model} OR version_id = {extractor}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM app_user WHERE user_id = {user}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM administrative_unit WHERE commune_id = {a} OR commune_id = {b}");
        await tx.CommitAsync();
    }
}
