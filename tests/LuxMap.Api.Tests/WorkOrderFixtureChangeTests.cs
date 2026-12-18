using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Sync.Entities;
using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace LuxMap.Api.Tests;

// Uses the existing PostGIS host, isolated communes/accounts, audited Send and evidence helpers.
public partial class WorkOrderTests
{
    private async Task<object[]> RepairedReports(string id)
    {
        var poles = await PolesOf(id);
        return poles.GetProperty("items").EnumerateArray().Where(p => p.GetProperty("work_order_fault_ids").GetArrayLength() > 0)
            .Select(p => (object)new { pole_id = p.GetProperty("pole_id").GetString(), action = "repaired_in_place" }).ToArray();
    }

    private async Task<string> FixtureRepair(params string[] poleIds)
    {
        var id = await StartedRepair(poleIds);
        await PlantAfterPhoto(id);
        return id;
    }

    private async Task<string> StartedRepair(params string[] poleIds)
    {
        var faults = new List<string>();
        foreach (var pole in poleIds) faults.Add(await PlantPoleFault(pole, FaultStatus.Confirmed));
        var id = await Create("repair", faults.ToArray(), users["a"].UserId);
        await Send("a", "POST", $"/{id}/start", new { }, 200);
        return id;
    }

    private static DateOnly FixtureToday => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh")));

    private static JsonObject FixtureReportBody(string pole, string action, int? months = null, bool reason = true)
    {
        var body = new JsonObject { ["pole_id"] = pole, ["action"] = action };
        if (action is "replaced" or "installed_new")
        {
            body["replaced_on"] = FixtureToday.ToString("yyyy-MM-dd");
            body["manufacturer"] = "Fixture maker"; body["lamp_model"] = "LED model";
            body["lamp_watt"] = 120; body["lamp_count"] = 2; body["warranty_months"] = months;
            if (reason) body["label_photo_missing_reason"] = "The label was worn away";
        }
        if (action == "not_fixed") body["note"] = "Replacement requires another visit";
        return body;
    }

    private Task<JsonElement> CompleteFixtures(string id, object[] reports, int expected = 200, string? error = null)
        => Send("a", "POST", $"/{id}/complete", new { report_note = "Checked the repair at each pole", fixture_changes = reports }, expected, error);

    private Task<Fixture[]> FixturesAt(string pole) => Db(db => db.Set<Fixture>().IgnoreQueryFilters().AsNoTracking()
        .Where(f => f.PoleId == pole).ToArrayAsync());

    private static void FixturePoleError(JsonElement response, string pole)
        => Assert.Equal(new[] { pole }, response.GetProperty("error").GetProperty("details").GetProperty("pole_ids").EnumerateArray().Select(p => p.GetString()));

    [Theory]
    [InlineData("repaired_in_place", true)]
    [InlineData("repaired_in_place", false)]
    [InlineData("replaced", true)]
    [InlineData("installed_new", false)]
    [InlineData("not_fixed", true)]
    [InlineData("not_fixed", false)]
    public async Task Fixture_actions_save_reports_at_complete_and_apply_only_at_verify(string action, bool inService)
    {
        var pole = await PlantPole(.2, lamp: inService, status: FixtureStatus.Out);
        var original = (await FixturesAt(pole)).SingleOrDefault();
        await Db(async db => { using var system = db.EnterUnscopedSystemWriteBackdoor();
            var row = await db.Set<Pole>().IgnoreQueryFilters().SingleAsync(p => p.PoleId == pole);
            row.DataSource = DataSource.CalibrationRig; await db.SaveChangesAsync(); return 0; });
        var id = await FixtureRepair(pole);
        var report = FixtureReportBody(pole, action, 24);
        var completed = await CompleteFixtures(id, [report]);
        var item = Assert.Single(completed.GetProperty("fixture_changes").EnumerateArray());
        Assert.Equal(original?.FixtureId, item.GetProperty("old_fixture_id").GetString());
        if (original is null) Assert.Equal(JsonValueKind.Null, item.GetProperty("old_lamp_watt").ValueKind);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("new_fixture_id").ValueKind);
        Assert.Equal(action == "repaired_in_place" && !inService, item.GetProperty("fixture_missing").GetBoolean());
        Assert.Equal(inService ? 1 : 0, (await FixturesAt(pole)).Length);
        if (original is not null) Assert.Null((await FixturesAt(pole)).Single().RemovedDate);
        var verified = await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        Assert.Equal("verified", verified.GetProperty("wo_status").GetString());
        var after = await FixturesAt(pole);
        var newId = verified.GetProperty("fixture_changes")[0].GetProperty("new_fixture_id").GetString();
        if (action is "replaced" or "installed_new")
        {
            var fresh = Assert.Single(after, f => f.RemovedDate is null);
            Assert.Equal(newId, fresh.FixtureId); Assert.NotEqual(original?.FixtureId, fresh.FixtureId);
            Assert.Equal(FixtureToday, fresh.InstallDate); Assert.Equal(FixtureToday.AddMonths(24), fresh.WarrantyExpiry);
            Assert.Equal(home, fresh.CommuneId); Assert.Equal(DataSource.CalibrationRig, fresh.DataSource);
            Assert.Equal(FixtureSlots.First, fresh.Slot); Assert.Equal(FixtureType.LedRoadLamp, fresh.FixtureType);
            Assert.Equal(PowerSource.Grid, fresh.PowerSource); Assert.Equal(120, fresh.LampWatt); Assert.Equal(2, fresh.LampCount);
            Assert.Equal("Fixture maker", fresh.Manufacturer); Assert.Equal("LED model", fresh.LampModel);
            if (original is not null) Assert.Equal(FixtureToday, after.Single(f => f.FixtureId == original.FixtureId).RemovedDate);
        }
        else { Assert.Null(newId); Assert.Equal(inService ? 1 : 0, after.Length); }
        var fault = Assert.Single(await Db(db => db.Set<Fault>().IgnoreQueryFilters().Where(f => f.PoleId == pole).ToArrayAsync()));
        Assert.Equal(action == "not_fixed" ? FaultStatus.InProgress : FaultStatus.Verified, fault.FaultStatus);
        Assert.Equal(action == "not_fixed" ? FixtureStatus.Out : FixtureStatus.Normal, (await RepairPoleStatus(pole)).FixtureStatus);
        var audits = await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().Where(a => a.EntityId == id
            && (a.Action == AuditAction.Completed || a.Action == AuditAction.Verified)).ToArrayAsync());
        Assert.Equal(2, audits.Length);
        foreach (var audit in audits)
        {
            var snapshot = JsonDocument.Parse(audit.AfterState!).RootElement;
            Assert.Equal(action, Assert.Single(snapshot.GetProperty("fixture_changes").EnumerateArray()).GetProperty("action").GetString());
        }
        Assert.Equal(newId, JsonDocument.Parse(audits.Single(a => a.Action == AuditAction.Verified).AfterState!).RootElement
            .GetProperty("fixture_changes")[0].GetProperty("new_fixture_id").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(120)]
    public async Task Fixture_warranty_uses_the_replacement_date_and_never_stores_months(int? months)
    {
        var pole = await PlantPole(.2);
        var id = await FixtureRepair(pole);
        await CompleteFixtures(id, [FixtureReportBody(pole, "installed_new", months)]);
        var verified = await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        Assert.Equal(months, verified.GetProperty("fixture_changes")[0].GetProperty("warranty_months").Deserialize<int?>());
        Assert.Equal(months is { } m ? FixtureToday.AddMonths(m) : (DateOnly?)null, (await FixturesAt(pole)).Single().WarrantyExpiry);
        Assert.Null(typeof(Fixture).GetProperty("WarrantyMonths"));
        Assert.Null(typeof(WorkOrderFixtureChange).GetProperty("WarrantyMonths"));
    }

    [Theory]
    [InlineData("replaced", false, "FIXTURE_NOT_IN_SERVICE")]
    [InlineData("installed_new", true, "FIXTURE_ALREADY_IN_SERVICE")]
    public async Task Fixture_complete_checks_in_service_state_without_writes(string action, bool inService, string code)
    {
        var pole = await PlantPole(.2, lamp: inService); var id = await FixtureRepair(pole);
        FixturePoleError(await CompleteFixtures(id, [FixtureReportBody(pole, action)], 409, code), pole);
        Assert.Empty(await Db(db => db.Set<WorkOrderFixtureChange>().IgnoreQueryFilters().Where(r => r.WorkOrderId == id).ToArrayAsync()));
        Assert.Equal(WorkOrderStatus.InProgress, await Db(db => db.Set<WorkOrder>().IgnoreQueryFilters().Where(w => w.WorkOrderId == id).Select(w => w.WoStatus).SingleAsync()));
    }

    [Fact]
    public async Task Fixture_reports_require_only_fault_poles_and_allow_optional_road_poles()
    {
        var required = await PlantPole(.2); var optional = await PlantPole(.3);
        var id = await FixtureRepair(required);
        // Give the repair a segment as a legacy/feeder-repair order may have; optional is returned by /poles.
        await Db(async db => { using var system = db.EnterUnscopedSystemWriteBackdoor();
            var wo = await db.Set<WorkOrder>().IgnoreQueryFilters().SingleAsync(w => w.WorkOrderId == id);
            wo.SegmentId = segment; await db.SaveChangesAsync(); return 0; });
        FixturePoleError(await CompleteFixtures(id, [], 409, "FIXTURE_CHANGES_REQUIRED"), required);
        await CompleteFixtures(id, [FixtureReportBody(required, "repaired_in_place"), FixtureReportBody(optional, "installed_new")]);
        await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        Assert.Single(await FixturesAt(optional));
    }

    [Theory]
    [InlineData("inspection")]
    [InlineData("survey")]
    [InlineData("pole_gps_update")]
    [InlineData("maintenance")]
    public async Task Fixture_changes_are_rejected_on_every_other_work_order_kind(string kind)
    {
        string id;
        if (kind == "inspection") { id = await Plant(WorkOrderStatus.InProgress); }
        else if (kind == "survey") { id = await SurveyOrderOn(segment); await Send("a", "POST", $"/{id}/start", new { }, 200); }
        else if (kind == "pole_gps_update") { id = await CreateGps([await UnlocatedPole()]); await Send("a", "POST", $"/{id}/start", new { }, 200); }
        else { var (cabinet, _) = await MaintenanceAssets(); id = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet)]); await Send("a", "POST", $"/{id}/start", new { }, 200); }
        await CompleteFixtures(id, [], 400, "VALIDATION_FAILED");
        var sync = await MaintenancePush([MaintenanceOp("work_order_complete", id, payload: new { work_order_id = id,
            report_note = "Checked the order on site", fixture_changes = Array.Empty<object>() })]);
        Assert.Equal("VALIDATION_FAILED", Assert.Single(sync.GetProperty("rejected").EnumerateArray()).GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_repair_detail_reads_the_removed_fixture_label_by_its_original_id()
    {
        var pole = await PlantPole(.2, lamp: true);
        var code = "old-label-" + Guid.NewGuid().ToString("N");
        var old = await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var fixture = await db.Set<Fixture>().IgnoreQueryFilters().SingleAsync(x => x.PoleId == pole);
            fixture.Manufacturer = "Previous manufacturer";
            fixture.LampModel = "Previous LED model";
            fixture.LampCode = code;
            fixture.WarrantyExpiry = fixture.InstallDate.AddYears(1);
            await db.SaveChangesAsync();
            return fixture;
        });
        var id = await FixtureRepair(pole);
        var completed = await CompleteFixtures(id, [FixtureReportBody(pole, "replaced", 12)]);
        Assert.Equal(code, completed.GetProperty("fixture_changes")[0].GetProperty("old_lamp_code").GetString());
        await Send("manager", "POST", $"/{id}/verify", new { }, 200);

        var detail = await Send("manager", "GET", $"/{id}", null, 200);
        var item = Assert.Single(detail.GetProperty("fixture_changes").EnumerateArray());
        Assert.Equal(old.FixtureId, item.GetProperty("old_fixture_id").GetString());
        Assert.Equal(old.Manufacturer, item.GetProperty("old_manufacturer").GetString());
        Assert.Equal(old.LampModel, item.GetProperty("old_lamp_model").GetString());
        Assert.Equal(code, item.GetProperty("old_lamp_code").GetString());
        Assert.Equal(old.LampWatt, item.GetProperty("old_lamp_watt").GetInt32());
        Assert.Equal(old.LampCount, item.GetProperty("old_lamp_count").GetInt32());
        Assert.Equal(old.InstallDate.ToString("yyyy-MM-dd"), item.GetProperty("old_install_date").GetString());
        Assert.Equal(old.WarrantyExpiry!.Value.ToString("yyyy-MM-dd"), item.GetProperty("old_warranty_expiry").GetString());
        Assert.Equal(FixtureToday, (await FixturesAt(pole)).Single(x => x.FixtureId == old.FixtureId).RemovedDate);
    }

    [Fact]
    public async Task The_latest_return_time_separates_uploaded_photos_even_after_resubmission()
    {
        var pole = await PlantPole(.2);
        var id = await StartedRepair(pole);
        var reports = new[] { FixtureReportBody(pole, "repaired_in_place") };
        Assert.Equal(JsonValueKind.Null, (await Send("manager", "GET", $"/{id}", null, 200)).GetProperty("last_returned_at").ValueKind);
        var before = await Upload("a", id, "after", poleId: pole);
        Assert.Equal(201, before.Status);
        await CompleteFixtures(id, reports);
        var firstReturn = await Send("manager", "POST", $"/{id}/return", new { note = "Check the first set of photos" }, 200);
        var firstReturnedAt = firstReturn.GetProperty("last_returned_at").GetDateTime();
        Assert.True(before.Body.GetProperty("uploaded_at").GetDateTime() < firstReturnedAt);

        await CompleteFixtures(id, reports);
        var secondReturn = await Send("manager", "POST", $"/{id}/return", new { note = "Check the revised report" }, 200);
        var secondReturnedAt = secondReturn.GetProperty("last_returned_at").GetDateTime();
        Assert.True(secondReturnedAt > firstReturnedAt);
        var after = await Upload("a", id, "after", poleId: pole);
        Assert.Equal(201, after.Status);
        Assert.True(after.Body.GetProperty("uploaded_at").GetDateTime() > secondReturnedAt);
        Assert.True(after.Body.GetProperty("captured_at").GetDateTime() < secondReturnedAt);
        var resubmitted = await CompleteFixtures(id, reports);
        Assert.Equal(secondReturnedAt, resubmitted.GetProperty("last_returned_at").GetDateTime());
    }

    [Theory]
    [InlineData("action", "bogus")]
    [InlineData("action", null)]
    [InlineData("lamp_count", "0")]
    [InlineData("lamp_count", "5")]
    [InlineData("lamp_watt", "0")]
    [InlineData("lamp_watt", "10001")]
    [InlineData("lamp_watt", null)]
    [InlineData("warranty_months", "-1")]
    [InlineData("warranty_months", "121")]
    [InlineData("replaced_on", null)]
    [InlineData("replaced_on", "tomorrow")]
    [InlineData("replaced_on", "yesterday")]
    [InlineData("manufacturer", "long")]
    [InlineData("lamp_model", "long")]
    [InlineData("lamp_code", "long")]
    [InlineData("note", "long")]
    [InlineData("label_photo_missing_reason", "long")]
    [InlineData("label_photo_missing_reason", " ")]
    public async Task Fixture_input_is_validated_in_the_service_for_http_and_sync(string field, string? value)
    {
        var pole = await PlantPole(.2); var id = await FixtureRepair(pole); var report = FixtureReportBody(pole, "installed_new");
        report[field] = value switch
        {
            null => null,
            "tomorrow" => JsonValue.Create(FixtureToday.AddDays(1).ToString("yyyy-MM-dd")),
            "yesterday" => JsonValue.Create(FixtureToday.AddDays(-1).ToString("yyyy-MM-dd")),
            "long" => JsonValue.Create(new string('x', field switch { "note" => 2001, "label_photo_missing_reason" => 501, "lamp_code" => 65, _ => 129 })),
            _ when int.TryParse(value, out var n) => JsonValue.Create(n),
            _ => JsonValue.Create(value),
        };
        FixturePoleError(await CompleteFixtures(id, [report], 400, "VALIDATION_FAILED"), pole);
        var result = await MaintenancePush([MaintenanceOp("work_order_complete", id, payload: new { work_order_id = id,
            report_note = "Checked the lamp on site", fixture_changes = new[] { report } })]);
        var rejected = Assert.Single(result.GetProperty("rejected").EnumerateArray()).GetProperty("error");
        Assert.Equal("VALIDATION_FAILED", rejected.GetProperty("code").GetString());
        Assert.Equal(new[] { pole }, rejected.GetProperty("details").GetProperty("pole_ids").EnumerateArray().Select(p => p.GetString()));
        Assert.Empty(await FixturesAt(pole));
        Assert.Empty(await Db(db => db.Set<WorkOrderFixtureChange>().IgnoreQueryFilters().Where(r => r.WorkOrderId == id).ToArrayAsync()));
    }

    [Fact]
    public async Task Fixture_report_rejects_duplicates_unrelated_poles_server_fields_and_action_only_fields()
    {
        var pole = await PlantPole(.2); var unrelated = await PlantPole(.3, road: foreignSegment);
        var id = await FixtureRepair(pole); var valid = FixtureReportBody(pole, "repaired_in_place");
        await CompleteFixtures(id, [valid, valid], 400, "VALIDATION_FAILED");
        await CompleteFixtures(id, [FixtureReportBody(unrelated, "repaired_in_place")], 400, "VALIDATION_FAILED");
        var withoutNote = FixtureReportBody(pole, "not_fixed"); withoutNote.Remove("note");
        await CompleteFixtures(id, [withoutNote], 400, "VALIDATION_FAILED");
        foreach (var field in new[] { "commune_id", "data_source", "old_fixture_id", "new_fixture_id" })
        {
            var report = FixtureReportBody(pole, "repaired_in_place"); report[field] = home;
            await CompleteFixtures(id, [report], 400, "SERVER_OWNED_FIELD");
        }
        valid["manufacturer"] = "Cannot describe a new lamp on an in-place repair";
        await CompleteFixtures(id, [valid], 400, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Fixture_label_is_repair_only_requires_a_target_and_substitutes_for_a_missing_reason()
    {
        var pole = await PlantPole(.2); var id = await FixtureRepair(pole);
        FixturePoleError(await CompleteFixtures(id, [FixtureReportBody(pole, "installed_new", reason: false)], 409, "FIXTURE_LABEL_REQUIRED"), pole);
        Assert.Equal(400, (await Upload("a", id, "fixture_label")).Status);
        var outside = await PlantPole(.3, road: foreignSegment);
        Assert.Equal(409, (await Upload("a", id, "fixture_label", poleId: outside)).Status);
        var inspect = await Plant(WorkOrderStatus.InProgress);
        Assert.Equal(400, (await Upload("a", inspect, "fixture_label", poleId: pole)).Status);
        var label = await Upload("a", id, "fixture_label", poleId: pole);
        Assert.Equal(201, label.Status); Assert.Equal("fixture_label", label.Body.GetProperty("kind").GetString());
        await CompleteFixtures(id, [FixtureReportBody(pole, "installed_new", reason: false)]);
        await Send("manager", "POST", $"/{id}/verify", new { }, 200);
    }

    [Fact]
    public async Task Fixture_return_resubmission_replaces_the_entire_report_and_audits_each_submission()
    {
        var first = await PlantPole(.2); var second = await PlantPole(.3); var id = await FixtureRepair(first);
        await Db(async db => { using var system = db.EnterUnscopedSystemWriteBackdoor();
            var wo = await db.Set<WorkOrder>().IgnoreQueryFilters().SingleAsync(w => w.WorkOrderId == id);
            wo.SegmentId = segment; await db.SaveChangesAsync(); return 0; });
        await CompleteFixtures(id, [FixtureReportBody(first, "not_fixed"), FixtureReportBody(second, "installed_new")]);
        await Send("manager", "POST", $"/{id}/return", new { note = "Try repairing the first pole" }, 200);
        await CompleteFixtures(id, [FixtureReportBody(first, "repaired_in_place")]);
        var detail = await Send("manager", "GET", $"/{id}", null, 200);
        Assert.Equal(first, Assert.Single(detail.GetProperty("fixture_changes").EnumerateArray()).GetProperty("pole_id").GetString());
        var audits = await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().Where(a => a.EntityId == id && a.Action == AuditAction.Completed).ToArrayAsync());
        Assert.Equal(new[] { 1, 2 }, audits.Select(a => JsonDocument.Parse(a.AfterState!).RootElement.GetProperty("fixture_changes").GetArrayLength()).Order());
        await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        Assert.Empty(await FixturesAt(second));
    }

    [Theory]
    [InlineData("replaced", "retire")]
    [InlineData("replaced", "replace")]
    [InlineData("installed_new", "install")]
    [InlineData("repaired_in_place", "install")]
    [InlineData("not_fixed", "install")]
    public async Task Fixture_verify_refuses_changed_inventory_and_rolls_back_everything(string action, string mutation)
    {
        var pole = await PlantPole(.2, lamp: action == "replaced", status: FixtureStatus.Out); var id = await FixtureRepair(pole);
        await CompleteFixtures(id, [FixtureReportBody(pole, action)]);
        await Db(async db => { using var system = db.EnterUnscopedSystemWriteBackdoor();
            var old = await db.Set<Fixture>().IgnoreQueryFilters().SingleOrDefaultAsync(f => f.PoleId == pole && f.RemovedDate == null);
            if (old is not null) { old.RemovedDate = FixtureToday; await db.SaveChangesAsync(); }
            if (mutation != "retire") { db.Add(new Fixture { PoleId = pole, CommuneId = home, FixtureType = FixtureType.LedRoadLamp,
                PowerSource = PowerSource.Grid, LampWatt = 50, InstallDate = FixtureToday, DataSource = DataSource.Simulated }); await db.SaveChangesAsync(); }
            return 0; });
        var before = await FixturesAt(pole);
        FixturePoleError(await Send("manager", "POST", $"/{id}/verify", new { }, 409, "FIXTURE_STATE_CHANGED"), pole);
        Assert.Equal(before.Select(f => (f.FixtureId, f.RemovedDate)), (await FixturesAt(pole)).Select(f => (f.FixtureId, f.RemovedDate)));
        var detail = await Send("manager", "GET", $"/{id}", null, 200);
        Assert.Equal("done", detail.GetProperty("wo_status").GetString());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("fixture_changes")[0].GetProperty("new_fixture_id").ValueKind);
        Assert.Equal("in_progress", detail.GetProperty("faults")[0].GetProperty("fault_status").GetString());
        Assert.Null(await Db(db => db.Set<WorkOrderFault>().IgnoreQueryFilters().Where(l => l.WorkOrderId == id).Select(l => l.ReleasedAt).SingleAsync()));
        Assert.Equal(FixtureStatus.Out, (await RepairPoleStatus(pole)).FixtureStatus);
    }

    [Fact]
    public async Task Fixture_not_fixed_releases_the_fault_for_another_repair_which_can_close_it()
    {
        var pole = await PlantPole(.2, status: FixtureStatus.Out); var id = await FixtureRepair(pole);
        await CompleteFixtures(id, [FixtureReportBody(pole, "not_fixed")]);
        var verified = await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        var fault = verified.GetProperty("fault_ids")[0].GetString()!;
        Assert.NotNull(await Db(db => db.Set<WorkOrderFault>().IgnoreQueryFilters().Where(l => l.WorkOrderId == id).Select(l => l.ReleasedAt).SingleAsync()));
        var next = await Create("repair", [fault], users["a"].UserId);
        await Send("a", "POST", $"/{next}/start", new { }, 200); await PlantAfterPhoto(next);
        await CompleteFixtures(next, [FixtureReportBody(pole, "repaired_in_place")]);
        await Send("manager", "POST", $"/{next}/verify", new { }, 200);
        Assert.Equal(FaultStatus.Verified, await Db(db => db.Set<Fault>().IgnoreQueryFilters().Where(f => f.FaultId == fault).Select(f => f.FaultStatus).SingleAsync()));
    }

    [Theory]
    [InlineData("required", "FIXTURE_CHANGES_REQUIRED")]
    [InlineData("state", "FIXTURE_NOT_IN_SERVICE")]
    [InlineData("occupied", "FIXTURE_ALREADY_IN_SERVICE")]
    [InlineData("label", "FIXTURE_LABEL_REQUIRED")]
    [InlineData("code", "LAMP_CODE_TAKEN")]
    public async Task Fixture_sync_conflicts_keep_pole_details_and_do_not_record_receipts(string scenario, string code)
    {
        var pole = await PlantPole(.2, lamp: scenario == "occupied"); var id = await FixtureRepair(pole);
        var report = FixtureReportBody(pole, scenario == "state" ? "replaced" : "installed_new", reason: scenario != "label");
        if (scenario == "code")
        {
            report["lamp_code"] = "used-code";
            await Db(async db => { using var system = db.EnterUnscopedSystemWriteBackdoor();
                var other = await PlantPole(.3, lamp: true);
                var f = await db.Set<Fixture>().IgnoreQueryFilters().SingleAsync(f => f.PoleId == other);
                f.LampCode = "used-code"; f.RemovedDate = FixtureToday; await db.SaveChangesAsync(); return 0; });
        }
        var reports = scenario == "required" ? Array.Empty<object>() : new object[] { report };
        FixturePoleError(await CompleteFixtures(id, reports, 409, code), pole);
        var key = Guid.NewGuid(); var result = await MaintenancePush([MaintenanceOp("work_order_complete", id, key,
            new { work_order_id = id, report_note = "Checked the lamp offline", fixture_changes = reports })]);
        var conflict = Assert.Single(result.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(code, conflict.GetProperty("reason").GetString());
        Assert.Equal(new[] { pole }, conflict.GetProperty("details").GetProperty("pole_ids").EnumerateArray().Select(p => p.GetString()));
        Assert.False(await Db(db => db.Set<SyncOperation>().AnyAsync(o => o.ClientOpId == key)));
    }

    [Fact]
    public async Task Fixture_sync_completion_replays_and_keeps_the_report_for_verification()
    {
        var pole = await PlantPole(.2); var id = await FixtureRepair(pole); var key = Guid.NewGuid();
        var op = MaintenanceOp("work_order_complete", id, key, new { work_order_id = id,
            report_note = "Replaced the lamp offline", fixture_changes = new[] { FixtureReportBody(pole, "installed_new", 0) } });
        Assert.Single((await MaintenancePush([op])).GetProperty("applied").EnumerateArray());
        Assert.True(Assert.Single((await MaintenancePush([op])).GetProperty("applied").EnumerateArray()).GetProperty("replayed").GetBoolean());
        Assert.Empty(await FixturesAt(pole));
        await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        Assert.Single(await FixturesAt(pole));
        Assert.Single(await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().Where(a => a.EntityId == id && a.Action == AuditAction.Completed).ToArrayAsync()));
    }

    [Fact]
    public async Task Fixture_inventory_metadata_round_trips_and_codes_include_retired_fittings()
    {
        var pole = await PlantPole(.2); var other = await PlantPole(.3); var code = "fixture-code";
        object Input(string target, string? lampCode, string? manufacturer) => new { pole_id = target, fixture_type = "led_road_lamp", power_source = "grid",
            lamp_watt = 90, lamp_count = 1, install_date = "2025-01-01", data_source = "simulated", lamp_code = lampCode, lamp_model = "M1", manufacturer };
        var created = await clients["manager"].PostAsJsonAsync("/api/v1/assets/fixtures", Input(pole, code, "Maker"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var fixture = (await FixturesAt(pole)).Single();
        var id = await FixtureRepair(pole);
        // The other pole shares the planted road, so the order lists it too.
        var row = (await PolesOf(id)).GetProperty("items").EnumerateArray().Single(p => p.GetProperty("pole_id").GetString() == pole);
        Assert.Equal(fixture.FixtureId, row.GetProperty("fixture_id").GetString()); Assert.Equal("Maker", row.GetProperty("manufacturer").GetString());
        Assert.Equal(code, row.GetProperty("lamp_code").GetString());
        Assert.Equal("M1", row.GetProperty("lamp_model").GetString()); Assert.Equal(JsonValueKind.Null, row.GetProperty("warranty_expiry").ValueKind);
        var inventory = await clients["manager"].GetFromJsonAsync<JsonElement>($"/api/v1/assets/poles/{pole}");
        Assert.Contains("Maker", inventory.GetRawText());
        var duplicate = await clients["manager"].PostAsJsonAsync("/api/v1/assets/fixtures", Input(other, code, null));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode); FixturePoleError(await duplicate.Content.ReadFromJsonAsync<JsonElement>(), other);
        Assert.Equal(HttpStatusCode.Created, (await clients["manager"].PostAsJsonAsync("/api/v1/assets/fixtures", Input(other, "other-code", "Other"))).StatusCode);
        var second = (await FixturesAt(other)).Single();
        var update = await clients["manager"].PutAsJsonAsync($"/api/v1/assets/fixtures/{second.FixtureId}", Input(other, code, "Other"));
        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode); FixturePoleError(await update.Content.ReadFromJsonAsync<JsonElement>(), other);
        Assert.Equal(HttpStatusCode.NoContent, (await clients["manager"].PutAsJsonAsync($"/api/v1/assets/fixtures/{fixture.FixtureId}", Input(pole, code, "Corrected"))).StatusCode);
        Assert.Equal("Corrected", (await FixturesAt(pole)).Single().Manufacturer);
        Assert.Equal(HttpStatusCode.NoContent, (await clients["manager"].PutAsJsonAsync($"/api/v1/assets/fixtures/{fixture.FixtureId}/removal", new { removed_date = FixtureToday })).StatusCode);
        var report = FixtureReportBody(pole, "installed_new"); report["lamp_code"] = code;
        FixturePoleError(await CompleteFixtures(id, [report], 409, "LAMP_CODE_TAKEN"), pole);
        // An older form omits the three text fields: they are kept. Explicit null clears; a fixture may keep its own code.
        var older = new { fixture_type = "led_road_lamp", power_source = "grid", lamp_watt = 90, lamp_count = 1, install_date = "2025-01-01" };
        Assert.Equal(HttpStatusCode.NoContent, (await clients["manager"].PutAsJsonAsync($"/api/v1/assets/fixtures/{second.FixtureId}", older)).StatusCode);
        var kept = (await FixturesAt(other)).Single();
        Assert.Equal(("Other", "M1", "other-code"), (kept.Manufacturer, kept.LampModel, kept.LampCode));
        var clear = new { fixture_type = "led_road_lamp", power_source = "grid", lamp_watt = 90, lamp_count = 1, install_date = "2025-01-01",
            lamp_code = "other-code", manufacturer = (string?)null };
        Assert.Equal(HttpStatusCode.NoContent, (await clients["manager"].PutAsJsonAsync($"/api/v1/assets/fixtures/{second.FixtureId}", clear)).StatusCode);
        kept = (await FixturesAt(other)).Single();
        Assert.Equal(((string?)null, "M1", "other-code"), (kept.Manufacturer, kept.LampModel, kept.LampCode));
    }

    [Theory]
    [InlineData("required", "FIXTURE_CHANGES_REQUIRED")]
    [InlineData("replaced", "FIXTURE_NOT_IN_SERVICE")]
    [InlineData("installed_new", "FIXTURE_ALREADY_IN_SERVICE")]
    [InlineData("label", "FIXTURE_LABEL_REQUIRED")]
    [InlineData("code", "LAMP_CODE_TAKEN")]
    public async Task Fixture_verify_rechecks_completion_requirements_and_writes_nothing_on_error(string scenario, string code)
    {
        var pole = await PlantPole(.2, lamp: scenario == "installed_new", status: FixtureStatus.Out);
        var id = await FixtureRepair(pole);
        var action = scenario is "label" or "code" ? "installed_new" : "repaired_in_place";
        var report = FixtureReportBody(pole, action);
        if (scenario == "code") report["lamp_code"] = "reserved-after-completion";
        await CompleteFixtures(id, [report]);
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var row = await db.Set<WorkOrderFixtureChange>().IgnoreQueryFilters().SingleAsync(r => r.WorkOrderId == id);
            if (scenario == "required") db.Remove(row);
            else if (scenario == "label") row.LabelPhotoMissingReason = null;
            else if (scenario is "replaced" or "installed_new")
            {
                row.Action = scenario == "replaced" ? FixtureChangeAction.Replaced : FixtureChangeAction.InstalledNew;
                row.ReplacedOn = FixtureToday; row.LampWatt = 90; row.LampCount = 1; row.LabelPhotoMissingReason = "No readable label";
            }
            else
            {
                var other = await PlantPole(.3, lamp: true);
                var fixture = await db.Set<Fixture>().IgnoreQueryFilters().SingleAsync(f => f.PoleId == other);
                fixture.LampCode = "reserved-after-completion";
            }
            await db.SaveChangesAsync(); return 0;
        });
        FixturePoleError(await Send("manager", "POST", $"/{id}/verify", new { }, 409, code), pole);
        Assert.Equal(scenario == "installed_new" ? 1 : 0, (await FixturesAt(pole)).Length);
        var detail = await Send("manager", "GET", $"/{id}", null, 200);
        Assert.Equal("done", detail.GetProperty("wo_status").GetString());
        Assert.Equal("in_progress", detail.GetProperty("faults")[0].GetProperty("fault_status").GetString());
        Assert.Equal(FixtureStatus.Out, (await RepairPoleStatus(pole)).FixtureStatus);
    }

    [Fact]
    public async Task Fixture_mixed_repairs_close_only_fixed_poles_and_release_every_link()
    {
        var fixedPole = await PlantPole(.2, status: FixtureStatus.Out);
        var notFixed = await PlantPole(.3, status: FixtureStatus.Dim);
        var id = await FixtureRepair(fixedPole, notFixed);
        await CompleteFixtures(id, [FixtureReportBody(fixedPole, "installed_new"), FixtureReportBody(notFixed, "not_fixed")]);
        await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        Assert.Equal(FixtureStatus.Normal, (await RepairPoleStatus(fixedPole)).FixtureStatus);
        Assert.Equal(FixtureStatus.Dim, (await RepairPoleStatus(notFixed)).FixtureStatus);
        Assert.DoesNotContain(notFixed, (await RepairStatusAudit(id)).GetRawText());
        var faults = await Db(db => db.Set<Fault>().IgnoreQueryFilters().Where(f => f.PoleId == fixedPole || f.PoleId == notFixed).ToArrayAsync());
        Assert.Equal(FaultStatus.Verified, faults.Single(f => f.PoleId == fixedPole).FaultStatus);
        Assert.Equal(FaultStatus.InProgress, faults.Single(f => f.PoleId == notFixed).FaultStatus);
        Assert.All(await Db(db => db.Set<WorkOrderFault>().IgnoreQueryFilters().Where(l => l.WorkOrderId == id).ToArrayAsync()), l => Assert.NotNull(l.ReleasedAt));
    }

    [Fact]
    public async Task Fixture_replacement_date_survives_return_and_month_end_warranty_uses_calendar_months()
    {
        var pole = await PlantPole(.2, lamp: true); var id = await FixtureRepair(pole);
        var date = new DateOnly(2026, 1, 31);
        await Db(async db => { using var system = db.EnterUnscopedSystemWriteBackdoor();
            var wo = await db.Set<WorkOrder>().IgnoreQueryFilters().SingleAsync(w => w.WorkOrderId == id);
            wo.AssignedAt = date.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            await db.SaveChangesAsync(); return 0; });
        var report = FixtureReportBody(pole, "replaced", 1); report["replaced_on"] = date.ToString("yyyy-MM-dd");
        await CompleteFixtures(id, [report]); await Send("manager", "POST", $"/{id}/return", new { note = "Check the label once more" }, 200);
        await CompleteFixtures(id, [report]);
        var verified = await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        Assert.Equal("2026-01-31", verified.GetProperty("fixture_changes")[0].GetProperty("replaced_on").GetString());
        var fixtures = await FixturesAt(pole);
        Assert.Equal(date, fixtures.Single(f => f.RemovedDate is not null).RemovedDate);
        Assert.Equal(new DateOnly(2026, 2, 28), fixtures.Single(f => f.RemovedDate is null).WarrantyExpiry);
    }

    [Fact]
    public async Task Fixture_changes_reject_duplicate_codes_in_a_submission_but_allow_them_in_another_commune()
    {
        var first = await PlantPole(.2); var second = await PlantPole(.3); var id = await FixtureRepair(first, second);
        var a = FixtureReportBody(first, "installed_new"); a["lamp_code"] = "local-code";
        var b = FixtureReportBody(second, "installed_new"); b["lamp_code"] = "local-code";
        var duplicate = await CompleteFixtures(id, [a, b], 409, "LAMP_CODE_TAKEN");
        Assert.Equal(new[] { first, second }.Order(), duplicate.GetProperty("error").GetProperty("details").GetProperty("pole_ids").EnumerateArray().Select(p => p.GetString()).Order());
        var outside = await PlantPole(.4, commune: foreign, road: foreignSegment, lamp: true);
        await Db(async db => { using var system = db.EnterUnscopedSystemWriteBackdoor();
            var fixture = await db.Set<Fixture>().IgnoreQueryFilters().SingleAsync(f => f.PoleId == outside);
            fixture.LampCode = "local-code"; await db.SaveChangesAsync(); return 0; });
        b["lamp_code"] = "second-code";
        await CompleteFixtures(id, [a, b]); await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        Assert.Equal("local-code", (await FixturesAt(first)).Single().LampCode);
    }

    [Fact]
    public async Task Fixture_changes_do_not_leak_through_another_engineer_or_commune()
    {
        var pole = await PlantPole(.2); var id = await FixtureRepair(pole);
        var outside = await PlantPole(.3, commune: foreign, road: foreignSegment);
        FixturePoleError(await CompleteFixtures(id, [FixtureReportBody(outside, "repaired_in_place")], 400, "VALIDATION_FAILED"), outside);
        await CompleteFixtures(id, [FixtureReportBody(pole, "repaired_in_place")]);
        await Send("b", "GET", $"/{id}", null, 404, "WORK_ORDER_NOT_FOUND");
        await Send("b", "POST", $"/{id}/complete", new { report_note = "A different engineer's report", fixture_changes = new[] { FixtureReportBody(pole, "not_fixed") } }, 404, "WORK_ORDER_NOT_FOUND");
        var foreignId = await Plant(WorkOrderStatus.InProgress, commune: foreign);
        await Send("manager", "GET", $"/{foreignId}", null, 404, "WORK_ORDER_NOT_FOUND");
    }

    [Fact]
    public async Task Fixture_change_schema_has_same_commune_restrict_foreign_keys_and_full_commune_index()
    {
        await Db(async db =>
        {
            var fks = await db.Database.SqlQueryRaw<string>("""
                SELECT conname::text AS "Value" FROM pg_constraint
                WHERE conrelid = 'work_order_fixture_change'::regclass AND contype = 'f' AND confdeltype = 'r'
                """).ToArrayAsync();
            Assert.Equal(6, fks.Length);
            Assert.Contains("fk_wo_fixture_change_pole_same_commune", fks);
            var indices = await db.Database.SqlQueryRaw<string>("""
                SELECT indexname::text AS "Value" FROM pg_indexes WHERE tablename = 'work_order_fixture_change'
                """).ToArrayAsync();
            Assert.Contains("ix_work_order_fixture_change_commune_id", indices);
            return 0;
        });
        var pole = await PlantPole(.2); var id = await FixtureRepair(pole);
        await CompleteFixtures(id, [FixtureReportBody(pole, "repaired_in_place")]);
        await Db(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
                UPDATE work_order_fixture_change SET commune_id = {foreign} WHERE work_order_id = {id}
                """));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
            await transaction.RollbackAsync(); return 0;
        });
    }

    [Theory]
    [InlineData("pole")]
    [InlineData("fixture")]
    public async Task Fixture_verify_locks_the_pole_and_in_service_fixture_even_for_an_in_place_repair(string table)
    {
        var pole = await PlantPole(.2, lamp: true); var id = await FixtureRepair(pole);
        await CompleteFixtures(id, [FixtureReportBody(pole, "repaired_in_place")]);
        var fixture = (await FixturesAt(pole)).Single().FixtureId;
        await Db(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            if (table == "pole") await db.Database.ExecuteSqlAsync($"SELECT 1 FROM pole WHERE pole_id = {pole} FOR NO KEY UPDATE");
            else await db.Database.ExecuteSqlAsync($"SELECT 1 FROM fixture WHERE fixture_id = {fixture} FOR NO KEY UPDATE");
            // NO KEY UPDATE is compatible with FK KEY SHARE, so a missing explicit lock cannot pass by accident.
            var pending = Send("manager", "POST", $"/{id}/verify", new { }, 200);
            try
            {
                await Task.Delay(250);
                Assert.False(pending.IsCompleted, "Verification did not wait for the inventory row lock.");
            }
            finally { await transaction.RollbackAsync(); }
            await pending.WaitAsync(TimeSpan.FromSeconds(15)); return 0;
        });
    }

    [Fact]
    public async Task Fixture_replacement_cannot_retire_a_fixture_before_its_recorded_installation()
    {
        var pole = await PlantPole(.2, lamp: true); var id = await FixtureRepair(pole);
        await Db(async db => { using var system = db.EnterUnscopedSystemWriteBackdoor();
            var fixture = await db.Set<Fixture>().IgnoreQueryFilters().SingleAsync(f => f.PoleId == pole);
            fixture.InstallDate = FixtureToday.AddDays(1); await db.SaveChangesAsync(); return 0; });
        FixturePoleError(await CompleteFixtures(id, [FixtureReportBody(pole, "replaced")], 400, "VALIDATION_FAILED"), pole);
        Assert.Null((await FixturesAt(pole)).Single().RemovedDate);
    }

    [Fact]
    public async Task Fixture_declared_poles_return_to_normal_at_verify_dated_at_completion()
    {
        // RFC-11: a declared pole with no lamp fault on the order also returns to normal; an undeclared one does not.
        var faulted = await PlantPole(.2, lamp: true, status: FixtureStatus.Out);
        var road = await PlantPole(.3, lamp: true, status: FixtureStatus.Dim);
        var untouched = await PlantPole(.4, status: FixtureStatus.Dim);
        var id = await FixtureRepair(faulted);
        var completed = await CompleteFixtures(id, [FixtureReportBody(faulted, "repaired_in_place"), FixtureReportBody(road, "repaired_in_place")]);
        var completedAt = completed.GetProperty("completed_at").GetDateTime();
        await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        foreach (var pole in new[] { faulted, road })
        {
            var current = await RepairPoleStatus(pole);
            Assert.Equal(FixtureStatus.Normal, current.FixtureStatus);
            Assert.Equal(completedAt, current.LastSeenAt); // RS-3 kept: dated at completion, not at verify.
            var detail = await clients["manager"].GetFromJsonAsync<JsonElement>($"/api/v1/map/poles/{pole}");
            var classification = detail.GetProperty("current_status");
            Assert.Equal("repair", classification.GetProperty("source_channel").GetString());
            Assert.Equal(id, classification.GetProperty("work_order_id").GetString());
            Assert.Equal(completedAt, classification.GetProperty("determined_at").GetDateTime());
        }
        Assert.Equal(FixtureStatus.Dim, (await RepairPoleStatus(untouched)).FixtureStatus);
    }

    [Fact]
    public async Task A_later_photo_preserves_repair_provenance_only_while_it_keeps_the_classification()
    {
        var pole = await PlantPole(.2, lamp: true, status: FixtureStatus.Out);
        var repair = await FixtureRepair(pole);
        var completed = await CompleteFixtures(repair, [FixtureReportBody(pole, "repaired_in_place")]);
        var completedAt = completed.GetProperty("completed_at").GetDateTime();
        await Send("manager", "POST", $"/{repair}/verify", new { }, 200);
        var photoOrder = await Plant(WorkOrderStatus.InProgress);

        poleHints.Result = new("on", .91, "model-v1", "artifact-v1");
        var onTime = completedAt.AddSeconds(1);
        var on = await NewPolePhoto(photoOrder, pole, onTime.ToString("O"));
        Assert.Equal("classification_preserved", (await PoleDecision(photoOrder, on)).GetProperty("status_reason").GetString());

        async Task<JsonElement> Status(string who)
        {
            var detail = await clients[who].GetFromJsonAsync<JsonElement>($"/api/v1/map/poles/{pole}");
            return detail.GetProperty("current_status");
        }

        var kept = await Status("a");
        Assert.Equal("repair", kept.GetProperty("source_channel").GetString());
        Assert.Equal(repair, kept.GetProperty("work_order_id").GetString());
        Assert.Equal(onTime, kept.GetProperty("determined_at").GetDateTime());
        var visibleToOtherEngineer = await Status("b");
        Assert.Equal("repair", visibleToOtherEngineer.GetProperty("source_channel").GetString());
        Assert.Equal(JsonValueKind.Null, visibleToOtherEngineer.GetProperty("work_order_id").ValueKind);

        // An old API can publish after migration, before the new API is serving. It updates the status
        // and its clock without writing the provenance columns added by the migration.
        var legacyTime = onTime.AddSeconds(1);
        await Db(db => db.Database.ExecuteSqlAsync($"""
            UPDATE pole_current_status
            SET last_evaluated_at = {legacyTime}, last_seen_at = {legacyTime}, updated_at = updated_at + interval '1 millisecond'
            WHERE pole_id = {pole}
            """));
        var legacy = await Status("manager");
        Assert.Equal(JsonValueKind.Null, legacy.GetProperty("source_channel").ValueKind);
        Assert.Equal(JsonValueKind.Null, legacy.GetProperty("work_order_id").ValueKind);
        var laterOn = await NewPolePhoto(photoOrder, pole, legacyTime.AddSeconds(1).ToString("O"));
        Assert.Equal("classification_preserved", (await PoleDecision(photoOrder, laterOn)).GetProperty("status_reason").GetString());
        Assert.Equal(JsonValueKind.Null, (await Status("manager")).GetProperty("source_channel").ValueKind);

        poleHints.Result = new("off", .91, "model-v1", "artifact-v1");
        var off = await NewPolePhoto(photoOrder, pole, legacyTime.AddSeconds(2).ToString("O"));
        Assert.True((await PoleDecision(photoOrder, off)).GetProperty("status_applied").GetBoolean());
        var replaced = await Status("manager");
        Assert.Equal("out", replaced.GetProperty("fixture_status").GetString());
        Assert.Equal("cv", replaced.GetProperty("source_channel").GetString());
        Assert.Equal(JsonValueKind.Null, replaced.GetProperty("work_order_id").ValueKind);
    }

    [Fact]
    public async Task Fixture_complete_needs_an_after_photo_of_every_pole_reported_as_worked_on()
    {
        var shown = await PlantPole(.2, lamp: true); var missing = await PlantPole(.3, lamp: true);
        var id = await StartedRepair(shown, missing);
        await PlantAfterPhoto(id, [shown, null]);
        var fixedBoth = new object[] { FixtureReportBody(shown, "repaired_in_place"), FixtureReportBody(missing, "repaired_in_place") };
        FixturePoleError(await CompleteFixtures(id, fixedBoth, 409, "AFTER_EVIDENCE_REQUIRED"), missing);
        Assert.Equal(0, await Db(db => db.Set<WorkOrderFixtureChange>().IgnoreQueryFilters().CountAsync(x => x.WorkOrderId == id)));
        // Nothing was done on a pole declared not_fixed, so it owes no photo.
        await CompleteFixtures(id, [FixtureReportBody(shown, "repaired_in_place"), FixtureReportBody(missing, "not_fixed")]);
    }

    [Fact]
    public async Task Gis_repair_photos_appear_only_after_verification_and_only_on_the_repaired_pole()
    {
        var repaired = await PlantPole(.2, lamp: true);
        var notFixed = await PlantPole(.3, lamp: true);
        var id = await StartedRepair(repaired, notFixed);
        var upload = await Upload("a", id, "after", poleId: repaired);
        Assert.Equal(201, upload.Status);
        await PlantAfterPhoto(id, [null, notFixed]);
        await CompleteFixtures(id, [FixtureReportBody(repaired, "repaired_in_place"), FixtureReportBody(notFixed, "not_fixed")]);

        async Task<JsonElement> MapPhotos(HttpClient client, string pole)
        {
            var response = await client.GetAsync($"/api/v1/map/poles/{pole}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repair_photos");
        }

        using var manager = await PhotoClient("manager");
        Assert.Empty((await MapPhotos(manager, repaired)).EnumerateArray());
        await Send("manager", "POST", $"/{id}/verify", new { }, 200);

        var photo = Assert.Single((await MapPhotos(manager, repaired)).EnumerateArray());
        Assert.Equal(id, photo.GetProperty("work_order_id").GetString());
        Assert.Equal(upload.Body.GetProperty("evidence_id").GetString(), photo.GetProperty("evidence_id").GetString());
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(photo.GetProperty("thumbnail_url").GetString())).StatusCode);
        Assert.Empty((await MapPhotos(manager, notFixed)).EnumerateArray());
    }

    [Fact]
    public async Task Fixture_reports_stay_optional_for_the_old_app_until_required_by_configuration()
    {
        // RFC-12: with WorkOrders:RequireFixtureChanges off, an order with no report runs as before at complete and verify.
        await using var legacy = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton(new FixtureChangePolicy(false)))));
        async Task<HttpClient> Client(string who)
        {
            var client = legacy.CreateClient();
            var token = await (await client.PostLoginAsync(users[who].Username, factory.AccountPassword)).ReadTokensAsync();
            client.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
            return client;
        }
        using var engineer = await Client("a"); using var manager = await Client("manager");
        var pole = await PlantPole(.2, lamp: true, status: FixtureStatus.Out);
        // The old app sends no pole with its photo; one order-level `after` photo still completes (RFC-14 follows RFC-12).
        var id = await StartedRepair(pole);
        await PlantAfterPhoto(id, [null]);
        var complete = await engineer.PostAsJsonAsync($"{Route}/{id}/complete", new { report_note = "Fixed with the old app build" });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync($"{Route}/{id}/verify", new { })).StatusCode);
        Assert.Equal(0, await Db(db => db.Set<WorkOrderFixtureChange>().IgnoreQueryFilters().CountAsync(x => x.WorkOrderId == id)));
        Assert.Equal(FixtureStatus.Normal, (await RepairPoleStatus(pole)).FixtureStatus);
        Assert.Single(await FixturesAt(pole));
        var map = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/map/poles/{pole}");
        var legacyPhoto = Assert.Single(map.GetProperty("repair_photos").EnumerateArray());
        Assert.Equal(id, legacyPhoto.GetProperty("work_order_id").GetString());

        // A report that IS sent is checked in full even while the setting is off.
        var other = await PlantPole(.3, lamp: true); var second = await PlantPole(.4);
        var next = await FixtureRepair(other, second);
        var partial = await engineer.PostAsJsonAsync($"{Route}/{next}/complete", new { report_note = "Sent from the new app build",
            fixture_changes = new[] { FixtureReportBody(other, "repaired_in_place") } });
        Assert.Equal(HttpStatusCode.Conflict, partial.StatusCode);
        var body = await partial.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("FIXTURE_CHANGES_REQUIRED", body.GetProperty("error").GetProperty("code").GetString());
        FixturePoleError(body, second);
        var unlabeled = await engineer.PostAsJsonAsync($"{Route}/{next}/complete", new { report_note = "Sent from the new app build",
            fixture_changes = new object[] { FixtureReportBody(other, "repaired_in_place"), FixtureReportBody(second, "installed_new", reason: false) } });
        Assert.Equal(HttpStatusCode.Conflict, unlabeled.StatusCode);
        Assert.Equal("FIXTURE_LABEL_REQUIRED", (await unlabeled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());
    }
}
