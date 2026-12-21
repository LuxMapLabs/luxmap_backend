using LuxMap.Modules.Assets;
using LuxMap.Modules.WorkOrders;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Modularity;
using LuxMap.Shared.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using LuxMap.Shared.Versions;

namespace LuxMap.Modules.Citizen;

/// <summary>CITIZEN-QR — QR codes on poles (P2a), the public report form (P2b), the Manager's review (P2c) (D-19).</summary>
public sealed class CitizenModule : ILuxMapModule
{
    public string Name => "Citizen";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<LuxMap.Modules.Assets.IPoleRetirementBlockers, PoleRetirementBlockers>();
        services.AddScoped<QrCodeService>();
        services.AddScoped<IPoleQrCodes>(provider => provider.GetRequiredService<QrCodeService>());

        // P2b — the public form.
        var options = configuration.GetSection(CitizenOptions.SectionName).Get<CitizenOptions>() ?? new CitizenOptions();
        options.Validate();
        services.AddSingleton(options);
        services.AddSingleton<CitizenScopeFactory>();
        services.AddScoped<PublicReportService>();

        // P2c — the Manager's review.
        services.AddScoped<CitizenReviewService>();
        services.AddScoped<ICitizenFaultLookup, CitizenFaultLookup>();
        services.AddSingleton<ICitizenPhotoHinter, YoloCitizenPhotoHinter>();
        services.AddSingleton<CitizenHintBackoff>();
        services.AddSingleton<CitizenPhotoHintService>();
        services.AddSingleton<CitizenPhotoHintJob>();
        services.AddSingleton<IScheduledJob>(provider => provider.GetRequiredService<CitizenPhotoHintJob>());
        var jobsEnabled = configuration.GetSection(ScheduledJobOptions.SectionName).Get<ScheduledJobOptions>()?.Enabled ?? true;
        services.AddSingleton(provider => new CitizenHintKick(provider.GetRequiredService<CitizenPhotoHintJob>(),
            provider.GetRequiredService<Microsoft.Extensions.Hosting.IHostApplicationLifetime>(), jobsEnabled,
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<CitizenHintKick>>()));

        // BE-35 — what this table holds in the store, for the storage totals and the orphan check.
        services.AddSingleton(StoredObjectColumn.Original(StorageBucket.Citizen, "citizen_photo"));
        services.AddSingleton(StoredObjectColumn.Thumbnail(StorageBucket.Citizen, "citizen_photo"));

        // BE-34 — a citizen photo's AI hint carries only "{model}+{rules}", no bare model version.
        services.AddSingleton(new VersionedResultColumn("citizen_photo", "citizen_photo", "ai_artifact_version", VersionReference.ComposedText));
    }
}
