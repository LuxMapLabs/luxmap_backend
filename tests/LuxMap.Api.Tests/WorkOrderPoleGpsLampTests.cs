using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using Npgsql;
using Testcontainers.PostgreSql;

namespace LuxMap.Api.Tests;

/// <summary>Drift PG-17…PG-24 — the ON/OFF an engineer saw at a pole of the order, published when a manager verifies the order.</summary>
public partial class WorkOrderTests
{
    private const string LampNote = "Đã lấy toạ độ và ghi trạng thái đèn.";

    /// <summary>A position on the test road, <paramref name="along"/> of its length, with the lamp state seen there.</summary>
    private static Dictionary<string, object?> Seen(string poleId, double along, string? state, string? capturedAt = null) => new()
    {
        ["pole_id"] = poleId, ["lat"] = 16 + 0.01 * along, ["lng"] = 108 + 0.01 * along, ["accuracy_m"] = 2.0,
        ["captured_at"] = capturedAt ?? Captured, ["observed_lamp_state"] = state,
    };

    /// <summary>A started order whose poles are already photographed, ready for <c>complete</c>.</summary>
    private async Task<string> StartedGps(params string[] poleIds)
    {
        var id = await CreateGps(poleIds);
        await Send("a", "POST", $"/{id}/start", null, 200);
        await Photograph(id, poleIds);
        return id;
    }

    private Task<JsonElement> CompleteGps(string id, params object[] locations)
        => Send("a", "POST", $"/{id}/complete", new { report_note = LampNote, pole_locations = locations }, 200);

    /// <summary>The reported states in pole order; "null" for an explicit JSON null, so a missing key cannot pass for one.</summary>
    private static string[] LampStates(JsonElement order)
        => order.GetProperty("pole_locations").EnumerateArray().Select(x => x.GetProperty("observed_lamp_state").GetString() ?? "null").ToArray();

    private Task<PoleCurrentStatus?> StatusOf(string poleId)
        => Db(db => db.Set<PoleCurrentStatus>().IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PoleId == poleId));

    private Task<List<Fault>> FaultsOf(string poleId)
        => Db(db => db.Set<Fault>().IgnoreQueryFilters().AsNoTracking().Where(x => x.PoleId == poleId).ToListAsync());

    private Task<int> PlantStatus(string poleId, FixtureStatus status, double confidence, DateTime at) => Db(async db =>
    {
        using var system = db.EnterUnscopedSystemWriteBackdoor();
        db.Add(new PoleCurrentStatus
        {
            PoleId = poleId, CommuneId = home, FixtureStatus = status, StatusConfidence = confidence,
            LastSeenAt = at, LastEvaluatedAt = at, UpdatedAt = at,
        });
        return await db.SaveChangesAsync();
    });

    [Fact]
    public async Task A_lamp_state_is_taken_for_every_pole_of_the_order_with_or_without_a_position()
    {
        var located = await PlantPole(.2);
        var unlocated = await UnlocatedPole();
        var id = await StartedGps(unlocated, located);

        // PG-23: a pole fresh from import has no state whether or not it has a position, so every pole of the order takes one.
        foreach (var who in new[] { "manager", "a" })
            Assert.Equal([unlocated, located], Strings(await Send(who, "GET", $"/{id}", null, 200), "lamp_state_pole_ids"));

        foreach (var bad in new[] { "unknown", "dim", "1" })
            await Send("a", "POST", $"/{id}/complete",
                new { report_note = LampNote, pole_locations = new[] { Seen(unlocated, .6, "off"), Seen(located, .2, bad) } }, 400, "VALIDATION_FAILED");
        // Nothing of a refused report is kept — not even the valid state beside the bad one.
        Assert.Empty(LampStates(await Send("a", "GET", $"/{id}", null, 200)));

        Assert.Equal(["off", "on"], LampStates(await CompleteGps(id, Seen(unlocated, .6, "off"), Seen(located, .2, "on"))));
        await Send("manager", "POST", $"/{id}/return", new { note = "Ghi lại trạng thái đèn." }, 200);
        // An explicit null is "not observed", not a value.
        Assert.Equal(["null", "off"], LampStates(await CompleteGps(id, Seen(unlocated, .6, null), Seen(located, .2, "off"))));
        // Reported, not published: only verify reaches the map.
        Assert.Null(await StatusOf(located));
        Assert.Empty(await FaultsOf(located));

        var inspection = await Plant(WorkOrderStatus.Assigned);
        Assert.Empty(Strings(await Send("manager", "GET", $"/{inspection}", null, 200), "lamp_state_pole_ids"));
    }

    [Fact]
    public async Task Verify_publishes_the_lamp_state_of_a_pole_that_already_had_a_position()
    {
        var off = await PlantPole(.2);
        var on = await PlantPole(.4);
        var id = await StartedGps(off, on);
        // Measured where the import put them, so neither pole moves: no relocation audit.
        await CompleteGps(id, Seen(off, .2, "off"), Seen(on, .4, "on"));

        // One fault and the verified order.
        await Send("manager", "POST", $"/{id}/verify", new { }, 200, auditExpected: 2);

        Assert.Equal(FixtureStatus.Out, (await StatusOf(off))!.FixtureStatus);
        Assert.Equal(FixtureStatus.Normal, (await StatusOf(on))!.FixtureStatus);
        var fault = Assert.Single(await FaultsOf(off));
        Assert.Equal((FaultType.LampOut, FaultStatus.Confirmed, SourceChannel.FieldReport),
            (fault.FaultType, fault.FaultStatus, fault.SourceChannel));
        Assert.Empty(await FaultsOf(on));
    }

    /// <summary>PG-24: a report of the lamp alone, no position, for a pole that already had one.</summary>
    private static Dictionary<string, object?> LampOnly(string poleId, string? state, string? capturedAt = null) => new()
    {
        ["pole_id"] = poleId, ["captured_at"] = capturedAt ?? Captured, ["observed_lamp_state"] = state,
    };

    [Fact]
    public async Task A_pole_that_had_a_position_may_be_reported_with_its_lamp_state_only()
    {
        var located = await PlantPole(.2);
        var unlocated = await UnlocatedPole();
        var id = await StartedGps(unlocated, located);
        foreach (var who in new[] { "manager", "a" })
            Assert.Equal([located], Strings(await Send(who, "GET", $"/{id}", null, 200), "gps_optional_pole_ids"));

        var noState = LampOnly(located, null);
        var withAccuracy = LampOnly(located, "off");
        withAccuracy["accuracy_m"] = 2.0;
        var halfPosition = LampOnly(located, "off");
        halfPosition["lat"] = 16.002;
        var noTime = LampOnly(located, "off");
        noTime.Remove("captured_at");
        // A new pole needs its position; a lamp-only report needs a state, no accuracy, both or neither coordinate, and a time.
        foreach (var (bad, pole) in new[] { (LampOnly(unlocated, "on"), unlocated), (noState, located), (withAccuracy, located),
                     (halfPosition, located), (noTime, located) })
        {
            var details = (await Send("a", "POST", $"/{id}/complete",
                new { report_note = LampNote, pole_locations = new[] { bad } }, 400, "VALIDATION_FAILED")).GetProperty("error").GetProperty("details");
            Assert.Equal(pole, details.GetProperty("pole_id").GetString());
        }

        var done = await CompleteGps(id, Seen(unlocated, .6, "on"), LampOnly(located, "off"));
        // The positioned report keeps its shape; the lamp-only one is beside it, so an older client still reads the order.
        Assert.Equal([unlocated], done.GetProperty("pole_locations").EnumerateArray().Select(x => x.GetProperty("pole_id").GetString()!).ToArray());
        var lampOnly = Assert.Single(done.GetProperty("pole_lamp_reports").EnumerateArray());
        Assert.Equal((located, "off"), (lampOnly.GetProperty("pole_id").GetString(), lampOnly.GetProperty("observed_lamp_state").GetString()));

        // The completion audit keeps the lamp-only report too: a later resubmission replaces it on the order.
        var completed = await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(x => x.EntityType == AuditEntityType.WorkOrder && x.EntityId == id && x.Action == AuditAction.Completed));
        var audited = Assert.Single(JsonDocument.Parse(completed.AfterState!).RootElement.GetProperty("pole_lamp_reports").EnumerateArray());
        Assert.Equal((located, "off"), (audited.GetProperty("pole_id").GetString(), audited.GetProperty("observed_lamp_state").GetString()));

        var before = (await GeomOf(located))!;
        // The new pole is placed, the located one is not moved; one fault and the verified order.
        await Send("manager", "POST", $"/{id}/verify", new { }, 200, auditExpected: 3);
        var after = (await GeomOf(located))!;
        Assert.Equal((before.X, before.Y), (after.X, after.Y));
        Assert.NotNull(await GeomOf(unlocated));
        Assert.Equal(FixtureStatus.Out, (await StatusOf(located))!.FixtureStatus);
        Assert.Equal(FixtureStatus.Normal, (await StatusOf(unlocated))!.FixtureStatus);
        Assert.Equal(FaultType.LampOut, Assert.Single(await FaultsOf(located)).FaultType);
    }

    [Fact]
    public async Task Verify_publishes_a_lamp_only_report_under_the_pole_lock()
    {
        var located = await PlantPole(.2);
        var id = await StartedGps(located);
        await CompleteGps(id, LampOnly(located, "off"));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LuxMapDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        // NO KEY UPDATE: a child's FK KEY SHARE does not mask a missing explicit lock. A pole photo decision takes this lock.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM pole WHERE pole_id = {located} FOR NO KEY UPDATE");
        var verify = Send("manager", "POST", $"/{id}/verify", new { }, 200, auditExpected: 2);
        try
        {
            await Task.Delay(600);
            Assert.False(verify.IsCompleted, "Verify published a lamp-only state without the pole lock");
        }
        finally { await tx.RollbackAsync(); }
        await verify;
        Assert.Equal(FixtureStatus.Out, (await StatusOf(located))!.FixtureStatus);
    }

    [Fact]
    public async Task A_lamp_only_report_still_needs_a_photo_of_its_pole()
    {
        var located = await PlantPole(.2);
        var other = await PlantPole(.4);
        var id = await CreateGps([located, other]);
        await Send("a", "POST", $"/{id}/start", null, 200);
        await Photograph(id, other);

        var refused = await Send("a", "POST", $"/{id}/complete",
            new { report_note = LampNote, pole_locations = new[] { LampOnly(located, "on"), LampOnly(other, "on") } }, 409, "POLE_EVIDENCE_REQUIRED");
        Assert.Equal([located], Strings(refused.GetProperty("error").GetProperty("details"), "pole_ids"));
        Assert.Empty((await Send("a", "GET", $"/{id}", null, 200)).GetProperty("pole_lamp_reports").EnumerateArray());
    }

    [Fact]
    public async Task Return_keeps_the_lamp_states_and_a_complete_without_the_field_clears_them()
    {
        var one = await UnlocatedPole();
        var two = await UnlocatedPole();
        var id = await StartedGps(one, two);
        await CompleteGps(id, Seen(one, .2, "off"), Seen(two, .4, "on"));

        var returned = await Send("manager", "POST", $"/{id}/return", new { note = "Kiểm tra lại đèn cột một." }, 200);
        Assert.Equal(["off", "on"], LampStates(returned));

        // An app that does not know the field leaves it out: accepted, and the earlier state does not linger.
        Assert.Equal(["null"], LampStates(await CompleteGps(id, Location(one, 16.002, 108.002))));

        await Send("manager", "POST", $"/{id}/verify", new { }, 200, auditExpected: 2);
        Assert.NotNull(await GeomOf(one));
        foreach (var pole in new[] { one, two })
        {
            Assert.Null(await StatusOf(pole)); // not observed stays unknown, never OFF
            Assert.Empty(await FaultsOf(pole));
        }
    }

    [Fact]
    public async Task Sync_push_carries_the_lamp_state_of_a_located_pole_and_refuses_an_unknown_value()
    {
        var located = await PlantPole(.2);
        var unlocated = await UnlocatedPole();
        var id = await StartedGps(located, unlocated);

        async Task<JsonElement> Push(object location)
        {
            var response = await clients["a"].PostAsJsonAsync("/api/v1/sync/push", new
            {
                operations = new[]
                {
                    new
                    {
                        client_op_id = Guid.NewGuid(), op_type = "work_order_complete",
                        payload = new { work_order_id = id, report_note = LampNote, pole_locations = new[] { location } },
                    },
                },
            });
            response.EnsureSuccessStatusCode();
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
        }

        var refused = Assert.Single((await Push(Seen(located, .2, "dim"))).GetProperty("rejected").EnumerateArray());
        Assert.Contains("VALIDATION_FAILED", refused.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("in_progress", (await Send("a", "GET", $"/{id}", null, 200)).GetProperty("wo_status").GetString());

        var applied = await Push(Seen(located, .2, "off"));
        Assert.Empty(applied.GetProperty("rejected").EnumerateArray());
        Assert.Empty(applied.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(["off"], LampStates(await Send("a", "GET", $"/{id}", null, 200)));
    }

    [Fact]
    public async Task Verify_publishes_each_lamp_state_and_raises_one_confirmed_field_fault_for_off()
    {
        var off = await UnlocatedPole();
        var on = await UnlocatedPole();
        var unseen = await UnlocatedPole();
        var id = await StartedGps(off, on, unseen);
        var at = Captured;
        await CompleteGps(id, Seen(off, .2, "off", at), Seen(on, .4, "on", at), Seen(unseen, .6, null, at));

        var correlation = Guid.NewGuid().ToString();
        // Three relocated poles, one fault, one verified order — each with its own audit event.
        await Send("manager", "POST", $"/{id}/verify", new { }, 200, auditExpected: 5, correlation: correlation);

        var seenAt = DateTime.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
        foreach (var (pole, expected) in new[] { (off, FixtureStatus.Out), (on, FixtureStatus.Normal) })
        {
            var status = (await StatusOf(pole))!;
            Assert.Equal(expected, status.FixtureStatus);
            Assert.Null(status.StatusConfidence);
            Assert.Equal(PoleStatusSourceChannel.FieldReport, status.StatusSourceChannel);
            Assert.Equal(seenAt, status.LastSeenAt);
            Assert.Equal(seenAt, status.LastEvaluatedAt);
            Assert.Null(status.LastSweepId);
            Assert.Null(status.LastRunId);
        }
        Assert.Null(await StatusOf(unseen));
        Assert.Empty(await FaultsOf(on));
        Assert.Empty(await FaultsOf(unseen));

        var fault = Assert.Single(await FaultsOf(off));
        Assert.Equal((FaultType.LampOut, FaultStatus.Confirmed, SourceChannel.FieldReport, DataSource.Simulated),
            (fault.FaultType, fault.FaultStatus, fault.SourceChannel, fault.DataSource));
        Assert.Equal((users["a"].UserId, users["manager"].UserId, segment, home),
            (fault.ReportedBy, fault.ConfirmedBy, fault.SegmentId, fault.CommuneId));
        Assert.Equal(seenAt, fault.DetectedAt);
        Assert.Null(fault.StatusConfidence);
        Assert.Null(fault.DetectionModelVersion);
        Assert.Null(fault.OriginPolePhotoId);

        var events = await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().Where(x => x.CorrelationId == correlation).ToListAsync());
        var created = JsonDocument.Parse(events.Single(x => x.EntityType == AuditEntityType.Fault).AfterState!).RootElement;
        Assert.Equal(id, created.GetProperty("work_order_id").GetString());
        var published = JsonDocument.Parse(events.Single(x => x.EntityType == AuditEntityType.WorkOrder).AfterState!).RootElement
            .GetProperty("pole_status").EnumerateArray().ToArray();
        Assert.Equal([off, on], published.Select(x => x.GetProperty("pole_id").GetString()!).ToArray());
        Assert.Equal(fault.FaultId, published[0].GetProperty("fault_id").GetString());
        Assert.Equal("applied", published[1].GetProperty("reason").GetString());
    }

    private static string WireTime(DateTime at) => at.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    /// <summary>The flags of the last report: one per pole with a position, then one per lamp-only pole.</summary>
    private static bool[] BeforeOrderFlags(JsonElement order)
        => order.GetProperty("pole_locations").EnumerateArray().Concat(order.GetProperty("pole_lamp_reports").EnumerateArray())
            .Select(x => x.GetProperty("captured_before_order").GetBoolean()).ToArray();

    [Fact]
    public async Task A_report_from_before_the_day_of_the_order_is_accepted_and_flagged()
    {
        var unlocated = await UnlocatedPole();
        var located = await PlantPole(.2);
        var id = await StartedGps(unlocated, located);
        var created = (await Send("a", "GET", $"/{id}", null, 200)).GetProperty("created_at").GetDateTime().ToUniversalTime();
        // Midnight in Vietnam (UTC+7) before the order was created — written out, not taken from the service.
        var floor = DateTime.SpecifyKind(created.AddHours(7).Date.AddHours(-7), DateTimeKind.Utc);
        var stale = WireTime(floor.AddSeconds(-1));

        // Both a position and a lamp-only report from the old photo: 200, each flagged.
        var flagged = await CompleteGps(id, Seen(unlocated, .6, "off", stale), LampOnly(located, "on", stale));
        Assert.Equal(new[] { true, true }, BeforeOrderFlags(flagged));
        Assert.Equal(new[] { true, true }, BeforeOrderFlags(await Send("a", "GET", $"/{id}", null, 200)));
        var flags = await Db(db => db.Set<WorkOrderPoleTarget>().IgnoreQueryFilters().Where(x => x.WorkOrderId == id).Select(x => x.ReportedBeforeOrder).ToListAsync());
        Assert.Equal(new[] { true, true }, flags);

        // A new report after a return replaces the flags: a fresh photo clears one, and a pole left out of the report loses its flag.
        await Send("manager", "POST", $"/{id}/return", new { note = "Chụp lại ảnh mới của cột." }, 200);
        var resent = await CompleteGps(id, Seen(unlocated, .6, "off", WireTime(floor.AddSeconds(1))));
        Assert.Equal(new[] { false }, BeforeOrderFlags(resent));
        Assert.Empty(resent.GetProperty("pole_lamp_reports").EnumerateArray());
        Assert.All(await Db(db => db.Set<WorkOrderPoleTarget>().IgnoreQueryFilters().Where(x => x.WorkOrderId == id).Select(x => x.ReportedBeforeOrder).ToListAsync()), Assert.False);

        // A capture before the order's own time, but within its day, is not flagged — nor is the first instant of that day.
        await Send("manager", "POST", $"/{id}/return", new { note = "Báo cáo lại cả hai cột." }, 200);
        var sameDay = await CompleteGps(id, Seen(unlocated, .6, "off", WireTime(floor)), LampOnly(located, "on", WireTime(floor.AddSeconds(1))));
        Assert.Equal(new[] { false, false }, BeforeOrderFlags(sameDay));

        // Flagging is not blocking: the Manager still verifies.
        await Send("manager", "POST", $"/{id}/verify", new { }, 200, auditExpected: 3);
        // detected_at stays when it was seen; confirmed_at is when the Manager accepted it, which is what "waiting" counts from.
        var fault = Assert.Single(await FaultsOf(unlocated));
        Assert.Equal(floor, fault.DetectedAt);
        Assert.True(fault.ConfirmedAt > created);
    }

    [Fact]
    public async Task A_flagged_report_is_verified_and_a_report_from_the_future_is_still_refused()
    {
        var unlocated = await UnlocatedPole();
        var located = await PlantPole(.2);
        var id = await StartedGps(unlocated, located);
        var future = WireTime(DateTime.UtcNow.AddDays(1));

        foreach (var locations in new[] { new[] { Seen(unlocated, .6, "off", future) }, new[] { Seen(unlocated, .6, "on"), LampOnly(located, "off", future) } })
            await Send("a", "POST", $"/{id}/complete", new { report_note = LampNote, pole_locations = locations }, 400, "VALIDATION_FAILED");
        Assert.Empty(LampStates(await Send("a", "GET", $"/{id}", null, 200)));

        var flagged = await CompleteGps(id, Seen(unlocated, .6, "on", "2020-10-03T08:00:00.000Z"), LampOnly(located, "on", "2020-10-28T08:00:00.000Z"));
        Assert.Equal(new[] { true, true }, BeforeOrderFlags(flagged));
        await Send("manager", "POST", $"/{id}/verify", new { }, 200, auditExpected: 2);
        Assert.NotNull(await GeomOf(unlocated));
    }

    [Fact]
    public async Task Sync_push_does_not_reject_a_report_from_before_the_day_of_the_order()
    {
        var unlocated = await UnlocatedPole();
        var located = await PlantPole(.2);
        var id = await StartedGps(unlocated, located);
        var response = await clients["a"].PostAsJsonAsync("/api/v1/sync/push", new
        {
            operations = new[]
            {
                new
                {
                    client_op_id = Guid.NewGuid(), op_type = "work_order_complete",
                    payload = new
                    {
                        work_order_id = id, report_note = LampNote,
                        pole_locations = new[] { Seen(unlocated, .6, "off", "2020-10-03T08:00:00.000Z"), LampOnly(located, "on", "2020-10-28T08:00:00.000Z") },
                    },
                },
            },
        });
        response.EnsureSuccessStatusCode();
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Empty(body.GetProperty("rejected").EnumerateArray());
        Assert.Empty(body.GetProperty("conflicts").EnumerateArray());
        var order = await Send("a", "GET", $"/{id}", null, 200);
        Assert.Equal("done", order.GetProperty("wo_status").GetString());
        Assert.Equal(new[] { true, true }, BeforeOrderFlags(order));
    }

    [Fact]
    public async Task Publishing_a_lamp_state_follows_the_confirmed_photo_rules()
    {
        var earlier = DateTime.UtcNow.Date.AddDays(-2);
        var dim = await UnlocatedPole();
        var wasOut = await UnlocatedPole();
        var newer = await UnlocatedPole();
        var known = await UnlocatedPole();
        var id = await StartedGps(dim, wasOut, newer, known);
        await PlantStatus(dim, FixtureStatus.Dim, .7, earlier);
        await PlantStatus(wasOut, FixtureStatus.Out, .9, earlier);
        await PlantStatus(newer, FixtureStatus.Normal, .8, DateTime.UtcNow.Date.AddDays(1));
        var open = await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            // Open, and a lamp_out only by its override: the effective type is what counts.
            var fault = new Fault
            {
                PoleId = known, CommuneId = home, SegmentId = segment, FaultType = FaultType.LampDim, OverrideFaultType = FaultType.LampOut,
                FaultStatus = FaultStatus.InProgress, Severity = Severity.Medium, SourceChannel = SourceChannel.Cv,
                DataSource = DataSource.Simulated, DetectedAt = earlier,
            };
            db.Add(fault);
            await db.SaveChangesAsync();
            return fault.FaultId;
        });
        await CompleteGps(id, Seen(dim, .1, "on"), Seen(wasOut, .3, "on"), Seen(newer, .5, "off"), Seen(known, .7, "off"));

        // Four relocated poles and the order: no fault was raised.
        await Send("manager", "POST", $"/{id}/verify", new { }, 200, auditExpected: 5);

        // ON cannot rebut dim, whose confidence stays too; its clock moves on.
        var kept = (await StatusOf(dim))!;
        Assert.Equal((FixtureStatus.Dim, (double?).7), (kept.FixtureStatus, kept.StatusConfidence));
        Assert.True(kept.LastEvaluatedAt > earlier);
        // ON does rebut out: only normal and dim are kept.
        var lit = (await StatusOf(wasOut))!;
        Assert.Equal((FixtureStatus.Normal, (double?)null), (lit.FixtureStatus, lit.StatusConfidence));
        // A later observation already published wins, and an outdated OFF raises nothing.
        Assert.Equal(FixtureStatus.Normal, (await StatusOf(newer))!.FixtureStatus);
        Assert.Empty(await FaultsOf(newer));
        // The open lamp_out is not doubled.
        Assert.Equal(FixtureStatus.Out, (await StatusOf(known))!.FixtureStatus);
        Assert.Equal(open, Assert.Single(await FaultsOf(known)).FaultId);
    }

    [Fact]
    public async Task A_refused_verify_publishes_no_lamp_state()
    {
        var good = await UnlocatedPole();
        var offRoad = await UnlocatedPole();
        var id = await StartedGps(good, offRoad);
        var bad = Seen(offRoad, .4, "off");
        (bad["lat"], bad["lng"]) = (16.5, 108.5);
        await CompleteGps(id, Seen(good, .2, "off"), bad);

        await Send("manager", "POST", $"/{id}/verify", new { }, 409, "POLE_OFF_SEGMENT");

        foreach (var pole in new[] { good, offRoad })
        {
            Assert.Null(await GeomOf(pole));
            Assert.Null(await StatusOf(pole));
            Assert.Empty(await FaultsOf(pole));
        }
        Assert.Equal("done", (await Send("manager", "GET", $"/{id}", null, 200)).GetProperty("wo_status").GetString());
    }

    [Fact]
    public async Task Lamp_state_migration_flags_open_unlocated_targets_and_refuses_to_drop_reported_states()
    {
        const string previous = "20261129074324_PreserveDeletedIotHistory";
        const string current = "20261129091102_AddPoleGpsLampState";
        await using var container = new PostgreSqlBuilder(TestDatabase.Image)
            .WithDatabase("lamp_state_migration_test").WithUsername("migration_test")
            .WithPassword(System.Security.Cryptography.RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(options, source);
        await using var db = new LuxMapDbContext(options.Options, factory.Services.GetRequiredService<ModuleAssemblyCatalog>(),
            factory.Services.GetRequiredService<ICommuneScopeAccessor>());
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(previous);
        var commune = await OldSchemaCommune.InsertAsync(db, "Lamp state rollback");
        // A fresh account: OldSchemaUser overwrites UserId, and the shared users["a"] is what teardown deletes by id.
        var user = new AppUser { Username = "wolamp" + Guid.NewGuid().ToString("N"), FullName = "Rollback actor", Email = "wolamp@example.invalid",
            Role = UserRole.FieldEngineer, PasswordHash = "unused", PasswordAlgorithm = "pbkdf2-aspnetcore-v3", PasswordSetAt = DateTime.UtcNow };
        await OldSchemaUser.InsertAsync(db, user);
        var road = await db.Database.SqlQuery<string>($"""
            INSERT INTO road_segment (commune_id,segment_name,road_class,data_source,geom,length_m)
            VALUES ({commune},'Lamp road','inter_village','simulated',ST_GeomFromText('LINESTRING(108 16,108.01 16.01)',4326),100)
            RETURNING segment_id AS "Value"
            """).ToListAsync();
        var order = Assert.Single(await db.Database.SqlQuery<string>($"""
            INSERT INTO work_order (commune_id,title,created_by,task_kind,wo_status,segment_id,assigned_to,assigned_at,started_at)
            VALUES ({commune},'Lamp rollback',{user.UserId},'pole_gps_update','in_progress',{road[0]},{user.UserId},now(),now())
            RETURNING work_order_id AS "Value"
            """).ToListAsync());
        async Task<string> Target(int position, bool located, bool released)
        {
            var pole = Assert.Single(await db.Database.SqlQuery<string>($"""
                INSERT INTO pole (commune_id,segment_id,data_source,geom) VALUES ({commune},{road[0]},'simulated',
                    CASE WHEN {located} THEN ST_SetSRID(ST_MakePoint(108.002,16.002),4326) END) RETURNING pole_id AS "Value"
                """).ToListAsync());
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO work_order_pole_target (work_order_id,position,pole_id,commune_id,released_at)
                VALUES ({order},{position},{pole},{commune},CASE WHEN {released} THEN now() END)
                """);
            return pole;
        }
        var unlocated = await Target(0, located: false, released: false);
        await Target(1, located: true, released: false);
        await Target(2, located: false, released: true);

        await migrator.MigrateAsync(current);

        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal([unlocated], await db.Database.SqlQuery<string>(
            $"SELECT pole_id AS \"Value\" FROM work_order_pole_target WHERE was_unlocated").ToListAsync());

        // A state needs a report and an eligible pole, whoever writes it.
        Task<int> Report(int position, string state, bool located) => db.Database.ExecuteSqlAsync($"""
            UPDATE work_order_pole_target SET reported_lamp_state = {state},
                reported_lat = CASE WHEN {located} THEN 16.0 END, reported_lng = CASE WHEN {located} THEN 108.0 END,
                reported_captured_at = CASE WHEN {located} THEN now() END
            WHERE position = {position}
            """);
        foreach (var (position, state, located, constraint) in new[]
        {
            (0, "off", false, "ck_work_order_pole_target_lamp_state_allowed"),
            (1, "off", true, "ck_work_order_pole_target_lamp_state_allowed"),
            (0, "dim", true, "ck_work_order_pole_target_reported_lamp_state"),
        })
            Assert.Equal(constraint, (await Assert.ThrowsAsync<PostgresException>(() => Report(position, state, located))).ConstraintName);

        Assert.Equal(1, await Report(0, "off", located: true));
        var refused = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
        Assert.Contains("AddPoleGpsLampState cannot be rolled back", refused.MessageText);
        Assert.Equal("off", await db.Database.SqlQuery<string>(
            $"SELECT reported_lamp_state AS \"Value\" FROM work_order_pole_target WHERE position = 0").SingleAsync());

        await db.Database.ExecuteSqlAsync($"UPDATE work_order_pole_target SET reported_lamp_state = NULL");
        await migrator.MigrateAsync(previous);
        Assert.Equal(0, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM information_schema.columns
            WHERE table_name = 'work_order_pole_target' AND column_name IN ('was_unlocated', 'reported_lamp_state')
            """).SingleAsync());
        Assert.Equal(3, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM work_order_pole_target").SingleAsync());
        await migrator.MigrateAsync(current);
    }

    [Fact]
    public async Task Every_pole_migration_lets_a_located_pole_carry_a_lamp_state_and_refuses_to_lose_one()
    {
        const string previous = "20261206001434_AddSegmentOutageClustering";
        const string current = "20261207123224_AllowLampStateOnEveryGpsPole";
        await using var container = new PostgreSqlBuilder(TestDatabase.Image)
            .WithDatabase("lamp_every_pole_migration_test").WithUsername("migration_test")
            .WithPassword(System.Security.Cryptography.RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(options, source);
        await using var db = new LuxMapDbContext(options.Options, factory.Services.GetRequiredService<ModuleAssemblyCatalog>(),
            factory.Services.GetRequiredService<ICommuneScopeAccessor>());
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(previous);
        var commune = await OldSchemaCommune.InsertAsync(db, "Lamp every pole");
        var user = new AppUser { Username = "woevery" + Guid.NewGuid().ToString("N"), FullName = "Every pole actor", Email = "woevery@example.invalid",
            Role = UserRole.FieldEngineer, PasswordHash = "unused", PasswordAlgorithm = "pbkdf2-aspnetcore-v3", PasswordSetAt = DateTime.UtcNow };
        await OldSchemaUser.InsertAsync(db, user);
        var road = Assert.Single(await db.Database.SqlQuery<string>($"""
            INSERT INTO road_segment (commune_id,segment_name,road_class,data_source,geom,length_m)
            VALUES ({commune},'Lamp road','inter_village','simulated',ST_GeomFromText('LINESTRING(108 16,108.01 16.01)',4326),100)
            RETURNING segment_id AS "Value"
            """).ToListAsync());
        var order = Assert.Single(await db.Database.SqlQuery<string>($"""
            INSERT INTO work_order (commune_id,title,created_by,task_kind,wo_status,segment_id,assigned_to,assigned_at,started_at)
            VALUES ({commune},'Lamp every pole',{user.UserId},'pole_gps_update','in_progress',{road},{user.UserId},now(),now())
            RETURNING work_order_id AS "Value"
            """).ToListAsync());
        var pole = Assert.Single(await db.Database.SqlQuery<string>($"""
            INSERT INTO pole (commune_id,segment_id,data_source,geom)
            VALUES ({commune},{road},'simulated',ST_SetSRID(ST_MakePoint(108.002,16.002),4326)) RETURNING pole_id AS "Value"
            """).ToListAsync());
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO work_order_pole_target (work_order_id,position,pole_id,commune_id,was_unlocated)
            VALUES ({order},0,{pole},{commune},false)
            """);
        Task<int> Report(string state, bool located) => db.Database.ExecuteSqlAsync($"""
            UPDATE work_order_pole_target SET reported_lamp_state = {state},
                reported_lat = CASE WHEN {located} THEN 16.002 END, reported_lng = CASE WHEN {located} THEN 108.002 END,
                reported_captured_at = CASE WHEN {located} THEN now() END
            """);
        const string allowed = "ck_work_order_pole_target_lamp_state_allowed";
        Assert.Equal(allowed, (await Assert.ThrowsAsync<PostgresException>(() => Report("off", located: true))).ConstraintName);

        await migrator.MigrateAsync(current);

        Assert.False(db.Database.HasPendingModelChanges());
        // A state still rides on a report, but no longer only on a pole that had no position.
        Assert.Equal(allowed, (await Assert.ThrowsAsync<PostgresException>(() => Report("off", located: false))).ConstraintName);
        Assert.Equal(1, await Report("off", located: true));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
        Assert.Contains("AllowLampStateOnEveryGpsPole cannot be rolled back", refused.MessageText);
        Assert.Equal("off", await db.Database.SqlQuery<string>($"SELECT reported_lamp_state AS \"Value\" FROM work_order_pole_target").SingleAsync());

        await db.Database.ExecuteSqlAsync($"UPDATE work_order_pole_target SET reported_lamp_state = NULL");
        await migrator.MigrateAsync(previous);
        Assert.Equal(allowed, (await Assert.ThrowsAsync<PostgresException>(() => Report("off", located: true))).ConstraintName);
        await migrator.MigrateAsync(current);
    }

    [Fact]
    public async Task Lamp_only_migration_takes_a_report_without_a_position_only_for_a_located_pole()
    {
        const string previous = "20261207123224_AllowLampStateOnEveryGpsPole";
        const string current = "20261207124140_AllowLampOnlyGpsPoleReport";
        await using var container = new PostgreSqlBuilder(TestDatabase.Image)
            .WithDatabase("lamp_only_migration_test").WithUsername("migration_test")
            .WithPassword(System.Security.Cryptography.RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(options, source);
        await using var db = new LuxMapDbContext(options.Options, factory.Services.GetRequiredService<ModuleAssemblyCatalog>(),
            factory.Services.GetRequiredService<ICommuneScopeAccessor>());
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(previous);
        var commune = await OldSchemaCommune.InsertAsync(db, "Lamp only");
        var user = new AppUser { Username = "wolamponly" + Guid.NewGuid().ToString("N"), FullName = "Lamp only actor", Email = "wolamponly@example.invalid",
            Role = UserRole.FieldEngineer, PasswordHash = "unused", PasswordAlgorithm = "pbkdf2-aspnetcore-v3", PasswordSetAt = DateTime.UtcNow };
        await OldSchemaUser.InsertAsync(db, user);
        var road = Assert.Single(await db.Database.SqlQuery<string>($"""
            INSERT INTO road_segment (commune_id,segment_name,road_class,data_source,geom,length_m)
            VALUES ({commune},'Lamp road','inter_village','simulated',ST_GeomFromText('LINESTRING(108 16,108.01 16.01)',4326),100)
            RETURNING segment_id AS "Value"
            """).ToListAsync());
        var order = Assert.Single(await db.Database.SqlQuery<string>($"""
            INSERT INTO work_order (commune_id,title,created_by,task_kind,wo_status,segment_id,assigned_to,assigned_at,started_at)
            VALUES ({commune},'Lamp only',{user.UserId},'pole_gps_update','in_progress',{road},{user.UserId},now(),now())
            RETURNING work_order_id AS "Value"
            """).ToListAsync());
        foreach (var (position, unlocated) in new[] { (0, false), (1, true) })
        {
            var pole = Assert.Single(await db.Database.SqlQuery<string>($"""
                INSERT INTO pole (commune_id,segment_id,data_source,geom) VALUES ({commune},{road},'simulated',
                    CASE WHEN {!unlocated} THEN ST_SetSRID(ST_MakePoint(108.002,16.002),4326) END) RETURNING pole_id AS "Value"
                """).ToListAsync());
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO work_order_pole_target (work_order_id,position,pole_id,commune_id,was_unlocated)
                VALUES ({order},{position},{pole},{commune},{unlocated})
                """);
        }
        Task<int> LampOnly(int position, string state) => db.Database.ExecuteSqlAsync($"""
            UPDATE work_order_pole_target SET reported_lamp_state = {state}, reported_captured_at = now() WHERE position = {position}
            """);
        Task<int> TimeOnly(int position) => db.Database.ExecuteSqlAsync($"""
            UPDATE work_order_pole_target SET reported_lamp_state = NULL, reported_captured_at = now() WHERE position = {position}
            """);
        const string complete = "ck_work_order_pole_target_report_complete";
        // Before PG-24 both checks refuse it; Postgres names whichever it tests first.
        string[] old = [complete, "ck_work_order_pole_target_lamp_state_allowed"];
        Assert.Contains((await Assert.ThrowsAsync<PostgresException>(() => LampOnly(0, "off"))).ConstraintName, old);

        await migrator.MigrateAsync(current);

        Assert.False(db.Database.HasPendingModelChanges());
        // Only a pole that had a position, and only with a state.
        Assert.Equal(complete, (await Assert.ThrowsAsync<PostgresException>(() => LampOnly(1, "off"))).ConstraintName);
        Assert.Equal(complete, (await Assert.ThrowsAsync<PostgresException>(() => TimeOnly(0))).ConstraintName);
        Assert.Equal(1, await LampOnly(0, "off"));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
        Assert.Contains("AllowLampOnlyGpsPoleReport cannot be rolled back", refused.MessageText);

        await db.Database.ExecuteSqlAsync($"UPDATE work_order_pole_target SET reported_lamp_state = NULL, reported_captured_at = NULL");
        await migrator.MigrateAsync(previous);
        Assert.Contains((await Assert.ThrowsAsync<PostgresException>(() => LampOnly(0, "off"))).ConstraintName, old);
        await migrator.MigrateAsync(current);
    }
}
