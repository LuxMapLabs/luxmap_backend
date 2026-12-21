using System.Net;
using System.Net.Http.Json;
using LuxMap.Modules.Citizen;
using LuxMap.Modules.Citizen.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LuxMap.Api.Tests;

// Uses CitizenReviewTests' LuxMapTestHost-derived fixture, fake hinter and PhotoStore.
// All job calls restrict report IDs, even though the seed/clock also follow BE-26 (2000–2001).
// AssetImportFixture tears down photos → submissions → reports → faults → QR codes → poles.
public sealed partial class CitizenReviewTests
{
    private static readonly DateTime HintJobNow = new(2001, 3, 10, 5, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime HintReceived = new(2000, 3, 10, 14, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task The_registered_job_hints_an_unopened_report_with_version_and_one_cv_audit_and_ST14_reads_it()
    {
        var report = await JobReportAsync(factory.CommuneId, 1);
        var manager = await ManagerAsync();
        var path = $"/api/v1/statistics/citizen-screening?segment_id={report.SegmentId}&from=2000-03-10&to=2000-03-10";
        var before = await Read(await manager.GetAsync(path));
        Assert.Equal(1, before.GetProperty("sources")[0].GetProperty("by_verdict").GetProperty("not_analyzed").GetInt32());
        var job = HintJob(host);
        Assert.Equal("citizen_photo_hint", job.Name);
        Assert.Equal(TimeSpan.FromSeconds(2), job.Interval);
        Assert.False(host.Services.GetRequiredService<ScheduledJobOptions>().Enabled);

        await job.RunReportsAsync(HintJobNow, "job:citizen_photo_hint:test", [report.Id], CancellationToken.None);

        var photo = Assert.Single(await JobPhotosAsync(report));
        Assert.Equal(CitizenPhotoHint.LampOff, photo.AiHint);
        Assert.Equal(0.8, photo.AiConfidence);
        Assert.Equal(CountingHinter.Version, photo.AiArtifactVersion);
        Assert.Equal(HintJobNow, photo.AiCheckedAt);
        var audit = Assert.Single(await JobAuditsAsync(report));
        Assert.Equal(AuditActorKind.Cv, audit.ActorKind);
        Assert.Null(audit.ActorUserId);
        Assert.Equal(factory.CommuneId, audit.CommuneId);
        Assert.Equal("job:citizen_photo_hint:test", audit.CorrelationId);
        Assert.Contains(photo.PhotoId, audit.AfterState, StringComparison.Ordinal);
        Assert.Contains(CountingHinter.Version, audit.AfterState, StringComparison.Ordinal);
        var after = await Read(await manager.GetAsync(path));
        var verdict = after.GetProperty("sources")[0].GetProperty("by_verdict");
        Assert.Equal(0, verdict.GetProperty("not_analyzed").GetInt32());
        Assert.Equal(1, verdict.GetProperty("cv_off").GetInt32());

        await manager.GetAsync($"{Queue}/{report.Id}");
        Assert.Equal(1, hinter.Calls);
        Assert.Single(await JobAuditsAsync(report));
    }

    /// <summary>CCA-12: a kick analyzes just that report, in the background; with jobs off (the test host) it does nothing at all.</summary>
    [Fact]
    public async Task A_kick_hints_its_report_in_the_background_and_does_nothing_when_jobs_are_off()
    {
        var report = await JobReportAsync(factory.CommuneId, 1);
        host.Services.GetRequiredService<CitizenHintKick>().Kick(report.Id);
        await Task.Delay(300);
        Assert.Null(Assert.Single(await JobPhotosAsync(report)).AiHint);
        Assert.Equal(0, hinter.Calls);

        var kick = new CitizenHintKick(HintJob(host), host.Services.GetRequiredService<Microsoft.Extensions.Hosting.IHostApplicationLifetime>(),
            enabled: true, Microsoft.Extensions.Logging.Abstractions.NullLogger<CitizenHintKick>.Instance);
        kick.Kick(report.Id);

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while ((await JobPhotosAsync(report)).Single().AiHint is null) await Task.Delay(50, deadline.Token);
        var photo = Assert.Single(await JobPhotosAsync(report));
        Assert.Equal(CitizenPhotoHint.LampOff, photo.AiHint);
        Assert.Equal("citizen:hint-kick:" + report.Id, Assert.Single(await JobAuditsAsync(report)).CorrelationId);
    }

    [Fact]
    public async Task Job_and_detail_overlap_runs_both_models_but_writes_only_one_hint_and_audit()
    {
        var report = await JobReportAsync(factory.CommuneId, 1);
        var manager = await ManagerAsync();
        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hinter.ByCallAsync = async (call, ct) =>
        {
            if (call == 2) bothEntered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return new PhotoHint(CitizenPhotoHint.LampOff, 0.8, CountingHinter.Version);
        };
        var job = HintJob(host).RunReportsAsync(HintJobNow, "job:overlap", [report.Id], CancellationToken.None);
        var detail = manager.GetAsync($"{Queue}/{report.Id}");
        try
        {
            await bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            release.TrySetResult();
            await job;
            Assert.Equal(HttpStatusCode.OK, (await detail).StatusCode);
        }
        Assert.Equal(2, hinter.Calls);
        Assert.Single(await JobAuditsAsync(report));
        Assert.Equal(CitizenPhotoHint.LampOff, Assert.Single(await JobPhotosAsync(report)).AiHint);
    }

    [Fact]
    public async Task Job_caps_attempts_oldest_first_across_reports_and_communes_and_skips_cooling_photos_next_run()
    {
        await using var capped = JobHost(("Citizen:HintJobPhotosPerRun", "2"));
        var newest = await JobReportAsync(factory.CommuneId, 1, HintReceived.AddMinutes(2));
        var foreign = await JobReportAsync(factory.ForeignCommuneId, 2, HintReceived.AddMinutes(1));
        var oldest = await JobReportAsync(factory.CommuneId, 1);
        hinter.ByCall = call => call == 1 ? null : new PhotoHint(CitizenPhotoHint.LampOff, 0.8, CountingHinter.Version);
        string[] ids = [newest.Id, foreign.Id, oldest.Id];
        var job = HintJob(capped);

        await job.RunReportsAsync(HintJobNow, "job:cap:first", ids, CancellationToken.None);

        Assert.Equal(2, hinter.Calls);
        Assert.Null(Assert.Single(await JobPhotosAsync(oldest)).AiHint);
        Assert.Null(Assert.Single(await JobPhotosAsync(newest)).AiHint);
        var foreignPhotos = await JobPhotosAsync(foreign);
        Assert.Equal(CitizenPhotoHint.LampOff, foreignPhotos[0].AiHint);
        Assert.Null(foreignPhotos[1].AiHint);
        Assert.Equal(factory.ForeignCommuneId, Assert.Single(await JobAuditsAsync(foreign)).CommuneId);

        await job.RunReportsAsync(HintJobNow, "job:cap:second", ids, CancellationToken.None);

        Assert.Equal(4, hinter.Calls);
        Assert.Null(Assert.Single(await JobPhotosAsync(oldest)).AiHint);
        Assert.All(await JobPhotosAsync(foreign), p => Assert.Equal(CitizenPhotoHint.LampOff, p.AiHint));
        Assert.Equal(CitizenPhotoHint.LampOff, Assert.Single(await JobPhotosAsync(newest)).AiHint);
        Assert.Empty(await JobAuditsAsync(oldest));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("throw")]
    [InlineData("object")]
    public async Task An_unavailable_photo_stays_null_and_does_not_block_the_next_photo(string failure)
    {
        var report = await JobReportAsync(factory.CommuneId, 2);
        if (failure == "object")
        {
            var photo = (await JobPhotosAsync(report))[0];
            Assert.True(photos.Objects.TryRemove((StorageBucket.Citizen, photo.ObjectKey), out _));
        }
        else hinter.ByCall = call => call != 1 ? new PhotoHint(CitizenPhotoHint.LampOff, 0.8, CountingHinter.Version)
            : failure == "null" ? null : throw new InvalidOperationException("Test model unavailable");

        await HintJob(host).RunReportsAsync(HintJobNow, "job:failure", [report.Id], CancellationToken.None);

        var rows = await JobPhotosAsync(report);
        Assert.Null(rows[0].AiHint);
        Assert.Null(rows[0].AiArtifactVersion);
        Assert.Null(rows[0].AiCheckedAt);
        Assert.Equal(CitizenPhotoHint.LampOff, rows[1].AiHint);
        Assert.Single(await JobAuditsAsync(report));
    }

    [Theory]
    [InlineData(CitizenReportStatus.Accepted)]
    [InlineData(CitizenReportStatus.Merged)]
    [InlineData(CitizenReportStatus.Rejected)]
    public async Task The_job_never_analyzes_a_decided_report(CitizenReportStatus status)
    {
        var report = await JobReportAsync(factory.CommuneId, 1);
        await DecideJobReportAsync(report, status);

        await HintJob(host).RunReportsAsync(HintJobNow, "job:decided", [report.Id], CancellationToken.None);

        Assert.Equal(0, hinter.Calls);
        Assert.Null(Assert.Single(await JobPhotosAsync(report)).AiHint);
        Assert.Empty(await JobAuditsAsync(report));
    }

    [Fact]
    public async Task A_decision_during_inference_prevents_the_jobs_write()
    {
        var report = await JobReportAsync(factory.CommuneId, 1);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hinter.ByCallAsync = async (_, ct) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return new PhotoHint(CitizenPhotoHint.LampOff, 0.8, CountingHinter.Version);
        };
        var job = HintJob(host).RunReportsAsync(HintJobNow, "job:decision", [report.Id], CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var manager = await ManagerAsync();
            var decision = await manager.PostAsJsonAsync($"{Queue}/{report.Id}/reject", new { submission_count = 1, reason = "Đã kiểm tra" });
            Assert.Equal(HttpStatusCode.OK, decision.StatusCode);
        }
        finally
        {
            release.TrySetResult();
            await job;
        }
        Assert.Null(Assert.Single(await JobPhotosAsync(report)).AiHint);
        Assert.Empty(await JobAuditsAsync(report));
    }

    [Fact]
    public async Task The_time_budget_cancels_inference_keeps_prior_progress_and_returns_successfully()
    {
        await using var bounded = JobHost(("Citizen:HintJobBudgetSeconds", "3"));
        var report = await JobReportAsync(factory.CommuneId, 3);
        CancellationToken modelToken = default;
        hinter.ByCallAsync = async (call, ct) =>
        {
            modelToken = ct;
            if (call == 2) await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new PhotoHint(CitizenPhotoHint.LampOff, 0.8, CountingHinter.Version);
        };

        await HintJob(bounded).RunReportsAsync(HintJobNow, "job:budget", [report.Id], CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(modelToken.IsCancellationRequested);
        Assert.Equal(2, hinter.Calls);
        var rows = await JobPhotosAsync(report);
        Assert.Equal(CitizenPhotoHint.LampOff, rows[0].AiHint);
        Assert.All(rows.Skip(1), p => Assert.Null(p.AiHint));
        Assert.Single(await JobAuditsAsync(report));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_time_budget_reaches_object_open_and_copy(bool blockCopy)
    {
        var report = await JobReportAsync(factory.CommuneId, 1);
        var blocking = new HintReadStore(photos, blockCopy);
        await using var bounded = Host(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<ICitizenPhotoHinter>(hinter));
            services.Replace(ServiceDescriptor.Singleton<IObjectStore>(blocking));
        }, ("Citizen:HintJobBudgetSeconds", "2"));

        await HintJob(bounded).RunReportsAsync(HintJobNow, "job:read-budget", [report.Id], CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(blocking.ReadToken.IsCancellationRequested);
        Assert.Equal(0, hinter.Calls);
        Assert.Null(Assert.Single(await JobPhotosAsync(report)).AiHint);
        Assert.Empty(await JobAuditsAsync(report));
    }

    [Fact]
    public async Task The_time_budget_cancels_a_blocked_photo_write_and_the_next_run_can_retry()
    {
        var report = await JobReportAsync(factory.CommuneId, 1);
        var photo = Assert.Single(await JobPhotosAsync(report));
        await using var bounded = JobHost(("Citizen:HintJobBudgetSeconds", "2"));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LuxMapDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM citizen_photo WHERE photo_id = {photo.PhotoId} FOR NO KEY UPDATE");

        await HintJob(bounded).RunReportsAsync(HintJobNow, "job:write-budget", [report.Id], CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, hinter.Calls);
        Assert.Null(Assert.Single(await JobPhotosAsync(report)).AiHint);
        Assert.Empty(await JobAuditsAsync(report));
        await transaction.RollbackAsync();
        await HintJob(bounded).RunReportsAsync(HintJobNow, "job:write-retry", [report.Id], CancellationToken.None);
        Assert.Equal(CitizenPhotoHint.LampOff, Assert.Single(await JobPhotosAsync(report)).AiHint);
        Assert.Single(await JobAuditsAsync(report));
    }

    [Fact]
    public async Task Shared_processing_cannot_read_a_foreign_photo_through_a_local_write_context()
    {
        var report = await JobReportAsync(factory.ForeignCommuneId, 1);
        var contexts = host.Services.GetRequiredService<JobContextFactory>();
        CitizenPhotoHintService.Candidate candidate;
        await using (var scan = contexts.Unscoped())
            candidate = await CitizenPhotoHintService.Candidates(scan, pendingOnly: true).IgnoreQueryFilters()
                .SingleAsync(p => p.ReportId == report.Id);
        await using var local = contexts.Open(factory.CommuneId);

        await host.Services.GetRequiredService<CitizenPhotoHintService>().ProcessAsync(local,
            JobContextFactory.AuditFor(local, "job:scope"), candidate, pendingOnly: true, HintJobNow, CancellationToken.None);

        Assert.Equal(0, hinter.Calls);
        Assert.Null(Assert.Single(await JobPhotosAsync(report)).AiHint);
        Assert.Empty(await JobAuditsAsync(report));
    }

    [Fact]
    public async Task Caller_cancellation_propagates_without_saving_or_cooling_the_interrupted_photo()
    {
        var report = await JobReportAsync(factory.CommuneId, 1);
        using var cancelled = new CancellationTokenSource();
        hinter.ByCallAsync = (_, _) =>
        {
            cancelled.Cancel();
            return Task.FromResult<PhotoHint?>(new(CitizenPhotoHint.LampOff, 0.8, CountingHinter.Version));
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HintJob(host).RunReportsAsync(HintJobNow, "job:cancel", [report.Id], cancelled.Token));
        Assert.All(await JobPhotosAsync(report), p => Assert.Null(p.AiHint));
        Assert.Empty(await JobAuditsAsync(report));

        hinter.ByCallAsync = null;
        await HintJob(host).RunReportsAsync(HintJobNow, "job:retry", [report.Id], CancellationToken.None);
        Assert.All(await JobPhotosAsync(report), p => Assert.Equal(CitizenPhotoHint.LampOff, p.AiHint));
    }

    [Fact]
    public async Task Explicit_report_ids_and_empty_ids_cannot_touch_other_pending_reports()
    {
        var included = await JobReportAsync(factory.CommuneId, 1);
        var excluded = await JobReportAsync(factory.ForeignCommuneId, 1, HintReceived.AddDays(-1));
        var job = HintJob(host);
        await job.RunReportsAsync(HintJobNow, "job:empty", [], CancellationToken.None);
        Assert.Equal(0, hinter.Calls);
        await job.RunReportsAsync(HintJobNow, "job:isolated", [included.Id], CancellationToken.None);
        Assert.Equal(1, hinter.Calls);
        Assert.Equal(CitizenPhotoHint.LampOff, Assert.Single(await JobPhotosAsync(included)).AiHint);
        Assert.Null(Assert.Single(await JobPhotosAsync(excluded)).AiHint);
        Assert.Empty(await JobAuditsAsync(excluded));
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(51, 20)]
    [InlineData(6, 0)]
    [InlineData(6, 301)]
    public void Job_limits_are_validated(int count, int seconds)
        => Assert.Throws<InvalidOperationException>(() => new CitizenOptions
        {
            HintJobPhotosPerRun = count, HintJobBudgetSeconds = seconds,
        }.Validate());

    private WebApplicationFactory<Program> JobHost(params (string Key, string Value)[] settings)
        => Host(services => services.Replace(ServiceDescriptor.Singleton<ICitizenPhotoHinter>(hinter)), settings);

    private static CitizenPhotoHintJob HintJob(WebApplicationFactory<Program> server)
        => Assert.Single(server.Services.GetServices<IScheduledJob>().OfType<CitizenPhotoHintJob>());

    private async Task<JobReport> JobReportAsync(string commune, int count, DateTime? received = null)
    {
        var pole = await PlantPoleAsync(commune);
        return await factory.QueryAsync(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var time = received ?? HintReceived;
            var qr = new QrCode
            {
                Code = Guid.NewGuid().ToString("N")[..16], PoleId = pole, CommuneId = commune,
                CreatedBy = factory.ManagerUserId, CreatedAt = time,
            };
            var report = new CitizenReport
            {
                PoleId = pole, CommuneId = commune, DataSource = DataSource.Field, Status = CitizenReportStatus.Pending,
                NightOf = DateOnly.FromDateTime(time), CreatedAt = time, LastSubmittedAt = time,
            };
            db.AddRange(qr, report);
            await db.SaveChangesAsync();
            var submission = new CitizenSubmission
            {
                ReportId = report.ReportId, QrId = qr.QrId, PoleId = pole, CommuneId = commune, ClientOpId = Guid.NewGuid(),
                RequestHash = new string('a', 64), Kind = CitizenReportKind.LampOut, ReceivedAt = time,
            };
            db.Add(submission);
            await db.SaveChangesAsync();
            for (var position = 1; position <= count; position++)
            {
                using var content = new MemoryStream(PhotoStore.Jpeg());
                var stored = await photos.StoreImageAsync(StorageBucket.Citizen, Guid.NewGuid().ToString("N"), content, CancellationToken.None);
                db.Add(new CitizenPhoto
                {
                    SubmissionId = submission.SubmissionId, Position = position, ReceivedAt = time,
                    ObjectKey = stored.OriginalKey, ThumbnailKey = stored.ThumbnailKey,
                    ByteCount = stored.OriginalBytes, ThumbnailBytes = stored.ThumbnailBytes,
                });
            }
            await db.SaveChangesAsync();
            var segment = await db.Set<LuxMap.Modules.Assets.Entities.Pole>().IgnoreQueryFilters()
                .Where(p => p.PoleId == pole).Select(p => p.SegmentId).SingleAsync();
            return new JobReport(report.ReportId, pole, segment!);
        });
    }

    private async Task DecideJobReportAsync(JobReport report, CitizenReportStatus status)
    {
        var fault = status == CitizenReportStatus.Rejected ? null : await PlantFaultAsync(report.PoleId, FaultStatus.Confirmed);
        await factory.QueryAsync(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var row = await db.Set<CitizenReport>().IgnoreQueryFilters().SingleAsync(r => r.ReportId == report.Id);
            row.Status = status;
            row.FaultId = fault;
            row.DecidedBy = factory.ManagerUserId;
            row.DecidedAt = HintJobNow;
            row.DecisionNote = "Test decision";
            await db.SaveChangesAsync();
            return 0;
        });
    }

    private Task<List<CitizenPhoto>> JobPhotosAsync(JobReport report)
        => factory.QueryAsync(db => db.Set<CitizenPhoto>().AsNoTracking()
            .Join(db.Set<CitizenSubmission>().IgnoreQueryFilters(), p => p.SubmissionId, s => s.SubmissionId, (p, s) => new { p, s.ReportId })
            .Where(x => x.ReportId == report.Id).OrderBy(x => x.p.ReceivedAt).ThenBy(x => x.p.PhotoId.Length).ThenBy(x => x.p.PhotoId)
            .Select(x => x.p).ToListAsync());

    private Task<List<AuditEvent>> JobAuditsAsync(JobReport report)
        => factory.QueryAsync(db => db.Set<AuditEvent>().IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.EntityType == AuditEntityType.CitizenReport && e.EntityId == report.Id && e.Action == AuditAction.Analyzed).ToListAsync());

    private sealed class HintReadStore(PhotoStore inner, bool blockCopy) : IObjectStore
    {
        public CancellationToken ReadToken { get; private set; }

        public async Task<Stream> OpenAsync(StorageBucket bucket, string key, CancellationToken cancellationToken = default)
        {
            ReadToken = cancellationToken;
            if (!blockCopy) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HintReadStream(ct => ReadToken = ct);
        }

        public Task<StoredImage> StoreImageAsync(StorageBucket bucket, string id, Stream content, CancellationToken cancellationToken = default)
            => inner.StoreImageAsync(bucket, id, content, cancellationToken);
        public Task<StoredObject> StoreStreamAsync(StorageBucket bucket, string key, Stream content, StreamUpload upload,
            CancellationToken cancellationToken = default) => inner.StoreStreamAsync(bucket, key, content, upload, cancellationToken);
        public Task<Stream> OpenRangeAsync(StorageBucket bucket, string key, long from, long to, CancellationToken cancellationToken = default)
            => inner.OpenRangeAsync(bucket, key, from, to, cancellationToken);
        public Task<bool> ExistsAsync(StorageBucket bucket, string key, CancellationToken cancellationToken = default)
            => inner.ExistsAsync(bucket, key, cancellationToken);
    }

    private sealed class HintReadStream(Action<CancellationToken> copied) : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            copied(cancellationToken);
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    private sealed record JobReport(string Id, string PoleId, string SegmentId);
}
