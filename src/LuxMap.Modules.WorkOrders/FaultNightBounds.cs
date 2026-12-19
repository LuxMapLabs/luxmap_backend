using LuxMap.Modules.Faults;

namespace LuxMap.Modules.WorkOrders;

/// <summary>The agenda's night, for the fault list's <c>from</c> / <c>to</c>.</summary>
public sealed class FaultNightBounds(WorkOrderAgendaOptions agenda) : IFaultNightBounds
{
    public DateTime StartUtc(DateOnly night) => agenda.NightStartUtc(night);
}
