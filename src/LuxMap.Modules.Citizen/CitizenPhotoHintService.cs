using LuxMap.Modules.Citizen.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LuxMap.Modules.Citizen;

/// <summary>Shared optional hint processing for the scheduled job and the Manager's detail fallback.</summary>
public sealed class CitizenPhotoHintService(
    ICitizenPhotoHinter hinter, CitizenHintBackoff backoff, IObjectStore store, ILogger<CitizenPhotoHintService> log)
{
    private static IQueryable<CitizenReport> Reports(LuxMapDbContext db, bool pendingOnly)
        => db.Set<CitizenReport>().Where(r => !pendingOnly || r.Status == CitizenReportStatus.Pending);

    /// <summary>Photos reached through their report's scope, oldest first; only job discovery ignores query filters.</summary>
    public static IQueryable<Candidate> Candidates(LuxMapDbContext db, bool pendingOnly)
        => from p in db.Set<CitizenPhoto>().AsNoTracking()
           join s in db.Set<CitizenSubmission>() on p.SubmissionId equals s.SubmissionId
           join r in Reports(db, pendingOnly) on s.ReportId equals r.ReportId
           where p.AiHint == null
           orderby p.ReceivedAt, p.PhotoId.Length, p.PhotoId
           select new Candidate
           {
               PhotoId = p.PhotoId, ReportId = r.ReportId, CommuneId = r.CommuneId,
               ObjectKey = p.ObjectKey, ThumbnailKey = p.ThumbnailKey,
           };

    /// <summary>The cap counts attempts, after skipping cooling photos, for both entry points.</summary>
    public async Task<List<Candidate>> SelectAsync(IQueryable<Candidate> query, int limit, CancellationToken ct)
    {
        var selected = new List<Candidate>();
        await foreach (var photo in query.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (backoff.IsCooling(photo.PhotoId)) continue;
            selected.Add(photo);
            if (selected.Count >= limit) break;
        }
        return selected;
    }

    /// <summary>
    /// Inference holds no locks. The write locks report → photo, rechecks eligibility and null hint, then saves one finding and audit.
    /// The report lock serialises the pending check with decisions; no path here takes a pole or fault lock.
    /// </summary>
    public async Task ProcessAsync(LuxMapDbContext db, IAuditTrail audit, Candidate candidate, bool pendingOnly,
        DateTime now, CancellationToken ct)
    {
        // Re-establish ownership through the scoped report/submission: CitizenPhoto itself has no commune filter.
        var photo = await Candidates(db, pendingOnly)
            .SingleOrDefaultAsync(p => p.ReportId == candidate.ReportId && p.PhotoId == candidate.PhotoId, ct);
        if (photo is null || backoff.IsCooling(photo.PhotoId)) return;

        PhotoHint? hint;
        try
        {
            await using var original = new MemoryStream();
            await using var thumbnail = new MemoryStream();
            await using (var stored = await store.OpenAsync(StorageBucket.Citizen, photo.ObjectKey, ct))
                await stored.CopyToAsync(original, ct);
            await using (var stored = await store.OpenAsync(StorageBucket.Citizen, photo.ThumbnailKey, ct))
                await stored.CopyToAsync(thumbnail, ct);
            hint = await hinter.HintAsync(original, thumbnail, ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogWarning(error, "Citizen photo {PhotoId} could not be analyzed", photo.PhotoId);
            backoff.Failed(photo.PhotoId);
            return;
        }

        ct.ThrowIfCancellationRequested();
        if (hint is null)
        {
            log.LogWarning("Citizen photo {PhotoId} has no AI hint; retry after cooldown", photo.PhotoId);
            backoff.Failed(photo.PhotoId);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM citizen_report WHERE report_id = {photo.ReportId} AND commune_id = {photo.CommuneId} FOR UPDATE", ct);
        if (!await Reports(db, pendingOnly).AnyAsync(r => r.ReportId == photo.ReportId, ct)) return;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM citizen_photo WHERE photo_id = {photo.PhotoId} FOR UPDATE", ct);
        var row = await db.Set<CitizenPhoto>().SingleOrDefaultAsync(p => p.PhotoId == photo.PhotoId && p.AiHint == null, ct);
        if (row is null) return; // Another opening or job saved the hint first.

        row.AiHint = hint.Label;
        row.AiConfidence = hint.Label == CitizenPhotoHint.Inconclusive ? null : hint.Confidence;
        row.AiArtifactVersion = hint.ArtifactVersion;
        row.AiCheckedAt = now;
        audit.Record(new(now, AuditActorKind.Cv, null, null, photo.CommuneId, AuditEntityType.CitizenReport, photo.ReportId,
            AuditAction.Analyzed, null,
            new { photos = new[] { new { row.PhotoId, row.AiHint, row.AiConfidence, row.AiArtifactVersion } } }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
    }

    public sealed class Candidate
    {
        public required string PhotoId { get; init; }
        public required string ReportId { get; init; }
        public required string CommuneId { get; init; }
        public required string ObjectKey { get; init; }
        public required string ThumbnailKey { get; init; }
    }
}
