using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.WorkOrders;

/// <summary>What the engineer saw at one newly located pole, at the time of its position report.</summary>
public sealed record LampStateReport(string PoleId, ObservedLampState State, DateTime ObservedAt);

public sealed record LampStateOutcome(string PoleId, ObservedLampState ObservedLampState, bool Applied, string Reason,
    FixtureStatus? FixtureStatus, string? FaultId);

/// <summary>
/// Publishes the lamp states of a verified pole_gps_update order (drift PG-20). Runs inside the caller's transaction, under its
/// work-order → pole locks and after the poles are placed, and BEFORE the order changes: each fault is saved with its own audit.
/// The statuses themselves are only staged; the caller saves them and audits the returned outcomes on the order.
/// </summary>
public interface ILampStatePublication
{
    Task<IReadOnlyList<LampStateOutcome>> PublishAsync(IReadOnlyCollection<LampStateReport> reports, string workOrderId,
        string reportedBy, DateTime now, CancellationToken ct);
}
