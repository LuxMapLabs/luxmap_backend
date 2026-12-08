namespace LuxMap.Modules.Citizen;

/// <summary>CITIZEN-QR P2b limits (D-8), section <c>Citizen</c> in appsettings; a restart applies them.</summary>
public sealed record CitizenOptions
{
    public const string SectionName = "Citizen";

    public int MaxPhotos { get; init; } = 3;

    public long PhotoMaxBytes { get; init; } = 8 * 1024 * 1024;

    /// <summary>Checked from the JPEG header before any decode (review P1 #3).</summary>
    public long PhotoMaxPixels { get; init; } = 40_000_000;

    /// <summary>The cleaned photo is scaled down to this longest edge before it is stored.</summary>
    public int PhotoMaxLongEdge { get; init; } = 2560;

    /// <summary>Photos kept per code per night; beyond it the text is still taken and the photos dropped (review P1 #5).</summary>
    public int PhotosPerCodePerNight { get; init; } = 20;

    /// <summary>Bytes of citizen photos (original + thumbnail) kept per night across the whole system; beyond it, text only.</summary>
    public long PhotoBudgetBytesPerNight { get; init; } = 512L * 1024 * 1024;

    /// <summary>A shared position further than this from the pole is flagged (D-8) — never refused.</summary>
    public double FarFromPoleMeters { get; init; } = 200;

    /// <summary>A review hint for photos whose capture position is farther from the pole than this distance.</summary>
    public double PhotoFarThresholdMeters { get; init; } = 50;

    /// <summary>
    /// P2c (D-9): a photo whose thumbnail averages brighter than this (0..1 luma) is read as a daytime photo and gets an
    /// <c>inconclusive</c> hint — a dark lamp by day is normal, not a fault. Part of the hint's <c>artifact_version</c>.
    /// </summary>
    public double DaylightMeanLuma { get; init; } = 0.45;

    /// <summary>P2c (D-9): photos the model looks at per opening of a report; the rest get their hint on a later opening.</summary>
    public int HintsPerRequest { get; init; } = 6;

    /// <summary>CCA-1: maximum photo attempts per scheduled run, after skipping cooling photos.</summary>
    public int HintJobPhotosPerRun { get; init; } = 6;

    /// <summary>CCA-1: cancellation budget for discovery, object reads, inference and writes; independent of the scheduler lease.</summary>
    public int HintJobBudgetSeconds { get; init; } = 20;

    /// <summary>The whole multipart body the report endpoint will read: every photo at its cap, plus room for the text fields.</summary>
    public long MaxRequestBytes => MaxPhotos * PhotoMaxBytes + 1024 * 1024;

    public void Validate()
    {
        // MaxPhotos is capped at 3 by the schema too (ck_citizen_photo_position): a larger value here would pass the form and
        // then fail the row with a 500 (Codex review P2b #3).
        if (MaxPhotos is < 0 or > 3 || PhotoMaxBytes <= 0 || PhotoMaxPixels <= 0 || PhotoMaxLongEdge is < 320 or > 8192
            || PhotosPerCodePerNight < 0
            || PhotoBudgetBytesPerNight < 0 || !double.IsFinite(FarFromPoleMeters) || FarFromPoleMeters <= 0
            || !double.IsFinite(PhotoFarThresholdMeters) || PhotoFarThresholdMeters <= 0
            || !double.IsFinite(DaylightMeanLuma) || DaylightMeanLuma is <= 0 or > 1 || HintsPerRequest is < 1 or > 50
            || HintJobPhotosPerRun is < 1 or > 50 || HintJobBudgetSeconds is < 1 or > 300)
        {
            throw new InvalidOperationException($"{SectionName} has an out-of-range limit.");
        }
    }
}
