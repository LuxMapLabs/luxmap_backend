using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LuxMap.Modules.Citizen;

/// <summary>
/// CCA-12: right after a citizen send is committed, analyze that report's photos in the background instead of waiting for the next
/// <c>citizen_photo_hint</c> run. The request never waits for the model; one kick at a time, a send arriving meanwhile is left to the
/// scheduled job. Off when background jobs are off, so a test host never analyzes rows behind a test's back.
/// </summary>
public sealed class CitizenHintKick(
    CitizenPhotoHintJob job, IHostApplicationLifetime lifetime, bool enabled, ILogger<CitizenHintKick> log)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public void Kick(string reportId)
    {
        if (!enabled || !gate.Wait(0)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await job.RunReportsAsync(DateTime.UtcNow, $"citizen:hint-kick:{reportId}", [reportId], lifetime.ApplicationStopping);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // The scheduled job still has the photo: a failed kick only loses the head start.
                log.LogWarning(error, "Immediate hint for citizen report {ReportId} failed", reportId);
            }
            finally
            {
                gate.Release();
            }
        });
    }
}
