namespace LuxMap.Modules.Faults;

/// <summary>
/// Which faults still need a field inspection before a repair (WSR-2). Declared here, implemented by WorkOrders, which
/// knows both the inspection outcomes and, through its own port, the QR origin of a fault.
/// </summary>
/// <remarks>The answer is a fact about the fault: it does not depend on which work orders the caller may open.</remarks>
public interface IFaultInspectionLookup
{
    /// <summary>
    /// For those of <paramref name="faultIds"/> that come from an accepted QR report and have no verified inspection
    /// finding the fault present: fault_id → whether a verified inspection found it absent (WSR-7). Ids must come from a
    /// commune-scoped read.
    /// </summary>
    Task<IReadOnlyDictionary<string, InspectionReportReference[]>> ReportsAsync(IReadOnlyCollection<string> faultIds, CancellationToken ct)
        => Task.FromResult<IReadOnlyDictionary<string, InspectionReportReference[]>>(new Dictionary<string, InspectionReportReference[]>());
    Task<IReadOnlyDictionary<string, bool>> AwaitingInspectionAsync(IReadOnlyCollection<string> faultIds, CancellationToken ct);
}

public sealed record InspectionReportReference(Guid ReportId, string WorkOrderId, string Diagnosis, string Status, DateTime ReportedAt);
