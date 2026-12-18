using LuxMap.Modules.Assets.Entities;

namespace LuxMap.Modules.Assets;

internal static class CodeHolders
{
    /// <summary>
    /// The rows an <c>external_ref</c> lookup may match. A retired cabinet keeps its code for history but no longer holds it,
    /// so the same code names a new cabinet. Every lookup by code goes through here.
    /// </summary>
    public static IQueryable<T> HoldingTheirCode<T>(this IQueryable<T> query) where T : class
        => query is IQueryable<ElectricalCabinet> cabinets
            ? (IQueryable<T>)cabinets.Where(cabinet => cabinet.RetiredAt == null)
            : query;
}
