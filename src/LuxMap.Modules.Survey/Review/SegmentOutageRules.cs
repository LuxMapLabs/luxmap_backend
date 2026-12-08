using System.Text.Json;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Modules.Survey.Review;

/// <summary>A pole as the run's GIS snapshot froze it: where it stood along its segment when the sweep was processed.</summary>
public sealed record SnapshotPole(string SegmentId, string PoleId, double ChainageM, double Lat, double Lng);

/// <summary>Consecutive dark poles along one segment — the evidence behind one <c>segment_outage</c> (SF-3).</summary>
/// <param name="Neighbours">The poles standing immediately before and after the run on the same segment — not dark themselves.</param>
public sealed record OutageChain(string SegmentId, SnapshotPole[] Members, string[] Neighbours)
{
    /// <summary>Midpoint of the first and last member: a fault without a pole must say where it is.</summary>
    public (double Lat, double Lng) Location => ((Members[0].Lat + Members[^1].Lat) / 2, (Members[0].Lng + Members[^1].Lng) / 2);
}

/// <summary>
/// SF-3: at least N poles in a row along a segment that are <c>out</c> or <c>dim</c> are ONE cause, not N lamp faults.
/// </summary>
/// <remarks>
/// Pure on purpose: the grouping must be re-derivable from stored inputs (the run's snapshot, the published statuses and
/// the N recorded on the cluster), so nothing here reads the database or today's geometry.
/// </remarks>
public static class SegmentOutageRules
{
    /// <summary>
    /// The snapshot's poles that carry a place along a segment. Snapshots written before the processor recorded
    /// <c>segment_id</c> / <c>chainage_m</c> have none, and then no chain can be built — never guessed from today's geometry.
    /// </summary>
    public static SnapshotPole[] Poles(string snapshot)
    {
        using var json = JsonDocument.Parse(snapshot);
        if (!json.RootElement.TryGetProperty("poles", out var poles)) return [];
        var found = new List<SnapshotPole>();
        foreach (var pole in poles.EnumerateArray())
        {
            if (!pole.TryGetProperty("segment_id", out var segment) || segment.ValueKind != JsonValueKind.String
                || !pole.TryGetProperty("chainage_m", out var chainage) || chainage.ValueKind != JsonValueKind.Number
                || !pole.TryGetProperty("geometry_json", out var geometry) || geometry.ValueKind != JsonValueKind.String) continue;
            using var point = JsonDocument.Parse(geometry.GetString()!);
            var coordinates = point.RootElement.GetProperty("coordinates");
            found.Add(new(segment.GetString()!, pole.GetProperty("pole_id").GetString()!, chainage.GetDouble(),
                coordinates[1].GetDouble(), coordinates[0].GetDouble()));
        }
        return [.. found];
    }

    /// <summary>
    /// Every maximal run of dark poles that is an outage. <paramref name="published"/> is each pole's CURRENT published status
    /// once this accept has written its own; <paramref name="publishedNow"/> the poles whose status this accept wrote.
    /// </summary>
    /// <remarks>
    /// A pole with any other status — <c>normal</c>, <c>unknown</c>, or none at all — ENDS the run: "not seen" is never
    /// evidence of darkness. A run counts only with at least <paramref name="minPoles"/> members, at least one of them
    /// <c>out</c> (three ageing lamps that are each dim against their own baseline share no cause), and at least one written
    /// by this accept (a late accept of an old sweep must not raise an outage purely from what newer sweeps published).
    /// Both sides of the road are one run: order is the chainage alone.
    /// </remarks>
    public static OutageChain[] Chains(IEnumerable<SnapshotPole> poles, IReadOnlyDictionary<string, FixtureStatus> published,
        IReadOnlySet<string> publishedNow, int minPoles)
    {
        var chains = new List<OutageChain>();
        foreach (var segment in poles.GroupBy(pole => pole.SegmentId)
            .OrderBy(group => group.Key.Length).ThenBy(group => group.Key, StringComparer.Ordinal))
        {
            var ordered = segment.OrderBy(pole => pole.ChainageM).ThenBy(pole => pole.PoleId.Length)
                .ThenBy(pole => pole.PoleId, StringComparer.Ordinal).ToArray();
            var run = new List<SnapshotPole>();
            // `end` is the index of the pole that ended the run, or the count when the segment ended it.
            void Close(int end)
            {
                if (run.Count >= minPoles && run.Any(pole => published[pole.PoleId] == FixtureStatus.Out)
                    && run.Any(pole => publishedNow.Contains(pole.PoleId)))
                {
                    var start = end - run.Count;
                    string?[] around = [start > 0 ? ordered[start - 1].PoleId : null, end < ordered.Length ? ordered[end].PoleId : null];
                    chains.Add(new(segment.Key, [.. run], [.. around.OfType<string>()]));
                }
                run.Clear();
            }
            for (var i = 0; i < ordered.Length; i++)
            {
                if (published.TryGetValue(ordered[i].PoleId, out var status) && status is FixtureStatus.Out or FixtureStatus.Dim) run.Add(ordered[i]);
                else Close(i);
            }
            Close(ordered.Length);
        }
        return [.. chains];
    }
}
