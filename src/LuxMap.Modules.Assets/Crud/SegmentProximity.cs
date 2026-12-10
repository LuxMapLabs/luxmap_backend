using System.Net;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using NetTopologySuite.Geometries;

namespace LuxMap.Modules.Assets.Crud;

/// <summary>One road and how far it lies from the picked ones; null metres while it has no line.</summary>
public sealed class SegmentDistance
{
    public required string SegmentId { get; init; }

    public required DateTime CreatedAt { get; init; }

    public required double? Metres { get; init; }
}

/// <summary>"Which roads are near the ones already picked" — SEGMENT-PROXIMITY, drift SP-1…SP-7.</summary>
public sealed record SegmentNearby(IReadOnlyList<string> SegmentIds, double? RadiusM)
{
    /// <summary>The same cap as a survey order's <c>segment_ids</c>.</summary>
    public const int MaxSegments = 200;

    public const double MaxRadiusM = 50_000;

    /// <summary>
    /// A degree is never shorter than this inside Vietnam (the smallest measured on EPSG:3405 is 102 178 m of longitude at 23.4°N), so
    /// padding the coarse box by <c>radius / this</c> cannot drop a road that is inside the radius.
    /// </summary>
    private const double MetresPerDegreeFloor = 100_000;

    /// <summary>Null when the caller asked for neither parameter: the list is then exactly what it was.</summary>
    public static SegmentNearby? From(string[]? segmentIds, double? radiusM)
    {
        if (segmentIds is null or { Length: 0 })
            return radiusM is null ? null : throw OptionalJson.Invalid("radius_m");

        if (segmentIds.Any(string.IsNullOrWhiteSpace)) throw OptionalJson.Invalid("near_segment_id");
        var distinct = segmentIds.Distinct(StringComparer.Ordinal).ToArray();
        if (distinct.Length > MaxSegments) throw OptionalJson.Invalid("near_segment_id");

        // Positive-form range test: NaN fails every comparison, so it is refused here too.
        if (radiusM is { } radius && !(radius > 0 && radius <= MaxRadiusM)) throw OptionalJson.Invalid("radius_m");

        return new(distinct, radiusM);
    }

    /// <summary>
    /// The picked roads as ONE geometry, so the distance to it is the minimum over them. Their lines must already be loaded: handed to
    /// the query as a parameter, PostGIS projects them once instead of once per candidate row (478 ms against 25 ms at 200 picked).
    /// </summary>
    public static MultiLineString Merge(IEnumerable<LineString> lines) => new([.. lines]) { SRID = SpatialConstants.Srid };

    /// <summary>
    /// The candidates nearest first, roads without a line last. Public so a test can read the SQL it becomes.
    /// </summary>
    public IQueryable<SegmentDistance> Rank(IQueryable<RoadSegment> candidates, MultiLineString anchors)
    {
        if (RadiusM is { } radius)
        {
            // Coarse first, on the bare 4326 column so ix_road_segment_geom can serve it; metres only for what is left (BE-10 rule 2).
            var box = anchors.EnvelopeInternal.Copy();
            box.ExpandBy(radius / MetresPerDegreeFloor);
            var envelope = anchors.Factory.ToGeometry(box);
            envelope.SRID = SpatialConstants.Srid;

            candidates = candidates.Where(segment => segment.Geom != null
                && segment.Geom.Intersects(envelope)
                && SpatialFunctions.DistanceMeters(segment.Geom!, anchors) <= radius);
        }

        return candidates
            .Select(segment => new SegmentDistance
            {
                SegmentId = segment.SegmentId,
                CreatedAt = segment.CreatedAt,
                // A road not drawn yet has no distance (RG-9): never hand its NULL line to the function.
                Metres = segment.Geom == null ? null : (double?)SpatialFunctions.DistanceMeters(segment.Geom!, anchors),
            })
            // Connected roads tie at 0 m, so the tiebreakers are the list's usual ones; ids by length first (Contract section 0.3).
            .OrderBy(row => row.Metres == null)
            .ThenBy(row => row.Metres)
            .ThenBy(row => row.CreatedAt)
            .ThenBy(row => row.SegmentId.Length)
            .ThenBy(row => row.SegmentId);
    }

    public static LuxMapException NotFound(IReadOnlyList<string> segmentIds)
        => new(ErrorCodes.AssetNotFound, HttpStatusCode.NotFound,
            "A picked road segment does not exist, or it is outside your permitted commune scope.", Ids(segmentIds));

    public static LuxMapException NoGeometry(IReadOnlyList<string> segmentIds)
        => new(ErrorCodes.SegmentGeometryRequired, HttpStatusCode.Conflict,
            "A picked road segment has no route drawn yet, so no distance can be measured from it.", Ids(segmentIds));

    private static Dictionary<string, object?> Ids(IReadOnlyList<string> segmentIds)
        => new() { ["segment_ids"] = segmentIds.OrderBy(id => id.Length).ThenBy(id => id, StringComparer.Ordinal).ToArray() };
}
