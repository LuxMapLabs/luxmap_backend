using LuxMap.Shared.Modularity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using LuxMap.Shared.Versions;

namespace LuxMap.Modules.Faults;

/// <summary>
/// Faults module — Fault, FaultCluster, status workflow and clustering (BE-18..BE-20, BE-40, BE-41).
/// As of BE-18 it owns the <c>fault</c> and <c>fault_cluster</c> schema (no <c>FaultHistory</c>: the
/// latest decision sits on the <c>fault</c> row; full audit uses shared audit_event). Serves <c>GET /faults</c>
/// (BE-40) and <c>PATCH /faults/{id}</c> (BE-19); <c>POST /faults</c> (BE-41) is still to come.
/// </summary>
public sealed class FaultsModule : ILuxMapModule
{
    public string Name => "Faults";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<LuxMap.Modules.Assets.IPoleRetirementBlockers, PoleRetirementBlockers>();
        services.AddScoped<FaultTransitions>();
        services.AddScoped<FaultQueryService>();
        services.AddScoped<FaultReviewService>();
        services.AddScoped<FaultReportService>();
        services.AddScoped<FaultAdminReportService>();
        services.AddSingleton<LuxMap.Persistence.Jobs.IScheduledJob, FaultAdminEmailJob>();

        // BE-34 — a CV fault names its model; a fault from a pole photo names "{model}+{rules}". A cluster names its clustering
        // model — nothing writes one yet (CV-15), registered so it counts the day something does.
        services.AddSingleton(new VersionedResultColumn("fault", "fault", "detection_model_version", VersionReference.ComposedText, "data_source"));
        services.AddSingleton(new VersionedResultColumn("fault_cluster", "fault_cluster", "clustering_model_version", VersionReference.Text));
    }
}
