namespace LuxMap.Modules.WorkOrders;

/// <summary>Faults originating from an accepted QR report, queried in the current commune scope.</summary>
public interface ICitizenFaultLookup
{
    IQueryable<string> AcceptedFaultIds();
}
