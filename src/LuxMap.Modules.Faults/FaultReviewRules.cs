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
    public static string[] AllowedActions(Fault fault, bool heldByRepair, bool foundAbsent = false, bool reportedToAdmin = false)
    {
        if (heldByRepair || !FaultStatusSets.IsOpen(fault.FaultStatus))
        {
            return [];
        }

        var actions = new List<string>();
        if (fault.FaultStatus == FaultStatus.Detected)
        {
            actions.Add("confirm");
            if (!reportedToAdmin && fault.AdminReportedAt is null) actions.Add("reject");
        }
        else if (RejectableWhenConfirmed(fault, foundAbsent))
        {
            if (!reportedToAdmin && fault.AdminReportedAt is null) actions.Add("reject");
        }

        if (Reclassifiable.Contains(fault.EffectiveType))
        {
            actions.Add("reclassify");
        }

        actions.Add("set_severity");
        actions.Add("edit_note");
        return [.. actions];
    }

    public static bool ReportedToAdmin(Fault fault, IEnumerable<InspectionReportReference>? reports)
        => fault.AdminReportedAt is not null || reports?.Any(r => r.Diagnosis == "iot_measurement_fault"
            && r.Status is "reported" or "completed") == true;

    /// <summary>The only transitions PATCH makes (D-2); the rest belong to repair work orders.</summary>
    public static bool IsReviewTransition(Fault fault, FaultStatus to, bool foundAbsent = false)
        => fault.FaultStatus == FaultStatus.Detected && to is FaultStatus.Confirmed or FaultStatus.Rejected
            || to == FaultStatus.Rejected && RejectableWhenConfirmed(fault, foundAbsent);

    /// <summary>
    /// A confirmed fault raised by a survey observation: an accepted sweep or a confirmed pole photo / clip (WSR-6). Both
    /// are confirmed in bulk (a sweep is accepted whole; the Web confirms every undecided photo when it approves a survey)
    /// and neither decision can be taken back, so this is the Manager's way to drop a false positive.
    /// <paramref name="foundAbsent"/> adds a QR fault whose verified inspection found nothing and none found it present
    /// (<see cref="IFaultInspectionLookup"/>, WSR-7): it cannot be repaired, so it must be closable.
    /// </summary>
    public static bool RejectableWhenConfirmed(Fault fault, bool foundAbsent = false)
        => fault.FaultStatus == FaultStatus.Confirmed
            && (foundAbsent || fault.SourceChannel == SourceChannel.Cv && fault.OriginObservationId is not null
                || fault.OriginPolePhotoId is not null);
}
