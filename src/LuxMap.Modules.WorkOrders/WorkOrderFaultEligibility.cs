using LuxMap.Modules.Faults;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.WorkOrders;

public sealed class WorkOrderFaultEligibility(LuxMapDbContext db, ICitizenFaultLookup citizen) : IFaultInspectionLookup
{
    /// <remarks>
    /// <c>IgnoreQueryFilters</c> for the same reason as <see cref="ActiveWorkOrderLookup.ActiveRepairsAsync"/>: the assignee
    /// filter would hide an inspection done by someone else. Scope holds through the caller's already-scoped ids.
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, bool>> AwaitingInspectionAsync(IReadOnlyCollection<string> faultIds,
        CancellationToken ct)
    {
        if (faultIds.Count == 0) return new Dictionary<string, bool>(StringComparer.Ordinal);
        var absent = Inspected(InspectionOutcome.FaultAbsent);
        return await AwaitingInspection().IgnoreQueryFilters().Where(id => faultIds.Contains(id))
            .Select(id => new { Id = id, Absent = absent.Contains(id) })
            .Distinct().ToDictionaryAsync(x => x.Id, x => x.Absent, StringComparer.Ordinal, ct);
    }

    public async Task<IReadOnlyDictionary<string, InspectionReportReference[]>> ReportsAsync(IReadOnlyCollection<string> faultIds, CancellationToken ct)
    {
        var rows = await db.Set<IotInspectionReport>().AsNoTracking().Where(r => faultIds.Contains(r.FaultId)
            && db.Set<WorkOrder>().Any(w => w.WorkOrderId == r.WorkOrderId)).OrderByDescending(r => r.ReportedAt).ToListAsync(ct);
        return rows.GroupBy(r => r.FaultId).ToDictionary(g => g.Key, g => g.Select(r => new InspectionReportReference(
            r.ReportId, r.WorkOrderId, r.Diagnosis, IotInspectionReportService.Status(r), r.ReportedAt)).ToArray());
    }

    internal IQueryable<string> MeasurementFaultIds(string workOrderId)
        => db.Set<IotInspectionReport>().Where(r => r.WorkOrderId == workOrderId && r.SupersededAt == null
            && r.Diagnosis == "iot_measurement_fault").Select(r => r.FaultId);

    internal IQueryable<string> PendingMeasurementFaultIds()
        => db.Set<IotInspectionReport>().Where(r => r.SupersededAt == null && r.CompletedAt == null
            && r.Diagnosis == "iot_measurement_fault" && r.ReportId == db.Set<IotInspectionReport>()
                .Where(other => other.FaultId == r.FaultId && other.SupersededAt == null)
                .OrderByDescending(other => other.ReportedAt).ThenByDescending(other => other.ReportId)
                .Select(other => other.ReportId).First()).Select(r => r.FaultId);

    internal IQueryable<string> AwaitingInspection()
    {
        var present = Inspected(InspectionOutcome.FaultPresent);
        return citizen.AcceptedFaultIds().Where(id => !present.Contains(id));
    }

    /// <summary>Faults a verified inspection reported with <paramref name="outcome"/>.</summary>
    private IQueryable<string> Inspected(InspectionOutcome outcome)
        => from link in db.Set<WorkOrderFault>()
           join order in db.Set<WorkOrder>() on link.WorkOrderId equals order.WorkOrderId
           where (outcome == InspectionOutcome.FaultPresent
                    ? link.InspectionOutcome == InspectionOutcome.FaultPresent && !db.Set<IotInspectionReport>().Any(r =>
                        r.WorkOrderId == link.WorkOrderId && r.FaultId == link.FaultId && r.SupersededAt == null && r.Diagnosis == "iot_measurement_fault")
                    : link.InspectionOutcome == outcome || (outcome == InspectionOutcome.FaultAbsent && db.Set<IotInspectionReport>().Any(r =>
                        r.WorkOrderId == link.WorkOrderId && r.FaultId == link.FaultId && r.SupersededAt == null && r.Diagnosis == "iot_measurement_fault")))
               && order.TaskKind == TaskKind.Inspection && order.WoStatus == WorkOrderStatus.Verified
           select link.FaultId;

    internal IQueryable<SchedulingFault> ForScheduling()
    {
        var open = FaultStatusSets.Open.ToArray();
        var awaiting = AwaitingInspection();
        var pending = PendingMeasurementFaultIds();
        // Schedule uninspected QR faults like detected faults, including previously confirmed ones.
        // The API still displays their actual status.
        return db.Set<Fault>().AsNoTracking().Where(fault => open.Contains(fault.FaultStatus) && fault.AdminReportedAt == null && !pending.Contains(fault.FaultId)
                && (fault.PoleId == null || db.Set<Pole>().Any(p => p.PoleId == fault.PoleId && p.RetiredAt == null)))
            .Select(fault => new SchedulingFault
            {
                Fault = fault,
                Status = awaiting.Contains(fault.FaultId) ? FaultStatus.Detected : fault.FaultStatus,
            });
    }

    internal sealed class SchedulingFault
    {
        public required Fault Fault { get; init; }
        public FaultStatus Status { get; init; }
    }
}
