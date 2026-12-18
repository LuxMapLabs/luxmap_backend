using LuxMap.Modules.Assets.Entities;

namespace LuxMap.Modules.Assets;

internal static class CodeHolders
{
    /// <summary>
    /// The rows a code lookup may match. Retired cabinets and poles, and the fittings of retired poles, retain their codes for history
    /// but release them for a replacement. Every current import lookup by code goes through here.
    /// </summary>
    public static IQueryable<T> HoldingTheirCode<T>(this IQueryable<T> query) where T : class
        => query is IQueryable<ElectricalCabinet> cabinets
            ? (IQueryable<T>)cabinets.Where(cabinet => cabinet.RetiredAt == null)
            : query is IQueryable<Pole> poles
                ? (IQueryable<T>)poles.Where(pole => pole.RetiredAt == null)
                : query is IQueryable<Fixture> fixtures
                    ? (IQueryable<T>)fixtures.Where(fixture => !fixture.CodeReleased)
                    : query;
}
