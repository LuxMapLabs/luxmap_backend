using System.Text.Json;
using LuxMap.Modules.Survey.Review;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Api.Tests;

/// <summary>SF-3 chain rule, no database: the same inputs a stored run and cluster keep.</summary>
public sealed class SegmentOutageRulesTests
{
    private const FixtureStatus Out = FixtureStatus.Out, Dim = FixtureStatus.Dim, Normal = FixtureStatus.Normal, Unknown = FixtureStatus.Unknown;

    /// <summary>Poles P1…Pn at 10 m steps on SEG-1; a null status is a pole with no published status at all.</summary>
    private static string[][] Chains(FixtureStatus?[] statuses, int min = 3, int[]? stale = null, string segment = "SEG-1")
    {
        var poles = statuses.Select((_, i) => new SnapshotPole(segment, $"P{i + 1}", (i + 1) * 10, 16, 108 + i * .0001)).ToArray();
        var published = statuses.Select((status, i) => (status, i)).Where(x => x.status is not null)
            .ToDictionary(x => $"P{x.i + 1}", x => x.status!.Value);
        var now = statuses.Select((_, i) => i).Where(i => stale?.Contains(i + 1) != true).Select(i => $"P{i + 1}").ToHashSet();
        return SegmentOutageRules.Chains(poles, published, now, min).Select(c => c.Members.Select(m => m.PoleId).ToArray()).ToArray();
    }

    [Fact]
    public void Three_dark_poles_in_a_row_are_one_chain_and_two_are_none()
    {
        Assert.Equal([["P2", "P3", "P4"]], Chains([Normal, Out, Out, Out, Normal]));
        Assert.Empty(Chains([Normal, Out, Out, Normal, Out]));
    }

    [Fact]
    public void Dim_poles_lengthen_a_chain_but_a_chain_without_any_out_is_not_an_outage()
    {
        Assert.Equal([["P1", "P2", "P3"]], Chains([Dim, Out, Dim]));
        Assert.Empty(Chains([Dim, Dim, Dim, Dim]));
    }

    [Theory]
    [InlineData(FixtureStatus.Normal)]
    [InlineData(FixtureStatus.Unknown)]
    [InlineData(null)]
    public void A_pole_that_is_not_dark_ends_the_chain_whatever_the_reason(FixtureStatus? between)
    {
        // Five dark poles would be one chain; the pole in the middle leaves 2 + 2, and neither reaches three.
        Assert.Empty(Chains([Out, Out, between, Out, Out]));
        Assert.Equal([["P1", "P2", "P3"], ["P5", "P6", "P7"]], Chains([Out, Out, Out, between, Out, Out, Out]));
    }

    [Fact]
    public void The_threshold_is_the_setting_not_a_constant()
    {
        Assert.Equal([["P1", "P2"]], Chains([Out, Out, Normal], min: 2));
        Assert.Empty(Chains([Out, Out, Out, Normal], min: 4));
    }

    [Fact]
    public void A_stale_pole_that_is_still_dark_joins_the_chain_but_a_chain_of_only_stale_poles_is_not_raised()
    {
        Assert.Equal([["P1", "P2", "P3"]], Chains([Out, Out, Out], stale: [2]));
        Assert.Empty(Chains([Out, Out, Out], stale: [1, 2, 3]));
    }

    [Fact]
    public void Order_is_the_stored_chainage_not_the_id_and_segments_never_join()
    {
        // P10 sits between P1 and P2 on the road; by id it would sort last and hide the lit pole in the middle.
        SnapshotPole[] poles = [new("SEG-1", "P1", 10, 16, 108), new("SEG-1", "P10", 20, 16, 108), new("SEG-1", "P2", 30, 16, 108),
            new("SEG-1", "P3", 40, 16, 108), new("SEG-2", "P4", 5, 16, 108)];
        var published = new Dictionary<string, FixtureStatus> { ["P1"] = Out, ["P10"] = Normal, ["P2"] = Out, ["P3"] = Out, ["P4"] = Out };
        Assert.Empty(SegmentOutageRules.Chains(poles, published, published.Keys.ToHashSet(), 3));
        published["P10"] = Out;
        var chain = Assert.Single(SegmentOutageRules.Chains(poles, published, published.Keys.ToHashSet(), 3));
        Assert.Equal(["P1", "P10", "P2", "P3"], chain.Members.Select(m => m.PoleId));
    }

    [Fact]
    public void A_chain_names_the_poles_standing_next_to_it()
    {
        SnapshotPole[] poles = [.. Enumerable.Range(1, 5).Select(i => new SnapshotPole("SEG-1", $"P{i}", i * 10, 16, 108))];
        var middle = new Dictionary<string, FixtureStatus> { ["P1"] = Normal, ["P2"] = Out, ["P3"] = Out, ["P4"] = Out, ["P5"] = Unknown };
        Assert.Equal(["P1", "P5"], Assert.Single(SegmentOutageRules.Chains(poles, middle, middle.Keys.ToHashSet(), 3)).Neighbours);
        var whole = poles.ToDictionary(p => p.PoleId, _ => Out);
        Assert.Empty(Assert.Single(SegmentOutageRules.Chains(poles, whole, whole.Keys.ToHashSet(), 3)).Neighbours);
    }

    [Fact]
    public void The_location_is_the_midpoint_of_the_first_and_last_member()
    {
        SnapshotPole[] poles = [new("SEG-1", "P1", 10, 16.0, 108.0), new("SEG-1", "P2", 20, 16.5, 108.9), new("SEG-1", "P3", 30, 16.2, 108.4)];
        var published = poles.ToDictionary(p => p.PoleId, _ => Out);
        var chain = Assert.Single(SegmentOutageRules.Chains(poles, published, published.Keys.ToHashSet(), 3));
        Assert.Equal(16.1, chain.Location.Lat, 9);
        Assert.Equal(108.2, chain.Location.Lng, 9);
    }

    [Fact]
    public void Only_snapshot_poles_that_carry_a_place_along_a_segment_are_read()
    {
        var snapshot = JsonSerializer.Serialize(new { poles = new object[] {
            new { pole_id = "P1", commune_id = "C", segment_id = "SEG-1", chainage_m = 12.5, geometry_json = "{\"type\":\"Point\",\"coordinates\":[108.25,16.5]}" },
            new { pole_id = "P2", commune_id = "C" } } });
        Assert.Equal([new SnapshotPole("SEG-1", "P1", 12.5, 16.5, 108.25)], SegmentOutageRules.Poles(snapshot));
        Assert.Empty(SegmentOutageRules.Poles("{}"));
    }
}
