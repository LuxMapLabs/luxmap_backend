using LuxMap.Modules.Faults.Entities;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.Faults;

/// <summary>What a Manager may still do to a fault (BE-19). One source for <c>allowed_actions</c> and PATCH.</summary>
public static class FaultReviewRules
{
    /// <summary>The only types a Manager may move a fault between (D-4).</summary>
    public static readonly IReadOnlyList<FaultType> Reclassifiable = [FaultType.LampOut, FaultType.LampDim];

    /// <summary>
    /// A fault is reviewable while it is open and no repair holds it (WO-10). Advisory for the UI:
    /// a concurrent change can still turn the PATCH into a 409.
    /// </summary>
    public static string[] AllowedActions(Fault fault, bool heldByRepair)
    {
        if (heldByRepair || !FaultStatusSets.IsOpen(fault.FaultStatus))
        {
            return [];
        }

        var actions = new List<string>();
        if (fault.FaultStatus == FaultStatus.Detected)
        {
            actions.Add("confirm");
            actions.Add("reject");
        }
        else if (RejectableWhenConfirmed(fault))
        {
            actions.Add("reject");
        }

        if (Reclassifiable.Contains(fault.EffectiveType))
        {
            actions.Add("reclassify");
        }

        actions.Add("set_severity");
        actions.Add("edit_note");
        return [.. actions];
    }

    /// <summary>The only transitions PATCH makes (D-2); the rest belong to repair work orders.</summary>
    public static bool IsReviewTransition(Fault fault, FaultStatus to)
        => fault.FaultStatus == FaultStatus.Detected && to is FaultStatus.Confirmed or FaultStatus.Rejected
            || to == FaultStatus.Rejected && RejectableWhenConfirmed(fault);

    /// <summary>
    /// A confirmed fault raised by an accepted sweep (WSR-6). Accepting a sweep confirms every fault it raises (WSR-4) and
    /// cannot leave out single poles, so this is the Manager's only way to drop a CV false positive. Photo faults are
    /// excluded: each photo was already decided on its own.
    /// </summary>
    public static bool RejectableWhenConfirmed(Fault fault)
        => fault.FaultStatus == FaultStatus.Confirmed && fault.SourceChannel == SourceChannel.Cv && fault.OriginObservationId is not null;
}
