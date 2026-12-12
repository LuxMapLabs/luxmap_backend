using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace LuxMap.Api.Tests;

// Uses WorkOrderTests' isolated accounts/communes, audit assertions, photo store and FK-safe teardown.
public partial class WorkOrderTests
{
    private Task<(string Cabinet, string Node)> MaintenanceAssets(string? commune = null, DateOnly? installedOn = null) => Db(async db =>
    {
        using var system = db.EnterUnscopedSystemWriteBackdoor();
        var cabinet = new ElectricalCabinet { CommuneId = commune ?? home, CabinetName = "Maintenance cabinet",
            DataSource = DataSource.Field, Geom = new Point(108.005, 16.005) { SRID = 4326 }, MaintenanceIntervalMonths = 1, InstallDate = installedOn };
        db.Add(cabinet); await db.SaveChangesAsync();
        var node = new IotNode { CommuneId = cabinet.CommuneId, CabinetId = cabinet.CabinetId,
            DataSource = DataSource.Simulated, MaintenanceIntervalMonths = 2, InstallDate = installedOn };
        db.Add(node); await db.SaveChangesAsync();
        return (cabinet.CabinetId, node.NodeId);
    });

    private static object MaintenanceTarget(string kind, string id) => new { asset_kind = kind, asset_id = id };
    private async Task<string> MaintenanceOrder(object[] targets, string? assigned = "a", DateOnly? scheduled = null)
    {
        var order = await Send("manager", "POST", "", new { task_kind = "maintenance", title = "Maintain cabinet and node",
            asset_targets = targets, assigned_to = assigned is null ? null : users[assigned].UserId, scheduled_date = scheduled }, 201);
        return order.GetProperty("work_order_id").GetString()!;
    }

    [Fact]
    public async Task Maintenance_first_done_writes_every_target_in_one_audit_and_recompletion_preserves_the_facts()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var targets = new[] { MaintenanceTarget("iot_node", node), MaintenanceTarget("cabinet", cabinet) };
        var id = await MaintenanceOrder(targets);
        var initial = await Send("a", "GET", "/" + id, null, 200);
        Assert.Equal(id, initial.GetProperty("case_id").GetString());
        foreach (var field in new[] { "fault_ids", "pole_ids", "segment_ids", "pole_locations", "maintenance_ids" }) Assert.Empty(initial.GetProperty(field).EnumerateArray());
        foreach (var field in new[] { "segment_id", "cluster_id", "priority_score", "parent_work_order_id" }) Assert.Equal(JsonValueKind.Null, initial.GetProperty(field).ValueKind);
        Assert.Equal(new[] { node, cabinet }, initial.GetProperty("asset_targets").EnumerateArray().Select(t => t.GetProperty("asset_id").GetString()));
        await Send("a", "POST", "/" + id + "/start", new { }, 200);
        const string note = "Cleaned and checked both assets";
        var complete = await Send("a", "POST", "/" + id + "/complete", new { report_note = note }, 200);
        var firstIds = Strings(complete, "maintenance_ids"); Assert.Equal(2, firstIds.Length);
        var rows = await Db(db => db.Set<AssetMaintenance>().IgnoreQueryFilters().Where(m => m.WorkOrderId == id).ToListAsync());
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => { Assert.Equal(users["a"].UserId, r.PerformedBy); Assert.Equal(note, r.Note); Assert.Null(r.ClientOpId); Assert.Equal(complete.GetProperty("completed_at").GetDateTime(), r.PerformedAt); });
        Assert.Equal(DataSource.Field, rows.Single(r => r.CabinetId == cabinet).DataSource);
        Assert.Equal(DataSource.Simulated, rows.Single(r => r.NodeId == node).DataSource);
        var audits = await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().Where(a => a.EntityId == id && a.Action == AuditAction.Completed).ToListAsync());
        var audit = Assert.Single(audits); Assert.Contains(firstIds[0], audit.AfterState!); Assert.Contains(firstIds[1], audit.AfterState!);
        Assert.Equal(0, await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(a => firstIds.Contains(a.EntityId))));
        await Send("manager", "POST", "/" + id + "/return", new { note = "Clarify the report" }, 200);
        await Db(async db => { using var seed = db.EnterUnscopedSystemWriteBackdoor(); var n = await db.Set<IotNode>().IgnoreQueryFilters().SingleAsync(n => n.NodeId == node); n.DataSource = DataSource.CalibrationRig; await db.SaveChangesAsync(); return 0; });
        var corrected = await Send("a", "POST", "/" + id + "/complete", new { report_note = "Corrected report after manager review", materials_used = "Cloth" }, 200);
        Assert.Equal(firstIds, Strings(corrected, "maintenance_ids"));
        var unchanged = await Db(db => db.Set<AssetMaintenance>().IgnoreQueryFilters().Where(m => m.WorkOrderId == id).OrderBy(m => m.MaintenanceId.Length).ThenBy(m => m.MaintenanceId).ToListAsync());
        Assert.All(unchanged, r => { Assert.Equal(note, r.Note); Assert.Equal(rows.Single(x => x.MaintenanceId == r.MaintenanceId).PerformedAt, r.PerformedAt); });
        Assert.Equal(DataSource.Simulated, unchanged.Single(r => r.NodeId == node).DataSource);
        await Send("manager", "POST", "/" + id + "/verify", new { }, 200);
        Assert.All(await Db(db => db.Set<WorkOrderAssetTarget>().IgnoreQueryFilters().Where(t => t.WorkOrderId == id).ToListAsync()), t => Assert.NotNull(t.ReleasedAt));
        await Send("manager", "POST", "/" + id + "/follow-up", new { task_kind = "maintenance" }, 409, "INVALID_STATE_TRANSITION");
        await MaintenanceOrder(targets); // A new visit is a new WO.
        Assert.Equal(0, await Db(db => db.Set<Fixture>().IgnoreQueryFilters().CountAsync(f => f.CommuneId == home)));
    }

    [Fact]
    public async Task Maintenance_shape_validation_rejects_nonassets_duplicates_foreign_targets_and_immutable_edits()
    {
        var (cabinet, node) = await MaintenanceAssets(); var outside = await MaintenanceAssets(foreign);
        foreach (var targets in new object[][] {
            [], [MaintenanceTarget("pole", "POLE-0001")], [MaintenanceTarget("fixture", "FIX-0001")],
            [MaintenanceTarget("cabinet", "POLE-0001")], [MaintenanceTarget("iot_node", "FIX-0001")],
            [MaintenanceTarget("cabinet", " ")], [new { asset_id = cabinet }],
            [MaintenanceTarget("cabinet", cabinet), MaintenanceTarget("cabinet", cabinet)],
            Enumerable.Range(0, 201).Select(i => MaintenanceTarget("cabinet", cabinet)).ToArray(),
        }) await Send("manager", "POST", "", new { task_kind = "maintenance", title = "Invalid", asset_targets = targets }, 400, "VALIDATION_FAILED");
        foreach (var key in new[] { "fault_ids", "segment_id", "segment_ids", "pole_ids", "commune_id", "cluster_id", "priority_score", "wo_status", "work_order_id" })
        {
            var body = new Dictionary<string, object?> { ["task_kind"] = "maintenance", ["title"] = "Forbidden key", ["asset_targets"] = new[] { MaintenanceTarget("cabinet", cabinet) }, [key] = null };
            await Send("manager", "POST", "", body, 400);
        }
        await Send("manager", "POST", "", new { task_kind = "inspection", title = "Wrong targets", segment_id = segment, asset_targets = (object?)null }, 400, "VALIDATION_FAILED");
        await Send("manager", "POST", "", new { task_kind = "maintenance", title = "Foreign", asset_targets = new[] { MaintenanceTarget("cabinet", outside.Cabinet) } }, 404, "ASSET_NOT_FOUND");
        var id = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet)], assigned: null);
        await Send("manager", "PATCH", "/" + id, new { asset_targets = new[] { MaintenanceTarget("iot_node", node) } }, 400, "VALIDATION_FAILED");
        await Send("manager", "PATCH", "/" + id, new { asset_targets = (object?)null }, 400, "VALIDATION_FAILED");
        await Send("manager", "PUT", "/" + id + "/assignee", new { assigned_to = users["a"].UserId }, 200);
        await Send("b", "POST", "/" + id + "/start", new { }, 404, "WORK_ORDER_NOT_FOUND");
        await Send("a", "POST", "/" + id + "/start", new { }, 200);
        foreach (var field in new[] { "fault_outcomes", "pole_locations" })
            await Send("a", "POST", "/" + id + "/complete", new Dictionary<string, object?> { ["report_note"] = "Done maintaining assets", [field] = Array.Empty<object>() }, 400, "VALIDATION_FAILED");
        await Send("a", "POST", "/" + id + "/complete", new { report_note = new string('x', 2001) }, 400, "VALIDATION_FAILED");
    }

    [Theory]
    [InlineData("manager", 200)] [InlineData("superior", 200)] [InlineData("admin", 200)] [InlineData("a", 200)] [InlineData("b", 404)]
    public async Task Maintenance_target_reads_follow_the_parent_and_keep_order_and_pagination(string who, int expected)
    {
        var (cabinet, node) = await MaintenanceAssets();
        var id = await MaintenanceOrder([MaintenanceTarget("iot_node", node), MaintenanceTarget("cabinet", cabinet)]);
        var page = await Send(who, "GET", $"/{id}/assets?page_size=1", null, expected);
        if (expected != 200) return;
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        var first = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(node, first.GetProperty("asset_id").GetString()); Assert.Equal(0, first.GetProperty("position").GetInt32());
        Assert.Equal("simulated", first.GetProperty("data_source").GetString()); Assert.Equal(cabinet, first.GetProperty("cabinet_id").GetString());
        Assert.False(first.TryGetProperty("credential_hash", out _));
        page = await Send(who, "GET", $"/{id}/assets?page_size=1&page=2", null, 200);
        Assert.Equal(cabinet, Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("asset_id").GetString());
        var poles = await Send(who, "GET", $"/{id}/poles", null, 200); Assert.Empty(poles.GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData("a")] [InlineData("b")] [InlineData("superior")] [InlineData("admin")]
    public async Task Maintenance_create_remains_manager_only(string who)
    {
        var (cabinet, _) = await MaintenanceAssets();
        await Send(who, "POST", "", new { task_kind = "maintenance", title = "Role probe", asset_targets = new[] { MaintenanceTarget("cabinet", cabinet) } }, 403, "ROLE_FORBIDDEN");
    }

    [Fact]
    public async Task Maintenance_reschedule_and_reassignment_reset_cancellation_without_releasing_targets()
    {
        var (cabinet, _) = await MaintenanceAssets();
        var id = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet)]);
        await Send("a", "POST", "/" + id + "/request-cancellation", new { reason = "Unavailable tonight" }, 200);
        await Send("manager", "POST", "/" + id + "/reject-cancellation", new { reject_reason = "Please attend" }, 200);
        var rescheduled = await Send("manager", "PATCH", "/" + id,
            new { scheduled_date = "2026-12-20", due_date = "2026-12-21" }, 200);
        Assert.Equal("none", rescheduled.GetProperty("cancellation_request_status").GetString());
        await Send("a", "POST", "/" + id + "/request-cancellation", new { reason = "Still unavailable" }, 200);
        var reassigned = await Send("manager", "PUT", "/" + id + "/assignee", new { assigned_to = users["b"].UserId }, 200);
        Assert.Equal("none", reassigned.GetProperty("cancellation_request_status").GetString());
        Assert.Equal(JsonValueKind.Null, reassigned.GetProperty("started_at").ValueKind);
        await Send("a", "GET", "/" + id + "/assets", null, 404, "WORK_ORDER_NOT_FOUND");
        await Send("b", "POST", "/" + id + "/complete", new { report_note = "Cannot finish before starting" }, 409, "INVALID_STATE_TRANSITION");
        await Send("b", "POST", "/" + id + "/start", new { }, 200);
        foreach (var who in new[] { "manager", "admin", "superior" })
            await Send(who, "POST", "/" + id + "/complete", new { report_note = "Only the assigned engineer completes" }, 403, "ROLE_FORBIDDEN");
        await Send("b", "POST", "/" + id + "/complete", new { report_note = "Maintenance visit after reassignment" }, 200);
        await Send("b", "POST", "/" + id + "/verify", new { }, 403, "ROLE_FORBIDDEN");
        await Send("manager", "POST", "/" + id + "/cancel", new { note = "Cannot cancel done work" }, 409, "INVALID_STATE_TRANSITION");
        var target = Assert.Single(await Db(db => db.Set<WorkOrderAssetTarget>().IgnoreQueryFilters().Where(t => t.WorkOrderId == id).ToListAsync()));
        Assert.Null(target.ReleasedAt);
        await Send("manager", "POST", "/" + id + "/verify", new { }, 200);
        var closed = await Send("manager", "GET", "/" + id, null, 200);
        Assert.Empty(closed.GetProperty("allowed_actions").EnumerateArray());
        Assert.Empty(closed.GetProperty("faults").EnumerateArray());
        Assert.Single(closed.GetProperty("maintenance_ids").EnumerateArray());
    }

    [Theory]
    [InlineData("manager", "/api/v1/assets/iot-nodes/")]
    [InlineData("admin", "/api/v1/iot/nodes/")]
    public async Task Maintenance_cancel_before_first_done_releases_node_deletion_without_creating_history(string who, string route)
    {
        var (_, node) = await MaintenanceAssets();
        var id = await MaintenanceOrder([MaintenanceTarget("iot_node", node)], assigned: null);
        await Send("manager", "POST", "/" + id + "/cancel", new { note = "Visit not required" }, 200);
        Assert.Equal(HttpStatusCode.NoContent, (await clients[who].DeleteAsync(route + node)).StatusCode);
        Assert.Equal(0, await Db(db => db.Set<AssetMaintenance>().IgnoreQueryFilters().CountAsync(m => m.WorkOrderId == id)));
        var page = await Send("manager", "GET", "/" + id + "/assets", null, 200);
        var target = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(node, target.GetProperty("asset_id").GetString());
        Assert.Equal(JsonValueKind.Null, target.GetProperty("last_maintained_at").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, target.GetProperty("deleted_at").ValueKind);
    }

    [Fact]
    public async Task Maintenance_active_uniqueness_spans_done_return_and_assignment_and_releases_on_cancel()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var target = new[] { MaintenanceTarget("iot_node", node) };
        await AssertMaintenanceHolder("iot_node", node, null);
        var id = await MaintenanceOrder(target, assigned: null);
        // Every state that answers 409 reports the same holder on the read side, so the form can lock the row first.
        async Task Busy()
        {
            var conflict = await Send("manager", "POST", "", new { task_kind = "maintenance", title = "Overlap", asset_targets = target }, 409, "ASSET_ALREADY_IN_MAINTENANCE");
            Assert.Equal(id, conflict.GetProperty("error").GetProperty("details").GetProperty("work_order_id").GetString());
            await AssertMaintenanceHolder("iot_node", node, id);
        }
        await Busy();
        var cabinetOrder = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet)]); // Cabinet and its node are separate assets.
        await AssertMaintenanceHolder("cabinet", cabinet, cabinetOrder);
        await Send("manager", "PUT", "/" + id + "/assignee", new { assigned_to = users["a"].UserId }, 200); await Busy();
        await Send("a", "POST", "/" + id + "/start", new { }, 200); await Busy();
        await Send("a", "POST", "/" + id + "/complete", new { report_note = "Checked the controller thoroughly" }, 200); await Busy();
        await Send("manager", "POST", "/" + id + "/return", new { note = "Improve report" }, 200); await Busy();
        await Send("manager", "POST", "/" + id + "/cancel", new { note = "Stop rework" }, 200);
        await AssertMaintenanceHolder("iot_node", node, null);
        await AssertMaintenanceHolder("cabinet", cabinet, cabinetOrder);
        var next = await MaintenanceOrder(target);
        await AssertMaintenanceHolder("iot_node", node, next);
        Assert.Single(await Db(db => db.Set<AssetMaintenance>().IgnoreQueryFilters().Where(m => m.WorkOrderId == id).ToListAsync()));
    }

    /// <summary>active_maintenance_work_order_id on maintenance-due, the asset list and the asset detail.</summary>
    private async Task AssertMaintenanceHolder(string kind, string assetId, string? expected)
    {
        async Task<JsonElement> Read(string url)
        {
            var response = await clients["manager"].GetAsync(url);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {url}: {(int)response.StatusCode} {text}");
            return JsonDocument.Parse(text).RootElement.Clone();
        }
        static string? Holder(JsonElement item) => item.GetProperty("active_maintenance_work_order_id").GetString();
        var due = await Read($"/api/v1/assets/maintenance-due?asset_kind={kind}&asset_id={assetId}&status=unknown,due,overdue,upcoming");
        Assert.Equal(expected, Holder(Assert.Single(due.GetProperty("items").EnumerateArray())));
        var path = kind == "cabinet" ? "/api/v1/assets/cabinets" : "/api/v1/assets/iot-nodes";
        var key = kind == "cabinet" ? "cabinet_id" : "node_id";
        var list = await Read($"{path}?commune_id={home}&page_size=200");
        Assert.Equal(expected, Holder(list.GetProperty("items").EnumerateArray().Single(i => i.GetProperty(key).GetString() == assetId)));
        var detail = await Read($"{path}/{assetId}");
        Assert.Equal(expected, Holder(kind == "cabinet" ? detail.GetProperty("cabinet") : detail));
    }

    [Fact]
    public async Task Maintenance_batch_rollback_keeps_index_and_leaves_no_targets_logs_audits_or_notifications()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var correlation = Guid.NewGuid().ToString();
        object Maintenance(object target) => new { task_kind = "maintenance", title = "Batch rollback", assigned_to = users["a"].UserId, asset_targets = new[] { target } };
        var result = await Send("manager", "POST", "/batch", new { items = new object[] {
            new { task_kind = "inspection", title = "Batch rollback", segment_id = segment },
            Maintenance(MaintenanceTarget("cabinet", cabinet)), Maintenance(MaintenanceTarget("cabinet", cabinet)),
        } }, 409, "ASSET_ALREADY_IN_MAINTENANCE", correlation: correlation);
        Assert.Equal(2, result.GetProperty("error").GetProperty("details").GetProperty("index").GetInt32());
        Assert.Equal(0, await Db(db => db.Set<WorkOrder>().IgnoreQueryFilters().CountAsync(w => w.CommuneId == home)));
        Assert.Equal(0, await Db(db => db.Set<WorkOrderAssetTarget>().IgnoreQueryFilters().CountAsync(t => t.CommuneId == home)));
        Assert.Equal(0, await Db(db => db.Set<LuxMap.Modules.Notifications.Entities.Notification>().IgnoreQueryFilters().CountAsync(n => n.CommuneId == home)));
        var invalid = await Send("manager", "POST", "/batch", new { items = new object[] { Maintenance(MaintenanceTarget("iot_node", node)), Maintenance(MaintenanceTarget("pole", "POLE-invalid")) } }, 400, "VALIDATION_FAILED");
        Assert.Equal(1, invalid.GetProperty("error").GetProperty("details").GetProperty("index").GetInt32());
    }

    [Fact]
    public async Task Maintenance_evidence_rejects_invalid_or_unassigned_targets_before_storage()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var outside = await MaintenanceAssets(foreign);
        var id = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet)]);
        var assigned = await Upload("a", id, "observation", assetKind: "cabinet", assetId: cabinet);
        Assert.Equal((409, "WORK_ORDER_NOT_IN_PROGRESS"), (assigned.Status, Code(assigned.Body)));
        await Send("a", "POST", $"/{id}/start", new { }, 200);
        var inspection = await Plant(WorkOrderStatus.InProgress);
        var writes = 0;
        photos.DuringWrite = () => { writes++; return Task.CompletedTask; };
        try
        {
            foreach (var (kind, asset, pole, field) in new (string?, string?, string?, string)[]
            {
                (null, null, null, "asset_kind"), ("cabinet", null, null, "asset_id"),
                ("cabinet", " ", null, "asset_id"), ("cabinet", node, null, "asset_id"),
                ("cabinet", "CAB-missing", null, "asset_id"), ("pole", cabinet, null, "asset_kind"),
                ("cabinet", cabinet, "", "pole_id"),
            })
            {
                var response = await Upload("a", id, "observation", poleId: pole, assetKind: kind, assetId: asset);
                Assert.Equal((400, "VALIDATION_FAILED"), (response.Status, Code(response.Body)));
                Assert.Equal(field, response.Body.GetProperty("error").GetProperty("details").GetProperty("field").GetString());
            }

            var unrelated = await Upload("a", id, "observation", assetKind: "iot_node", assetId: node);
            var foreignAsset = await Upload("a", id, "observation", assetKind: "cabinet", assetId: outside.Cabinet);
            Assert.Equal((404, "ASSET_NOT_FOUND"), (unrelated.Status, Code(unrelated.Body)));
            Assert.Equal((404, "ASSET_NOT_FOUND"), (foreignAsset.Status, Code(foreignAsset.Body)));

            var hidden = await Upload("b", id, "observation", assetKind: "cabinet", assetId: cabinet);
            Assert.Equal((404, "WORK_ORDER_NOT_FOUND"), (hidden.Status, Code(hidden.Body)));
            var disallowed = await Upload("a", id, "after", assetKind: "cabinet", assetId: cabinet);
            Assert.Equal((400, "EVIDENCE_KIND_NOT_ALLOWED"), (disallowed.Status, Code(disallowed.Body)));
            var nonMaintenance = await Upload("a", inspection, "observation", assetKind: "");
            Assert.Equal((400, "VALIDATION_FAILED"), (nonMaintenance.Status, Code(nonMaintenance.Body)));
        }
        finally { photos.DuringWrite = null; }
        Assert.Equal(0, writes);
        await Send("a", "POST", $"/{id}/complete", new { report_note = "Maintenance visit complete without images" }, 200);
    }

    [Fact]
    public async Task Maintenance_evidence_lists_and_replays_only_the_exact_asset_and_keeps_legacy_photos()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var id = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet), MaintenanceTarget("iot_node", node)]);
        await Send("a", "POST", $"/{id}/start", new { }, 200);
        var legacyKey = Guid.NewGuid();
        var legacyId = await PlantEvidence(id, null, legacyKey);
        var key = Guid.NewGuid().ToString();
        var firstPhoto = await Upload("a", id, "observation", clientOpId: key, assetKind: "cabinet", assetId: cabinet);
        Assert.Equal(201, firstPhoto.Status);
        Assert.Equal("cabinet", firstPhoto.Body.GetProperty("asset_kind").GetString());
        Assert.Equal(cabinet, firstPhoto.Body.GetProperty("asset_id").GetString());

        var nodePhoto = await Upload("a", id, "observation", assetKind: "iot_node", assetId: node);
        Assert.Equal(201, nodePhoto.Status);
        Assert.Equal("iot_node", nodePhoto.Body.GetProperty("asset_kind").GetString());
        Assert.Equal(node, nodePhoto.Body.GetProperty("asset_id").GetString());

        var laterPhoto = await Upload("a", id, "observation", capturedAt: "2026-10-04T13:31:00Z", assetKind: "cabinet", assetId: cabinet);
        Assert.Equal(201, laterPhoto.Status);
        var page = await Send("manager", "GET", $"/{id}/evidence?asset_id={cabinet}&page=2&page_size=1", null, 200);
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.Equal(laterPhoto.Body.GetProperty("evidence_id").GetString(),
            Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("evidence_id").GetString());

        var absent = (await MaintenanceAssets()).Cabinet;
        var empty = await Send("manager", "GET", $"/{id}/evidence?asset_id={absent}", null, 200);
        Assert.Equal(0, empty.GetProperty("total").GetInt32());
        await Send("manager", "GET", $"/{id}/evidence?asset_id=", null, 400, "VALIDATION_FAILED");
        await Send("b", "GET", $"/{id}/evidence?asset_id={cabinet}", null, 404, "WORK_ORDER_NOT_FOUND");

        var all = await Send("manager", "GET", $"/{id}/evidence", null, 200);
        Assert.Equal(4, all.GetProperty("total").GetInt32());
        var old = Assert.Single(all.GetProperty("items").EnumerateArray(), item => item.GetProperty("evidence_id").GetString() == legacyId);
        Assert.Equal(JsonValueKind.Null, old.GetProperty("asset_kind").ValueKind);
        Assert.Equal(JsonValueKind.Null, old.GetProperty("asset_id").ValueKind);

        var legacyConflict = await Upload("a", id, "observation", clientOpId: legacyKey.ToString(), assetKind: "cabinet", assetId: cabinet);
        Assert.Equal((409, "IDEMPOTENCY_CONFLICT"), (legacyConflict.Status, Code(legacyConflict.Body)));
        await Send("a", "POST", $"/{id}/complete", new { report_note = "Maintenance visit complete" }, 200);
        var retry = await Upload("a", id, "observation", clientOpId: key, assetKind: "cabinet", assetId: cabinet);
        Assert.Equal(200, retry.Status);
        Assert.Equal(firstPhoto.Body.GetRawText(), retry.Body.GetRawText());
        var conflict = await Upload("a", id, "observation", clientOpId: key, assetKind: "iot_node", assetId: node);
        Assert.Equal((409, "IDEMPOTENCY_CONFLICT"), (conflict.Status, Code(conflict.Body)));
        Assert.Equal(4, await Db(db => db.Set<RepairEvidence>().IgnoreQueryFilters().CountAsync(e => e.WorkOrderId == id)));
    }

    [Fact]
    public async Task Maintenance_node_delete_guards_both_routes_until_verify_then_retains_target_identity()
    {
        var (_, node) = await MaintenanceAssets(); var id = await MaintenanceOrder([MaintenanceTarget("iot_node", node)]);
        async Task Guarded()
        {
            foreach (var (who, path) in new[] { ("manager", "/api/v1/assets/iot-nodes/"), ("admin", "/api/v1/iot/nodes/") })
            {
                var response = await clients[who].DeleteAsync(path + node);
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal("ASSET_IN_USE", Code(JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement));
            }
        }
        await Guarded(); await Send("a", "POST", "/" + id + "/start", new { }, 200);
        await Send("a", "POST", "/" + id + "/complete", new { report_note = "Controller is maintained" }, 200); await Guarded();
        await Send("manager", "POST", "/" + id + "/return", new { note = "Clarify" }, 200); await Guarded();
        await Send("a", "POST", "/" + id + "/complete", new { report_note = "Controller is maintained, report clarified" }, 200);
        await Send("manager", "POST", "/" + id + "/verify", new { }, 200);
        Assert.Equal(HttpStatusCode.NoContent, (await clients["admin"].DeleteAsync("/api/v1/iot/nodes/" + node)).StatusCode);
        var page = await Send("manager", "GET", "/" + id + "/assets", null, 200);
        var target = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(node, target.GetProperty("asset_id").GetString()); Assert.NotEqual(JsonValueKind.Null, target.GetProperty("deleted_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, target.GetProperty("location").ValueKind); Assert.Equal(JsonValueKind.Null, target.GetProperty("data_source").ValueKind);
        await Send("manager", "POST", "", new { task_kind = "maintenance", title = "Deleted node", asset_targets = new[] { MaintenanceTarget("iot_node", node) } }, 404, "ASSET_NOT_FOUND");
    }
    private sealed class MaintenanceCommunes(string[] ids) : ICommuneScopeAccessor
    {
        public CommuneScope Scope => CommuneScope.ForCommunes(ids);
    }

    [Fact]
    public async Task Maintenance_visible_cross_commune_target_combination_is_a_conflict()
    {
        var (cabinet, _) = await MaintenanceAssets(); var outside = await MaintenanceAssets(foreign);
        // Account scope remains one commune in storage. Override only the test reader to exercise the cross-reference guard.
        await using var multi = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.Replace(ServiceDescriptor.Singleton<ICommuneScopeAccessor>(new MaintenanceCommunes([home, foreign])))));
        using var client = multi.CreateClient(); client.DefaultRequestHeaders.Authorization = clients["manager"].DefaultRequestHeaders.Authorization;
        var response = await client.PostAsJsonAsync(Route, new { task_kind = "maintenance", title = "Cross commune guard",
            asset_targets = new[] { MaintenanceTarget("cabinet", cabinet), MaintenanceTarget("cabinet", outside.Cabinet) } });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("CROSS_COMMUNE_REFERENCE", Code(JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement));
        Assert.Equal(0, await Db(db => db.Set<WorkOrder>().IgnoreQueryFilters().CountAsync(w => w.CommuneId == home || w.CommuneId == foreign)));
    }

}
