using LuxMap.Modules.Faults.Entities;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.Faults;

/// <summary>Completion rule for inspected measurement handoffs and historical reconciliation.</summary>
public static class FaultAdminCompletion
{
    public static object Snapshot(Fault fault) => new { fault.FaultStatus, fault.AdminReportedAt,
        fault.AdminReportedBy, fault.AdminCompletedAt, fault.AdminCompletedBy, fault.AdminCompletionNote,
        fault.ResolvedAt, fault.ResolvedBy, fault.UpdatedAt };

    public static void Apply(Fault fault, DateTime at, string? by, string? note)
    {
        fault.AdminCompletedAt ??= at;
        fault.AdminCompletedBy ??= by;
        fault.AdminCompletionNote ??= note;
        if (FaultStatusSets.IsOpen(fault.FaultStatus))
        {
            fault.FaultStatus = FaultStatus.Resolved;
            fault.ResolvedAt = at;
            fault.ResolvedBy = by;
        }
        fault.UpdatedAt = at;
    }
}
