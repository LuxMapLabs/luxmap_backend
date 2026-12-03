using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.WorkOrders;

public sealed class WorkOrderFaultEligibility(LuxMapDbContext db, ICitizenFaultLookup citizen)
{
    internal IQueryable<string> AwaitingInspection()
    {
        var inspected = from link in db.Set<WorkOrderFault>()
                        join order in db.Set<WorkOrder>() on link.WorkOrderId equals order.WorkOrderId
                        where link.InspectionOutcome == InspectionOutcome.FaultPresent
                            && order.TaskKind == TaskKind.Inspection && order.WoStatus == WorkOrderStatus.Verified
                        select link.FaultId;
        return citizen.AcceptedFaultIds().Where(id => !inspected.Contains(id));
    }

    internal IQueryable<SchedulingFault> ForScheduling()
    {
        var open = FaultStatusSets.Open.ToArray();
        var awaiting = AwaitingInspection();
        // Schedule uninspected QR faults like detected faults, including previously confirmed ones.
        // The API still displays their actual status.
        return db.Set<Fault>().AsNoTracking().Where(fault => open.Contains(fault.FaultStatus))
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
