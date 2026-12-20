using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Modularity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LuxMap.Modules.Statistics;

/// <summary>BE-28 — dashboard statistics and report email delivery.</summary>
public sealed class StatisticsModule : ILuxMapModule
{
    public string Name => "Statistics";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<StatisticsService>();
        services.AddScoped<ReportEmailService>();
        services.AddScoped<ReportScheduleService>();
        services.AddSingleton<IScheduledJob, ReportDeliveryJob>();
        services.AddSingleton<IScheduledJob, ReportScheduleJob>();
    }
}
