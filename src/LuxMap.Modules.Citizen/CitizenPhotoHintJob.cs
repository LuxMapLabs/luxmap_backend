using LuxMap.Persistence.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LuxMap.Modules.Citizen;

/// <summary>CCA-1: bounded, oldest-first hints for pending citizen reports across communes, without waiting for an opening.</summary>
public sealed class CitizenPhotoHintJob(
    JobContextFactory contexts, CitizenPhotoHintService hints, CitizenOptions options, ILogger<CitizenPhotoHintJob> log) : IScheduledJob
{
    public string Name => "citizen_photo_hint";

    public TimeSpan Interval => TimeSpan.FromSeconds(10);

    public Task RunAsync(DateTime now, string correlationId, CancellationToken ct)
        => RunCoreAsync(now, correlationId, null, ct);

    /// <summary>Same core restricted to explicit reports, so tests never analyze another class's rows in the shared database.</summary>
    public Task RunReportsAsync(DateTime now, string correlationId, IReadOnlyCollection<string> reportIds, CancellationToken ct)
        => RunCoreAsync(now, correlationId, reportIds, ct);

    private async Task RunCoreAsync(DateTime now, string correlationId, IReadOnlyCollection<string>? reportIds, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(options.HintJobBudgetSeconds));
        try
        {
            List<CitizenPhotoHintService.Candidate> candidates;
            await using (var scan = contexts.Unscoped())
            {
                var query = CitizenPhotoHintService.Candidates(scan, pendingOnly: true).IgnoreQueryFilters();
                if (reportIds is not null) query = query.Where(p => reportIds.Contains(p.ReportId));
                candidates = await hints.SelectAsync(query, options.HintJobPhotosPerRun, budget.Token);
            }

            foreach (var candidate in candidates)
            {
                budget.Token.ThrowIfCancellationRequested();
                await using var db = contexts.Open(candidate.CommuneId);
                await hints.ProcessAsync(db, JobContextFactory.AuditFor(db, correlationId), candidate, pendingOnly: true, now, budget.Token);
            }
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // Exhausting this job's budget is normal; unfinished photos remain null for a later run.
            log.LogInformation("Citizen photo hint budget exhausted ({Correlation})", correlationId);
        }
    }
}
