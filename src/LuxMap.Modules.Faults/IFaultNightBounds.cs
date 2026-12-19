namespace LuxMap.Modules.Faults;

/// <summary>
/// Turns a report night into an instant. Nights have ONE definition, on the work-order agenda; WorkOrders implements this so
/// Faults does not reference it.
/// </summary>
public interface IFaultNightBounds
{
    DateTime StartUtc(DateOnly night);
}
