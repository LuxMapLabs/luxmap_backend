using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace LuxMap.Api.Tests;

// Reuses WorkOrderTests' isolated per-test WO communes/accounts, AssetDatabaseCollection and FK-safe teardown.
public partial class WorkOrderTests
{
    private const string PreviewRoute = Route + "/auto-dispatch/preview";

    // EF does not promise that user "a" is inserted (so numbered) before "b": tie-breaks are by user_id, so tests name the engineers by ID order.
    private AppUser Eng(string key) => key switch
    {
        "lower" => new[] { users["a"], users["b"] }.OrderBy(u => u.UserId.Length).ThenBy(u => u.UserId, StringComparer.Ordinal).First(),
        "higher" => new[] { users["a"], users["b"] }.OrderBy(u => u.UserId.Length).ThenBy(u => u.UserId, StringComparer.Ordinal).Last(),
        _ => users[key],
    };

    private async Task WithDispatchClient(Func<HttpClient, Task> test, string who = "manager", string instant = "2026-11-12T10:00:00Z")
    {
        // JwtBearer validates against the REAL clock while AccessTokenIssuer uses TimeProvider, so a token minted under the
        // fake clock would carry a future nbf and be refused: sign in on the real-clock host, then use the token on the fake one.
        using var realClient = factory.CreateClient();
        var token = await (await realClient.PostLoginAsync(users[who].Username, factory.AccountPassword)).ReadTokensAsync();
        await using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("WorkOrders:AutoDispatch:LeadDays", "2");
            builder.UseSetting("WorkOrders:AutoDispatch:QuotaPerDay", "2");
            builder.UseSetting("WorkOrders:AutoDispatch:MaxPolesPerOrder", "8");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FakeTimeProvider(DateTimeOffset.Parse(instant, System.Globalization.CultureInfo.InvariantCulture)));
            });
        });
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
        await test(client);
    }

    private static async Task<JsonElement> Preview(HttpClient client, object? body = null)
    {
        using var response = body is null ? await client.PostAsync(PreviewRoute, null) : await client.PostAsJsonAsync(PreviewRoute, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Auto_dispatch_reads_only_is_repeatable_and_matches_the_seven_pole_example()
    {
        var ids = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            var pole = await PlantPole((7 - i) / 10d, road: i < 4 ? segment : foreignSegment, commune: home);
            ids.Add(await PlantPoleFault(pole, FaultStatus.Detected));
        }
        // The inter-commune road geometry is readable for ordering, but its foreign name is not exposed.
        async Task<long[]> Counts() => await Db(async db =>
        {
            return new long[] {
                await db.Set<WorkOrder>().IgnoreQueryFilters().LongCountAsync(w => w.CommuneId == home),
                await db.Set<WorkOrderFault>().IgnoreQueryFilters().LongCountAsync(w => w.CommuneId == home),
                await db.Set<AuditEvent>().IgnoreQueryFilters().LongCountAsync(w => w.CommuneId == home),
                await db.Set<Notification>().IgnoreQueryFilters().LongCountAsync(w => w.CommuneId == home),
            };
        });
        await WithDispatchClient(async client =>
        {
            var before = await Counts();
            var first = await Preview(client);
            var second = await Preview(client, new { commune_id = home });
            Assert.Equal(first.GetRawText(), second.GetRawText());
            Assert.Equal(before, await Counts());
            Assert.Equal("2026-11-14", first.GetProperty("start_date").GetString());
            Assert.Equal(7, first.GetProperty("fault_count").GetInt32());
            var proposals = first.GetProperty("proposals").EnumerateArray().ToArray();
            Assert.Equal(2, proposals.Length);
            Assert.Equal($"Kiểm tra 4 cột sự cố - WO test road", proposals[0].GetProperty("title").GetString());
            Assert.Equal($"Kiểm tra 3 cột sự cố - {foreignSegment}", proposals[1].GetProperty("title").GetString());
            Assert.Equal(Eng("lower").UserId, proposals[0].GetProperty("assigned_to").GetString());
            Assert.Equal(Eng("higher").UserId, proposals[1].GetProperty("assigned_to").GetString());
            Assert.All(proposals, p => Assert.Equal("2026-11-14", p.GetProperty("scheduled_date").GetString()));
            Assert.Equal(ids.Count, proposals.Sum(p => p.GetProperty("fault_ids").GetArrayLength()));
        });
    }

    // An IoT fault as the diagnostic job writes it: no pole, no road, the device's cabinet and feeder.
    private async Task<string> IotFault(string cabinet, DateTime? recovered = null, FaultStatus status = FaultStatus.Detected)
    {
        var id = await Fault(status);
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var f = await db.Set<Fault>().IgnoreQueryFilters().SingleAsync(f => f.FaultId == id);
            (f.SegmentId, f.SourceChannel, f.FaultType) = (null, SourceChannel.Iot, FaultType.NodeOffline);
            (f.CabinetId, f.FeederId, f.IotAnomalyCode, f.RecoveredAt) = (cabinet, "FDR-WO-TEST", "telemetry_stale", recovered);
            await db.SaveChangesAsync();
            return 0;
        });
        return id;
    }

    [Fact]
    public async Task Auto_dispatch_groups_iot_faults_with_no_road_by_their_cabinet()
    {
        var cabinet = $"CAB-{home}";
        var iot = new[] { await IotFault(cabinet), await IotFault(cabinet) };
        await WithDispatchClient(async client =>
        {
            var json = await Preview(client);
            Assert.Empty(json.GetProperty("skipped").EnumerateArray());
            var p = Assert.Single(json.GetProperty("proposals").EnumerateArray());
            // No cabinet row in this commune: the title falls back to the id, as a road name falls back to its id.
            Assert.Equal($"Kiểm tra tủ {cabinet} - 2 sự cố IoT", p.GetProperty("title").GetString());
            Assert.Equal(cabinet, p.GetProperty("cabinet_id").GetString());
            Assert.Equal(JsonValueKind.Null, p.GetProperty("segment_id").ValueKind);
            Assert.Equal(JsonValueKind.Null, p.GetProperty("segment_name").ValueKind);
            Assert.Equal(iot, p.GetProperty("fault_ids").EnumerateArray().Select(x => x.GetString()));
            Assert.Equal("inspection", p.GetProperty("task_kind").GetString());
        });
    }

    [Fact]
    public async Task Work_order_detail_carries_the_iot_fields_of_its_faults()
    {
        var recovered = new DateTime(2026, 11, 10, 1, 2, 3, DateTimeKind.Utc);
        var iot = await IotFault($"CAB-{home}", recovered);
        var cv = await Fault();
        var id = await Create(faults: [iot, cv]);
        var faults = (await Send("manager", "GET", "/" + id, null, 200)).GetProperty("faults").EnumerateArray()
            .ToDictionary(f => f.GetProperty("fault_id").GetString()!);
        var device = faults[iot];
        Assert.Equal($"CAB-{home}", device.GetProperty("cabinet_id").GetString());
        Assert.Equal("FDR-WO-TEST", device.GetProperty("feeder_id").GetString());
        Assert.Equal("telemetry_stale", device.GetProperty("iot_anomaly_code").GetString());
        Assert.Equal("2026-11-10T01:02:03Z", device.GetProperty("recovered_at").GetString());
        Assert.Equal(JsonValueKind.Null, device.GetProperty("origin_node_id").ValueKind);
        foreach (var field in new[] { "origin_node_id", "feeder_id", "cabinet_id", "iot_anomaly_code", "recovered_at" })
            Assert.Equal(JsonValueKind.Null, faults[cv].GetProperty(field).ValueKind);
    }

    [Fact]
    public async Task Auto_dispatch_filters_status_active_links_and_engineer_eligibility()
    {
        var active = await Fault();
        var released = await Fault();
        var order = await Plant(WorkOrderStatus.Assigned);
        var noSegment = await Fault();
        foreach (var status in Enum.GetValues<FaultStatus>().Where(x => x != FaultStatus.Detected)) await Fault(status);
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            db.AddRange(new WorkOrderFault { WorkOrderId = order, FaultId = active, CommuneId = home, LinkedAt = DateTime.UtcNow.AddDays(-1) },
                new WorkOrderFault { WorkOrderId = order, FaultId = released, CommuneId = home, LinkedAt = DateTime.UtcNow.AddDays(-1), ReleasedAt = DateTime.UtcNow });
            var f = await db.Set<Fault>().IgnoreQueryFilters().SingleAsync(f => f.FaultId == noSegment);
            f.SegmentId = null;
            var a = await db.Set<AppUser>().SingleAsync(u => u.UserId == users["a"].UserId);
            a.IsLocked = true;
            // Move B to a different commune; neither engineer is eligible for home now.
            var link = await db.Set<AppUserCommune>().SingleAsync(l => l.UserId == users["b"].UserId);
            db.Remove(link);
            await db.SaveChangesAsync();
            db.Add(new AppUserCommune { UserId = users["b"].UserId, CommuneId = foreign });
            await db.SaveChangesAsync();
            return 0;
        });
        await WithDispatchClient(async client =>
        {
            var json = await Preview(client);
            Assert.Equal(1, json.GetProperty("fault_count").GetInt32());
            var p = Assert.Single(json.GetProperty("proposals").EnumerateArray());
            Assert.Equal(released, Assert.Single(p.GetProperty("fault_ids").EnumerateArray()).GetString());
            Assert.Equal(JsonValueKind.Null, p.GetProperty("assigned_to").ValueKind);
            Assert.Equal("NO_ELIGIBLE_ENGINEER", p.GetProperty("unassigned_reason").GetString());
            var skipped = Assert.Single(json.GetProperty("skipped").EnumerateArray());
            Assert.Equal(noSegment, skipped.GetProperty("fault_id").GetString());
            Assert.Equal("NO_SEGMENT", skipped.GetProperty("reason").GetString());
        });
    }

    [Theory]
    [InlineData(8, 1, 8)]
    [InlineData(9, 2, 1)]
    [InlineData(16, 2, 8)]
    [InlineData(17, 3, 1)]
    public async Task Auto_dispatch_chunks_in_actual_road_order_without_splitting_a_pole(int count, int orders, int last)
    {
        var poles = new Dictionary<int, string>();
        for (var i = count; i >= 1; i--)
        {
            poles[i] = await PlantPole(i / 100d);
            await PlantPoleFault(poles[i], FaultStatus.Detected);
        }
        await PlantPoleFault(poles[8], FaultStatus.Detected);
        await WithDispatchClient(async client =>
        {
            var p = (await Preview(client)).GetProperty("proposals").EnumerateArray().ToArray();
            Assert.Equal(orders, p.Length);
            Assert.Equal(last, p[^1].GetProperty("pole_count").GetInt32());
            Assert.Equal(Enumerable.Range(1, 8).Select(i => poles[i]), p[0].GetProperty("pole_ids").EnumerateArray().Select(x => x.GetString()));
            Assert.Equal(9, p[0].GetProperty("fault_ids").GetArrayLength());
            if (orders > 1) Assert.EndsWith($"(ca 1/{orders})", p[0].GetProperty("title").GetString());
        });
    }

    [Theory]
    [InlineData("survey", "assigned", "a", "b")]
    [InlineData("repair", "done", "a", "b")]
    [InlineData("survey", "cancelled", "lower", "lower")]
    public async Task Auto_dispatch_load_includes_every_kind_and_done_but_excludes_cancelled(
        string kind, string status, string loaded, string expected)
    {
        await Fault();
        var date = new DateOnly(2026, 11, 14);
        for (var i = 0; i < 2; i++)
        {
            var id = await Plant(WorkOrderStatus.Assigned, Eng(loaded).UserId);
            await Db(async db =>
            {
                using var system = db.EnterUnscopedSystemWriteBackdoor();
                var w = await db.Set<WorkOrder>().IgnoreQueryFilters().SingleAsync(w => w.WorkOrderId == id);
                w.TaskKind = kind == "survey" ? TaskKind.Survey : TaskKind.Repair;
                w.WoStatus = status == "cancelled" ? WorkOrderStatus.Cancelled : status == "done" ? WorkOrderStatus.Done : WorkOrderStatus.Assigned;
                if (w.TaskKind == TaskKind.Survey) w.SegmentId = null;
                if (w.WoStatus == WorkOrderStatus.Done)
                {
                    w.StartedAt = DateTime.UtcNow.AddHours(-2);
                    w.CompletedAt = DateTime.UtcNow.AddHours(-1);
                    w.ReportNote = "Auto dispatch load test";
                }
                if (w.WoStatus == WorkOrderStatus.Cancelled) w.ClosedAt = DateTime.UtcNow;
                w.ScheduledDate = date;
                await db.SaveChangesAsync();
                return 0;
            });
        }
        await WithDispatchClient(async client =>
        {
            var p = Assert.Single((await Preview(client)).GetProperty("proposals").EnumerateArray());
            Assert.Equal(Eng(expected).UserId, p.GetProperty("assigned_to").GetString());
        });
    }

    [Fact]
    public async Task Auto_dispatch_reports_overflow_at_two_thousand_candidates()
    {
        var faultIds = await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var faults = Enumerable.Range(0, 2001).Select(i => new Fault
            {
                CommuneId = home, SegmentId = segment, Lat = 16, Lng = 108,
                FaultStatus = FaultStatus.Detected, FaultType = FaultType.LampOut,
                Severity = Severity.Low, SourceChannel = SourceChannel.FieldReport,
                DataSource = DataSource.Simulated,
                DetectedAt = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(i),
            }).ToArray();
            db.AddRange(faults);
            await db.SaveChangesAsync();
            return faults.Select(f => f.FaultId).ToArray();
        });
        var repair = await Fault(FaultStatus.Confirmed);
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            // Ranked below all 2001 inspections: a cap shared by the kinds would drop it.
            (await db.Set<Fault>().IgnoreQueryFilters().SingleAsync(f => f.FaultId == repair)).Severity = Severity.Low;
            return await db.SaveChangesAsync();
        });
        await WithDispatchClient(async client =>
        {
            var json = await Preview(client);
            Assert.Equal(2000, json.GetProperty("fault_count").GetInt32());
            Assert.Equal(250, json.GetProperty("order_count").GetInt32());
            var skipped = Assert.Single(json.GetProperty("skipped").EnumerateArray());
            Assert.Equal(faultIds[^1], skipped.GetProperty("fault_id").GetString());
            Assert.Equal("LIMIT_EXCEEDED", skipped.GetProperty("reason").GetString());

            var both = await Preview(client, new { task_kinds = new[] { "inspection", "repair" } });
            Assert.Equal(2001, both.GetProperty("fault_count").GetInt32());
            Assert.Equal([repair], Strings(Assert.Single(Proposals(both, "repair")), "fault_ids"));
            var overflow = Assert.Single(both.GetProperty("skipped").EnumerateArray());
            Assert.Equal(("inspection", faultIds[^1]), (overflow.GetProperty("task_kind").GetString(), overflow.GetProperty("fault_id").GetString()));
        });
    }

    [Theory]
    [InlineData(-5, null, "higher")] // Monday of this week loads the lower-ID engineer.
    [InlineData(-6, null, "higher")] // Previous Sunday does not count as weekly load, but breaks the tie: higher has never been assigned.
    [InlineData(-6, 1, "lower")] // Previous Sunday is outside the week; upcoming Sunday is inside it, despite being after the proposed date.
    [InlineData(-6, -6, "lower")] // Same history and load: lowest user_id wins.
    [InlineData(2, null, "lower")] // Following Monday belongs to the next week.
    [InlineData(null, null, "lower")] // No scheduled date contributes neither load nor history.
    public async Task Auto_dispatch_counts_only_the_monday_to_sunday_week_and_scheduled_orders(int? offset, int? higherOffset, string expected)
    {
        await Fault();
        var start = new DateOnly(2026, 11, 14);
        var id = await Plant(WorkOrderStatus.Assigned, Eng("lower").UserId);
        await SetDates(id, offset is { } days ? start.AddDays(days) : null, null);
        if (higherOffset is { } otherDays)
        {
            var other = await Plant(WorkOrderStatus.Assigned, Eng("higher").UserId);
            await SetDates(other, start.AddDays(otherDays), null);
        }
        await WithDispatchClient(async client =>
        {
            var p = Assert.Single((await Preview(client)).GetProperty("proposals").EnumerateArray());
            Assert.Equal(Eng(expected).UserId, p.GetProperty("assigned_to").GetString());
        });
    }

    [Theory]
    [InlineData("2026-11-12T10:00:00Z", "2026-11-14")]
    [InlineData("2026-11-13T10:00:00Z", "2026-11-15")]
    public async Task Auto_dispatch_never_skips_weekends(string instant, string date)
    {
        await Fault();
        await WithDispatchClient(async client =>
        {
            var json = await Preview(client);
            Assert.Equal(date, json.GetProperty("start_date").GetString());
            Assert.Equal(date, json.GetProperty("proposals")[0].GetProperty("scheduled_date").GetString());
        }, instant: instant);
    }

    [Fact]
    public async Task Auto_dispatch_enforces_existing_capability_and_commune_scope_and_validates_body()
    {
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(PreviewRoute, null)).StatusCode);
        foreach (var who in new[] { "a", "superior", "admin" })
        {
            using var response = await clients[who].PostAsync(PreviewRoute, null);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("ROLE_FORBIDDEN", json.GetProperty("error").GetProperty("code").GetString());
        }
        await WithDispatchClient(async client =>
        {
            foreach (var body in new object[] { new { commune_id = (string?)null }, new { commune_id = "" }, new { } }) await Preview(client, body);
            using var foreignResponse = await client.PostAsJsonAsync(PreviewRoute, new { commune_id = foreign });
            Assert.Equal(HttpStatusCode.Forbidden, foreignResponse.StatusCode);
            Assert.Equal("COMMUNE_FORBIDDEN", (await foreignResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());
            using var bad = await client.PostAsJsonAsync(PreviewRoute, new { commune_id = 123 });
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Equal("VALIDATION_FAILED", (await bad.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());
        });
    }

    // ---- WO-AUTODISPATCH-3: repair and pole_gps_update -------------------------------------------

    private static readonly string[] AllKinds = ["inspection", "repair", "pole_gps_update"];

    private static JsonElement[] Proposals(JsonElement preview, string kind)
        => preview.GetProperty("proposals").EnumerateArray().Where(p => p.GetProperty("task_kind").GetString() == kind).ToArray();

    /// <summary>The fields one kind's batch item takes. The rest of a proposal is for display, and the create endpoint refuses some of it.</summary>
    private static Dictionary<string, JsonElement> BatchItem(JsonElement proposal)
    {
        string[] targets = proposal.GetProperty("task_kind").GetString() == "pole_gps_update" ? ["segment_id", "pole_ids"] : ["fault_ids"];
        return new[] { "task_kind", "title", "scheduled_date", "due_date", "assigned_to", "note" }.Concat(targets)
            .ToDictionary(name => name, name => proposal.GetProperty(name));
    }

    private Task<string> PlantUnlocated(string? road, DataSource source = DataSource.Simulated) => Db(async db =>
    {
        using var system = db.EnterUnscopedSystemWriteBackdoor();
        var pole = new Pole { CommuneId = home, SegmentId = road, DataSource = source };
        db.Add(pole);
        await db.SaveChangesAsync();
        return pole.PoleId;
    });

    [Fact]
    public async Task Auto_dispatch_without_task_kinds_still_proposes_inspections_only()
    {
        var detected = await Fault();
        await Fault(FaultStatus.Confirmed);
        await Fault(FaultStatus.InProgress);
        await UnlocatedPole();
        await PlantUnlocated(null);
        await WithDispatchClient(async client =>
        {
            var absent = await Preview(client);
            Assert.Equal(detected, Assert.Single(Strings(Assert.Single(absent.GetProperty("proposals").EnumerateArray()), "fault_ids")));
            Assert.Single(Proposals(absent, "inspection"));
            Assert.Empty(absent.GetProperty("skipped").EnumerateArray());
            Assert.Equal(0, absent.GetProperty("pole_target_count").GetInt32());
            Assert.Equal(absent.GetRawText(), (await Preview(client, new { task_kinds = (string[]?)null })).GetRawText());
            Assert.Equal(absent.GetRawText(), (await Preview(client, new { task_kinds = new[] { "inspection" } })).GetRawText());
        });
    }

    [Fact]
    public async Task Auto_dispatch_rejects_task_kinds_it_cannot_schedule()
    {
        await WithDispatchClient(async client =>
        {
            async Task<JsonElement> Bad(string kinds)
            {
                using var content = new StringContent($$"""{"task_kinds":{{kinds}}}""", System.Text.Encoding.UTF8, "application/json");
                using var response = await client.PostAsync(PreviewRoute, content);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var error = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
                Assert.Equal("VALIDATION_FAILED", error.GetProperty("code").GetString());
                return error.GetProperty("details");
            }
            foreach (var kinds in new[] { "[]", """["survey"]""", """["inspection","survey"]""", """["repair","repair"]""" })
                Assert.Equal("task_kinds", (await Bad(kinds)).GetProperty("field").GetString());
            // Refused while binding the body, like every other enum in one.
            foreach (var kinds in new[] { """["bogus"]""", "[1]", "[null]", "\"repair\"" })
                Assert.False((await Bad(kinds)).TryGetProperty("field", out _));
        });
    }

    // An account has ONE commune (ux_app_user_commune_user_id), so a Manager never sees the other commune's road and
    // CROSS_COMMUNE_REFERENCE, which needs both in scope, cannot come back over HTTP.
    [Fact]
    public async Task Auto_dispatch_skips_the_unlocated_poles_the_suggestions_call_blocked()
    {
        var unassigned = await PlantUnlocated(null);
        var elsewhere = await PlantUnlocated(foreignSegment);
        var ready = await PlantUnlocated(segment);
        var rig = await PlantUnlocated(segment, DataSource.CalibrationRig); // no data_source filter, as for faults
        var held = await PlantUnlocated(segment);
        var released = await PlantUnlocated(segment);
        await PlantPole(.5); // has a position
        async Task<string> Gps(string pole) => (await Send("manager", "POST", "", new { task_kind = "pole_gps_update", title = "GPS",
            segment_id = segment, pole_ids = new[] { pole } }, 201)).GetProperty("work_order_id").GetString()!;
        await Gps(held);
        await Send("manager", "POST", $"/{await Gps(released)}/cancel", new { note = "Huỷ để phân lại" }, 200);
        await WithDispatchClient(async client =>
        {
            var json = await Preview(client, new { task_kinds = new[] { "pole_gps_update" }, commune_id = home });
            var shift = Assert.Single(json.GetProperty("proposals").EnumerateArray());
            Assert.Equal([ready, rig, released], Strings(shift, "pole_ids"));
            Assert.Equal(("Cập nhật vị trí và trạng thái đèn 3 cột - WO test road", segment, 3), (shift.GetProperty("title").GetString(),
                shift.GetProperty("segment_id").GetString(), shift.GetProperty("pole_count").GetInt32()));
            Assert.Equal(JsonValueKind.Null, shift.GetProperty("max_severity").ValueKind);
            // No fault in this commune: its engineers must be read for the poles alone.
            Assert.Equal(Eng("lower").UserId, shift.GetProperty("assigned_to").GetString());
            Assert.Equal((0, 3), (json.GetProperty("fault_count").GetInt32(), json.GetProperty("pole_target_count").GetInt32()));

            var skipped = json.GetProperty("skipped").EnumerateArray().ToArray();
            Assert.All(skipped, x => Assert.Equal(("pole_gps_update", JsonValueKind.Null),
                (x.GetProperty("task_kind").GetString(), x.GetProperty("fault_id").ValueKind)));
            Assert.Equal([(unassigned, "POLE_SEGMENT_REQUIRED"), (elsewhere, "SEGMENT_NOT_ACCESSIBLE")],
                skipped.Select(x => (x.GetProperty("pole_id").GetString()!, x.GetProperty("reason").GetString()!)));
            var blocked = await client.GetFromJsonAsync<JsonElement>(
                $"{Route}/suggestions/items?kind=missing_gps&state=blocked&commune_id={home}&data_source=simulated");
            Assert.Equal(SuggestionItems(blocked).Select(x => (x.GetProperty("pole_id").GetString()!, x.GetProperty("blocking_reason").GetString()!)).Order(),
                skipped.Select(x => (x.GetProperty("pole_id").GetString()!, x.GetProperty("reason").GetString()!)).Order());
        });
    }

    [Fact]
    public async Task Auto_dispatch_proposals_of_every_kind_become_orders_in_one_batch()
    {
        var detected = await Fault();
        var confirmed = await PlantPoleFault(await PlantPole(.2), FaultStatus.Confirmed);
        var reopened = await PlantPoleFault(await PlantPole(.1), FaultStatus.InProgress); // a cancelled repair leaves its fault in_progress
        var device = await IotFault($"CAB-{home}", status: FaultStatus.Confirmed);
        var poles = new List<string>();
        for (var i = 0; i < 21; i++) poles.Add(await UnlocatedPole());
        JsonElement preview = default;
        await WithDispatchClient(async client =>
        {
            preview = await Preview(client, new { task_kinds = AllKinds });
            // The order the kinds are asked for in changes nothing.
            Assert.Equal(preview.GetRawText(), (await Preview(client, new { task_kinds = AllKinds.Reverse() })).GetRawText());
        });
        Assert.Equal([detected], Strings(Assert.Single(Proposals(preview, "inspection")), "fault_ids"));
        Assert.Equal([[reopened, confirmed], [device]], Proposals(preview, "repair").Select(p => Strings(p, "fault_ids")));
        Assert.Equal([poles[..20], poles[20..]], Proposals(preview, "pole_gps_update").Select(p => Strings(p, "pole_ids").ToList()));
        Assert.Equal((4, 21, 5), (preview.GetProperty("fault_count").GetInt32(), preview.GetProperty("pole_target_count").GetInt32(),
            preview.GetProperty("order_count").GetInt32()));
        var proposals = preview.GetProperty("proposals").EnumerateArray().ToArray();
        Assert.All(proposals.GroupBy(p => (p.GetProperty("assigned_to").GetString(), p.GetProperty("scheduled_date").GetString())),
            night => Assert.InRange(night.Count(), 1, 2));

        // A whole proposal is NOT a batch item, and each field outside its kind's list is refused on its own.
        foreach (var proposal in proposals)
        {
            async Task Refused(object item, string code) => await Send("manager", "POST", "/batch", new { items = new[] { item } }, 400, code);
            object With(string name, object? value) => new Dictionary<string, object?>(
                BatchItem(proposal).Select(x => KeyValuePair.Create(x.Key, (object?)x.Value))) { [name] = value };
            var gps = proposal.GetProperty("task_kind").GetString() == "pole_gps_update";
            await Refused(proposal, gps ? "SERVER_OWNED_FIELD" : "VALIDATION_FAILED");
            await Refused(With("commune_id", home), "SERVER_OWNED_FIELD");
            if (gps) continue;
            await Refused(With("pole_ids", Array.Empty<string>()), "VALIDATION_FAILED");
            await Refused(With("segment_id", segment), "VALIDATION_FAILED");
        }

        var created = (await Send("manager", "POST", "/batch", new { items = proposals.Select(BatchItem) }, 201, auditExpected: 5))
            .GetProperty("created_items").EnumerateArray().ToArray();
        Assert.Equal(proposals.Length, created.Length);
        foreach (var (proposal, order) in proposals.Zip(created))
        {
            foreach (var name in new[] { "task_kind", "title", "scheduled_date", "due_date", "assigned_to", "note" })
                Assert.Equal(proposal.GetProperty(name).GetRawText(), order.GetProperty(name).GetRawText());
            Assert.Equal(Strings(proposal, "fault_ids").Order(), Strings(order, "fault_ids").Order());
            if (proposal.GetProperty("task_kind").GetString() == "pole_gps_update")
                Assert.Equal((proposal.GetProperty("segment_id").GetString(), string.Join(',', Strings(proposal, "pole_ids"))),
                    (order.GetProperty("segment_id").GetString(), string.Join(',', Strings(order, "pole_ids"))));
            // Decision A: each order, a repair included, starts its own case.
            Assert.Equal(JsonValueKind.Null, order.GetProperty("parent_work_order_id").ValueKind);
            Assert.Equal(order.GetProperty("work_order_id").GetString(), order.GetProperty("case_id").GetString());
        }
        await WithDispatchClient(async client =>
        {
            var after = await Preview(client, new { task_kinds = AllKinds });
            Assert.Empty(after.GetProperty("proposals").EnumerateArray());
            Assert.Empty(after.GetProperty("skipped").EnumerateArray());
        });
    }
}
