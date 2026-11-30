using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.IOT;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Modules.IOT.Jobs;
using LuxMap.Persistence.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class FixtureRuntimeTests(AssetImportFixture fixture)
{
    private static readonly DateTime Start = new(2026, 11, 29, 16, 59, 58, DateTimeKind.Utc);

    [Fact]
    public void Actual_state_consecutive_sequences_count_across_midnight_but_not_missing_data_or_restarts()
    {
        var evidence = new[] { Sample(1, 0, true), Sample(2, 1, true), Sample(3, 2, false),
            Sample(4, 3, true), Sample(6, 5, true), Sample(7, 40, true), Sample(8, 41, false) };
        var spans = FixtureRuntimeJob.BuildSpans(evidence);
        Assert.Equal(3, spans.Count);
        Assert.Equal(3, FixtureRuntimeJob.CountSeconds(spans, [Binding("a", "f", Start)], Start, Start.AddMinutes(2)));
        var reboot = Sample(1, 42, true); reboot.SessionId = "reboot";
        Assert.Equal(3, FixtureRuntimeJob.BuildSpans(evidence.Append(reboot)).Count);
        var backwards = new[] { Sample(1, 2, true), Sample(2, 1, false) };
        Assert.Empty(FixtureRuntimeJob.BuildSpans(backwards));
        var newSource = Sample(2, 1, false); newSource.WindowFrom = Start.AddSeconds(1);
        Assert.Empty(FixtureRuntimeJob.BuildSpans([Sample(1, 0, true), newSource]));
    }

    [Fact]
    public void Replacement_and_overlapping_evidence_never_double_count_or_inherit_old_hours()
    {
        FixtureRuntimeJob.Span[] spans = [new("f", Start, Start.AddSeconds(10)), new("f", Start.AddSeconds(5), Start.AddSeconds(15))];
        var old = Binding("old", "f", Start); old.Until = Start.AddSeconds(7);
        var replacement = Binding("new", "f", Start.AddSeconds(9));
        Assert.Equal(7, FixtureRuntimeJob.CountSeconds(spans, [old], Start, Start.AddSeconds(30)));
        Assert.Equal(6, FixtureRuntimeJob.CountSeconds(spans, [replacement], Start, Start.AddSeconds(30)));
    }

    [Fact]
    public async Task Backfill_rebuilds_durations_duplicate_replay_is_idempotent_and_api_exposes_remaining_hours()
    {
        var rigHelper = new LightingTestRig(fixture);
        var rig = await rigHelper.RigAsync(issueSecret: false);
        var pole = await rigHelper.NewPoleAsync(rig.Segment, rig.Feeders[0]);
        var client = await fixture.ManagerClientAsync();
        var body = Body(pole, .001);
        var created = await client.PostAsJsonAsync("/api/v1/assets/fixtures", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = created.Headers.Location!.OriginalString.Split('/')[^1];
        var contexts = fixture.Services.GetRequiredService<JobContextFactory>();
        var begin = new DateTime(DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond,
            DateTimeKind.Utc).AddMinutes(-2);
        var now = begin.AddMinutes(1);
        await using (var db = contexts.Open(fixture.CommuneId))
        {
            await FixtureRuntimeJob.SynchronizeAsync(db, begin, default, [rig.Feeders[0]]);
            FeederTelemetryBinding[] owners = [new(rig.Node, "bridge", "device", new DateTimeOffset(begin), null)];
            IotFeederArchivedSample Reading(long sequence, int seconds, string state) => new(sequence,
                new(new(begin.AddSeconds(seconds).AddHours(7).ToString("yyyy-MM-ddTHH:mm:ss"), "session", sequence, "AUTO", state, 10, 5, 90, 450),
                    new DateTimeOffset(now), "bridge"), rig.Node, "bridge");
            var first = Reading(1, 0, "ON"); var third = Reading(3, 10, "OFF");
            await FixtureRuntimeJob.ApplyAsync(db, rig.Feeders[0], fixture.CommuneId, owners, [first, third], now, false, NullLogger.Instance, default);
            Assert.Equal(0, (await db.Set<Fixture>().SingleAsync(f => f.FixtureId == id)).TotalOnSeconds);
            var second = Reading(2, 5, "ON");
            await FixtureRuntimeJob.ApplyAsync(db, rig.Feeders[0], fixture.CommuneId, owners, [second], now, false, NullLogger.Instance, default);
            await FixtureRuntimeJob.ApplyAsync(db, rig.Feeders[0], fixture.CommuneId, owners, [third, first, second], now, false, NullLogger.Instance, default);
            Assert.Equal(10, (await db.Set<Fixture>().SingleAsync(f => f.FixtureId == id)).TotalOnSeconds);
            Assert.Equal(3, await db.Set<FixtureRuntimeSample>().CountAsync(s => s.FeederId == rig.Feeders[0]));
            // Retiring today must retain observed hours from today, not clip them at midnight.
            await FixtureRuntimeJob.SynchronizeAsync(db, now, default, [rig.Feeders[0]]);
            var old = await db.Set<Fixture>().SingleAsync(f => f.FixtureId == id);
            old.RemovedDate = DateOnly.FromDateTime(now.AddHours(7));
            await db.SaveChangesAsync();
            await FixtureRuntimeJob.SynchronizeAsync(db, now.AddSeconds(1), default, [rig.Feeders[0]]);
            await FixtureRuntimeJob.ApplyAsync(db, rig.Feeders[0], fixture.CommuneId, owners, [], now.AddSeconds(1), true, NullLogger.Instance, default);
            Assert.Equal(10, old.TotalOnSeconds);
            old.RemovedDate = null; // Keep the fixture active for the API assertions below.
            await db.SaveChangesAsync();
        }
        foreach (var (route, property) in new[] { ($"/api/v1/assets/poles/{pole}", "active_fixture"), ($"/api/v1/map/poles/{pole}", "fixture") })
        {
            var response = await client.GetAsync(route);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            var lamp = (property == "active_fixture" ? json.GetProperty("pole") : json).GetProperty(property);
            Assert.Equal(10d / 3600, lamp.GetProperty("total_on_hours").GetDouble(), 8);
            Assert.Equal(.001 - 10d / 3600, lamp.GetProperty("remaining_lifetime_hours").GetDouble(), 8);
        }
        await using var foreign = contexts.Open("COM-NOT-OWNED");
        Assert.Empty(await foreign.Set<FixtureRuntimeSample>().ToListAsync());
    }

    [Fact]
    public async Task Rated_lifetime_is_optional_validated_and_legacy_update_does_not_clear_it()
    {
        var helper = new LightingTestRig(fixture);
        var cabinet = await helper.NewCabinetAsync();
        var segment = await helper.NewSegmentAsync();
        var feeder = await helper.NewFeederAsync(cabinet);
        var pole = await helper.NewPoleAsync(segment, feeder);
        var client = await fixture.ManagerClientAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/assets/fixtures", Body(pole, -1))).StatusCode);
        var created = await client.PostAsJsonAsync("/api/v1/assets/fixtures", Body(pole, 50000));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = created.Headers.Location!.OriginalString.Split('/')[^1];
        var edit = new Dictionary<string, object?> { ["fixture_type"] = "led_road_lamp", ["power_source"] = "grid",
            ["lamp_watt"] = 100, ["lamp_count"] = 1, ["install_date"] = "2026-01-01" };
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/v1/assets/fixtures/{id}", edit)).StatusCode);
        var detail = await client.GetFromJsonAsync<JsonElement>($"/api/v1/map/poles/{pole}");
        Assert.Equal(50000, detail.GetProperty("fixture").GetProperty("rated_lifetime_hours").GetDouble());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("fixture").GetProperty("total_on_hours").ValueKind);
        edit["rated_lifetime_hours"] = null;
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/v1/assets/fixtures/{id}", edit)).StatusCode);
        detail = await client.GetFromJsonAsync<JsonElement>($"/api/v1/map/poles/{pole}");
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("fixture").GetProperty("remaining_lifetime_hours").ValueKind);
    }

    private static object Body(string pole, double rated) => new { pole_id = pole, fixture_type = "led_road_lamp",
        power_source = "grid", lamp_watt = 100, lamp_count = 1, install_date = "2026-01-01",
        data_source = "calibration_rig", rated_lifetime_hours = rated };
    private static FixtureRuntimeBinding Binding(string fixtureId, string feeder, DateTime from) => new()
    { CommuneId = "c", FixtureId = fixtureId, FeederId = feeder, From = from, LastObservedAt = from };
    private static FixtureRuntimeSample Sample(long sequence, int seconds, bool on) => new()
    { CommuneId = "c", FeederId = "f", SampleKey = sequence.ToString(), NodeId = "n", ServerId = "s", DeviceId = "d",
        SessionId = "session", WindowFrom = Start, Sequence = sequence, MeasuredAt = Start.AddSeconds(seconds), IsOn = on };
}
