using System.Globalization;
using System.Net;
using System.Text.Json;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace LuxMap.Api.Tests;

/// <summary>
/// SEGMENT-PROXIMITY — <c>GET /assets/segments?near_segment_id=…&amp;radius_m=…</c> lists the other roads nearest first, each with its
/// distance. Every test works in communes of its own, so the lists and totals asserted here are the whole answer.
/// </summary>
[Collection(nameof(AssetDatabaseCollection))]
public sealed class SegmentProximityTests(AssetImportFixture fixture) : IAsyncLifetime
{
    private const string Segments = "/api/v1/assets/segments";
    private const double Lng = 104.9;
    private const double Lat = 9.5;
    private const double MetresPerDegreeLat = 110_570;
    private const double MetresPerDegreeLng = 109_820;

    private readonly List<string> communes = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var owned = communes.ToArray();
        await fixture.QueryAsync(async db =>
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM road_segment WHERE commune_id = ANY({owned})");
            return await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM administrative_unit WHERE commune_id = ANY({owned})");
        });
    }

    [Fact]
    public async Task Roads_come_nearest_point_first_without_the_picked_one_and_undrawn_ones_last()
    {
        var (commune, client) = await NewCommuneAsync();
        var map = await SurroundingsAsync(commune);

        var listed = await ItemsAsync(client, $"{Segments}?near_segment_id={map.Anchor}&page_size=200");

        // The 2 km road starts where the picked one ends: 0 m. Centre to centre it would be 1100 m away, behind the 500 m one.
        Assert.Equal([map.Touching, map.South, map.North, map.Far, map.Undrawn], listed.Select(Id));
        Assert.Equal(0, Metres(listed[0])!.Value, 1.0);
        Assert.Equal(50, Metres(listed[1])!.Value, 1.0);
        Assert.Equal(500, Metres(listed[2])!.Value, 5.0);
        Assert.Equal(3000, Metres(listed[3])!.Value, 30.0);
        Assert.Null(Metres(listed[4]));

        var paged = new List<string>();
        foreach (var page in new[] { 1, 2, 3 })
        {
            var body = await GetAsync(client, $"{Segments}?near_segment_id={map.Anchor}&page_size=2&page={page}");
            Assert.Equal(5, body.GetProperty("total").GetInt32());
            paged.AddRange(body.GetProperty("items").EnumerateArray().Select(Id));
        }

        Assert.Equal(listed.Select(Id), paged);
    }

    [Fact]
    public async Task Without_a_picked_road_the_list_keeps_its_own_order_and_has_no_distance()
    {
        var (commune, client) = await NewCommuneAsync();
        var map = await SurroundingsAsync(commune);

        var listed = await ItemsAsync(client, $"{Segments}?page_size=200");

        Assert.Equal(map.AsWritten, listed.Select(Id));
        Assert.All(listed, item => Assert.Equal(JsonValueKind.Null, item.GetProperty("distance_m").ValueKind));
        var detail = await GetAsync(client, $"{Segments}/{map.Anchor}");
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("segment").GetProperty("distance_m").ValueKind);
    }

    [Fact]
    public async Task Several_picked_roads_take_the_smallest_distance()
    {
        var (commune, client) = await NewCommuneAsync();
        var first = await RoadAsync(commune, (0, 0), (200, 0));
        var second = await RoadAsync(commune, (0, 3000), (200, 3000));
        var nearFirst = await RoadAsync(commune, (0, 100), (200, 100));
        var between = await RoadAsync(commune, (0, 1000), (200, 1000));
        var nearSecond = await RoadAsync(commune, (0, 2950), (200, 2950));

        var listed = await ItemsAsync(client,
            $"{Segments}?near_segment_id={first}&near_segment_id={second}&near_segment_id={first}");

        Assert.Equal([nearSecond, nearFirst, between], listed.Select(Id));
        Assert.Equal(50, Metres(listed[0])!.Value, 1.0);
        Assert.Equal(100, Metres(listed[1])!.Value, 2.0);
        Assert.Equal(1000, Metres(listed[2])!.Value, 10.0);
    }

    [Fact]
    public async Task A_radius_keeps_the_roads_within_it_boundary_included_and_drops_undrawn_ones()
    {
        var (commune, client) = await NewCommuneAsync();
        var map = await SurroundingsAsync(commune);
        var near = $"{Segments}?near_segment_id={map.Anchor}";

        var body = await GetAsync(client, $"{near}&radius_m=600");

        Assert.Equal(3, body.GetProperty("total").GetInt32());
        var listed = body.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([map.Touching, map.South, map.North], listed.Select(Id));

        var edge = Metres(listed[2])!.Value;
        var inside = await ItemsAsync(client, near + "&radius_m=" + edge.ToString("R", CultureInfo.InvariantCulture));
        var outside = await ItemsAsync(client, near + "&radius_m=" + (edge - 0.01).ToString("R", CultureInfo.InvariantCulture));
        Assert.Contains(map.North, inside.Select(Id));
        Assert.DoesNotContain(map.North, outside.Select(Id));
    }

    /// <summary>
    /// The coarse filter is a box in degrees around the picked road. A box even slightly too tight loses roads that are inside the
    /// radius, and does so only near the edge — so plant them there, due east and due north.
    /// </summary>
    [Fact]
    public async Task The_coarse_box_loses_nothing_close_to_the_radius()
    {
        var (commune, client) = await NewCommuneAsync();
        var anchor = await RoadAsync(commune, (0, 0), (200, 0));
        var east = await RoadAsync(commune, (1190, 0), (1300, 0));
        var north = await RoadAsync(commune, (0, 990), (200, 990));

        var listed = await ItemsAsync(client, $"{Segments}?near_segment_id={anchor}&radius_m=1000");

        Assert.Equal([east, north], listed.Select(Id).Order(StringComparer.Ordinal));
        Assert.All(listed, item => Assert.Equal(990, Metres(item)!.Value, 8.0));
    }

    [Fact]
    public async Task Equal_distances_order_by_creation_then_id_length_then_id()
    {
        var (commune, client) = await NewCommuneAsync();
        var anchor = await RoadAsync(commune, (0, 0), (200, 0));
        var older = $"SEG-{Random.Shared.Next(30_000_000, 40_000_000)}";
        var shortId = $"SEG-{Random.Shared.Next(8_000_000, 9_000_000)}";
        var longId = Random.Shared.Next(10_000_000, 20_000_000);
        await RoadsAsync(commune, older);

        // One transaction, one created_at: only the id decides, and as text the 8-digit ids would come before the 7-digit one.
        await RoadsAsync(commune, $"SEG-{longId + 1}", $"SEG-{longId}", shortId);

        var listed = await ItemsAsync(client, $"{Segments}?near_segment_id={anchor}");

        Assert.Equal([older, shortId, $"SEG-{longId}", $"SEG-{longId + 1}"], listed.Select(Id));
        Assert.All(listed, item => Assert.Equal(0, Metres(item)!.Value, 0.001));
    }

    [Fact]
    public async Task A_picked_road_without_a_line_refuses_the_whole_request()
    {
        var (commune, client) = await NewCommuneAsync();
        var drawn = await RoadAsync(commune, (0, 0), (200, 0));
        var undrawn = await UndrawnAsync(commune);

        var error = await ErrorAsync(client, $"{Segments}?near_segment_id={drawn}&near_segment_id={undrawn}", HttpStatusCode.Conflict);

        Assert.Equal("SEGMENT_GEOMETRY_REQUIRED", error.GetProperty("code").GetString());
        Assert.Equal([undrawn], error.GetProperty("details").GetProperty("segment_ids").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task A_picked_road_the_caller_cannot_see_is_404_like_one_that_does_not_exist()
    {
        var (commune, client) = await NewCommuneAsync();
        var (other, _) = await NewCommuneAsync();
        var mine = await RoadAsync(commune, (0, 0), (200, 0));
        var theirs = await RoadAsync(other, (0, 10), (200, 10));

        var error = await ErrorAsync(client,
            $"{Segments}?near_segment_id={mine}&near_segment_id={theirs}&near_segment_id=SEG-000", HttpStatusCode.NotFound);

        Assert.Equal("ASSET_NOT_FOUND", error.GetProperty("code").GetString());
        Assert.Equal(["SEG-000", theirs], error.GetProperty("details").GetProperty("segment_ids").EnumerateArray().Select(x => x.GetString()));
        Assert.Empty(await ItemsAsync(client, $"{Segments}?near_segment_id={mine}"));   // the neighbour's road is not listed either
    }

    [Fact]
    public async Task Commune_id_narrows_the_results_but_not_the_picked_roads()
    {
        var (home, _) = await NewCommuneAsync();
        var (next, _) = await NewCommuneAsync();
        var anchor = await RoadAsync(home, (0, 0), (200, 0));
        await RoadAsync(home, (0, 50), (200, 50));
        var across = await RoadAsync(next, (0, 80), (200, 80));
        var client = fixture.ManagerClientFor(home, next);

        var listed = await ItemsAsync(client, $"{Segments}?near_segment_id={anchor}&commune_id={next}");

        Assert.Equal([across], listed.Select(Id));
        Assert.Equal(80, Metres(listed[0])!.Value, 2.0);
    }

    [Theory]
    [InlineData("radius_m=100", false, "radius_m")]
    [InlineData("radius_m=0", true, "radius_m")]
    [InlineData("radius_m=-1", true, "radius_m")]
    [InlineData("radius_m=50000.1", true, "radius_m")]
    [InlineData("radius_m=NaN", true, "radius_m")]
    [InlineData("radius_m=Infinity", true, "radius_m")]
    [InlineData("radius_m=abc", true, null)]
    [InlineData("near_segment_id=", false, "near_segment_id")]
    public async Task Bad_parameters_are_refused(string query, bool withAnchor, string? field)
    {
        var (commune, client) = await NewCommuneAsync();
        var anchor = await RoadAsync(commune, (0, 0), (200, 0));

        var error = await ErrorAsync(client,
            $"{Segments}?{query}{(withAnchor ? $"&near_segment_id={anchor}" : "")}", HttpStatusCode.BadRequest);

        Assert.Equal("VALIDATION_FAILED", error.GetProperty("code").GetString());
        if (field is not null) Assert.Equal(field, error.GetProperty("details").GetProperty("field").GetString());
    }

    [Fact]
    public async Task At_most_200_roads_can_be_picked_and_the_radius_may_reach_50_km()
    {
        var (commune, client) = await NewCommuneAsync();
        var anchor = await RoadAsync(commune, (0, 0), (200, 0));
        string Picked(int count) => string.Join('&', Enumerable.Range(1, count).Select(i => $"near_segment_id=SEG-0{i:D6}"));

        var tooMany = await ErrorAsync(client, $"{Segments}?{Picked(201)}", HttpStatusCode.BadRequest);
        Assert.Equal("near_segment_id", tooMany.GetProperty("details").GetProperty("field").GetString());
        await ErrorAsync(client, $"{Segments}?{Picked(200)}", HttpStatusCode.NotFound);   // within the cap: looked up
        Assert.Empty(await ItemsAsync(client, $"{Segments}?near_segment_id={anchor}&radius_m=50000"));
    }

    /// <summary>
    /// The shape of the SQL EF really sends: the box on the bare column (what <c>ix_road_segment_geom</c> can serve), and the picked
    /// roads bound as one parameter. Rows cannot show either — a subquery or a wrapped column returns the same answer, only slower.
    /// </summary>
    [Fact]
    public async Task The_query_boxes_the_bare_column_and_binds_the_picked_roads_as_a_parameter()
    {
        var anchors = SegmentNearby.Merge([new LineString([At((0, 0)), At((200, 0))]) { SRID = 4326 }]);

        var sql = await fixture.QueryAsync(db => Task.FromResult(
            new SegmentNearby(["SEG-001"], 1000).Rank(db.Set<RoadSegment>().AsNoTracking(), anchors).ToQueryString()));

        Assert.Contains("ST_Intersects(r.geom, @envelope)", sql, StringComparison.Ordinal);
        Assert.Contains("ST_Distance(ST_Transform(r.geom, 3405), ST_Transform(@anchors, 3405))", sql, StringComparison.Ordinal);
        Assert.Equal(1, sql.Split("FROM road_segment").Length - 1);
    }

    private sealed record Surroundings(string Anchor, string Touching, string South, string North, string Far, string Undrawn, string[] AsWritten);

    /// <summary>Written far-to-near, so the inventory order (creation) is not the distance order.</summary>
    private async Task<Surroundings> SurroundingsAsync(string commune)
    {
        var undrawn = await UndrawnAsync(commune);
        var far = await RoadAsync(commune, (0, 3000), (200, 3000));
        var north = await RoadAsync(commune, (0, 500), (200, 500));
        var anchor = await RoadAsync(commune, (0, 0), (200, 0));
        var south = await RoadAsync(commune, (-300, -50), (3700, -50));
        var touching = await RoadAsync(commune, (200, 0), (2200, 0));
        return new(anchor, touching, south, north, far, undrawn, [undrawn, far, north, anchor, south, touching]);
    }

    private async Task<(string Commune, HttpClient Client)> NewCommuneAsync()
    {
        var commune = await fixture.QueryAsync(async db =>
        {
            using (db.EnterUnscopedSystemWriteBackdoor())
            {
                var unit = new AdministrativeUnit { Name = $"proximity {Guid.NewGuid():N}"[..40] };
                db.Add(unit);
                await db.SaveChangesAsync();
                return unit.CommuneId;
            }
        });
        communes.Add(commune);
        return (commune, fixture.ManagerClientFor(commune));
    }

    /// <summary>A straight road between two points given in metres (east, north) of the class origin.</summary>
    private async Task<string> RoadAsync(string commune, (double East, double North) from, (double East, double North) to)
        => (await SaveAsync(new RoadSegment
        {
            CommuneId = commune, SegmentName = "proximity probe", RoadClass = RoadClass.InterVillage, DataSource = DataSource.Simulated,
            Geom = new LineString([At(from), At(to)]) { SRID = 4326 },
        }))[0];

    private async Task<string> UndrawnAsync(string commune)
        => (await SaveAsync(new RoadSegment
        {
            CommuneId = commune, SegmentName = "undrawn probe", RoadClass = RoadClass.InterVillage, DataSource = DataSource.Simulated,
        }))[0];

    /// <summary>Roads under chosen ids, all starting at the picked road's east end, written in ONE transaction.</summary>
    private Task<string[]> RoadsAsync(string commune, params string[] ids)
        => SaveAsync(ids.Select(id => new RoadSegment
        {
            SegmentId = id, CommuneId = commune, SegmentName = "tie probe", RoadClass = RoadClass.InterVillage, DataSource = DataSource.Simulated,
            Geom = new LineString([At((200, 0)), At((400, 0))]) { SRID = 4326 },
        }).ToArray());

    private Task<string[]> SaveAsync(params RoadSegment[] roads)
        => fixture.QueryAsync(async db =>
        {
            using (db.EnterUnscopedSystemWriteBackdoor())
            {
                db.AddRange(roads);
                await db.SaveChangesAsync();
                return roads.Select(road => road.SegmentId).ToArray();
            }
        });

    private static Coordinate At((double East, double North) metres)
        => new(Lng + metres.East / MetresPerDegreeLng, Lat + metres.North / MetresPerDegreeLat);

    private static string Id(JsonElement item) => item.GetProperty("segment_id").GetString()!;

    private static double? Metres(JsonElement item)
        => item.GetProperty("distance_m") is { ValueKind: JsonValueKind.Number } value ? value.GetDouble() : null;

    private static async Task<JsonElement> GetAsync(HttpClient client, string url, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{url[..Math.Min(url.Length, 200)]}: {response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<JsonElement> ErrorAsync(HttpClient client, string url, HttpStatusCode expected)
        => (await GetAsync(client, url, expected)).GetProperty("error");

    private static async Task<JsonElement[]> ItemsAsync(HttpClient client, string url)
        => (await GetAsync(client, url)).GetProperty("items").EnumerateArray().ToArray();
}
