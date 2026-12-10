using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace LuxMap.Api.Tests;

public partial class WorkOrderTests
{
    [Fact]
    public async Task Maintenance_list_agenda_statistics_and_notices_name_the_new_kind_without_adding_suggestions()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var id = await MaintenanceOrder([MaintenanceTarget("iot_node", node), MaintenanceTarget("cabinet", cabinet)]);
        var list = await Send("manager", "GET", "?task_kind=maintenance", null, 200);
        var item = Assert.Single(list.GetProperty("items").EnumerateArray()); Assert.Equal(2, item.GetProperty("asset_targets").GetArrayLength());
        var agenda = await AgendaOf("a", "?near=16,108");
        var group = Assert.Single(Groups(agenda)); Assert.Equal(JsonValueKind.Null, group.GetProperty("segment_id").ValueKind);
        Assert.True(group.GetProperty("distance_m").GetDouble() > 0);
        var visit = Assert.Single(group.GetProperty("work_orders").EnumerateArray());
        Assert.Equal(id, visit.GetProperty("work_order_id").GetString()); Assert.Empty(visit.GetProperty("segment_ids").EnumerateArray());
        Assert.Equal(2, visit.GetProperty("asset_targets").GetArrayLength()); Assert.Equal(16.005, visit.GetProperty("location").GetProperty("lat").GetDouble());
        await Send("manager", "POST", "", new { task_kind = "inspection", title = "Statistics other kind", segment_id = segment }, 201);
        var statsPath = "/api/v1/statistics/work-orders?commune_id=" + home + "&group_by=task_kind";
        var stats = JsonDocument.Parse(await clients["manager"].GetStringAsync(statsPath)).RootElement;
        Assert.Equal(new[] { "inspection", "maintenance" }, stats.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("task_kind").GetString()));
        Assert.Equal(1, stats.GetProperty("rows")[1].GetProperty("assigned").GetInt32());
        var roadStats = JsonDocument.Parse(await clients["manager"].GetStringAsync(statsPath + "&segment_id=" + segment)).RootElement;
        Assert.DoesNotContain(roadStats.GetProperty("rows").EnumerateArray(), r => r.GetProperty("task_kind").GetString() == "maintenance");
        Assert.Contains("maintenance", await clients["manager"].GetStringAsync(statsPath + "&format=csv"));
        var suggestions = await Send("manager", "GET", "/suggestions?commune_id=" + home, null, 200);
        Assert.Equal(new[] { "fault_inspection", "fault_repair", "missing_gps", "survey_needed", "overdue" },
            suggestions.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("kind").GetString()));
        await Send("manager", "POST", "/auto-dispatch/preview", new { task_kinds = new[] { "maintenance" } }, 400, "VALIDATION_FAILED");
        var notices = await Db(db => db.Set<Notification>().IgnoreQueryFilters().Where(n => n.CommuneId == home).ToListAsync());
        Assert.Contains(notices, n => n.Type == NotificationType.WorkOrderAssigned && n.Title.Contains("bảo dưỡng", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Maintenance_consumes_shared_engineer_load_without_becoming_a_dispatch_proposal()
    {
        var day = new DateOnly(2026, 11, 14); // WithDispatchClient: Nov 12 + LeadDays=2.
        foreach (var who in new[] { "a", "b" })
            for (var i = 0; i < 2; i++)
            {
                var (cabinet, _) = await MaintenanceAssets();
                await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet)], who, day);
            }
        await Fault(FaultStatus.Detected);
        await WithDispatchClient(async client =>
        {
            var preview = await Preview(client);
            var proposal = Assert.Single(preview.GetProperty("proposals").EnumerateArray());
            Assert.Equal("inspection", proposal.GetProperty("task_kind").GetString());
            Assert.Equal("2026-11-15", proposal.GetProperty("scheduled_date").GetString());
        });
    }

    [Fact]
    public async Task Maintenance_bundle_does_not_truncate_targets_at_the_normal_page_size()
    {
        var ids = await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var rows = Enumerable.Range(0, 51).Select(i => new ElectricalCabinet { CommuneId = home, CabinetName = "Bundle " + i,
                DataSource = DataSource.Field, Geom = new Point(108.005, 16.005) { SRID = 4326 } }).ToArray();
            db.AddRange(rows); await db.SaveChangesAsync(); return rows.Select(c => c.CabinetId).ToArray();
        });
        var id = await MaintenanceOrder(ids.Select(c => MaintenanceTarget("cabinet", c)).ToArray());
        var bundle = JsonDocument.Parse(await clients["a"].GetStringAsync("/api/v1/sync/bundle")).RootElement;
        Assert.Equal(ids, bundle.GetProperty("maintenance_assets").EnumerateArray().Select(a => a.GetProperty("asset_id").GetString()));
        Assert.All(bundle.GetProperty("maintenance_assets").EnumerateArray(), a => Assert.Equal(id, a.GetProperty("work_order_id").GetString()));
    }

    [Fact]
    public async Task Maintenance_detached_first_target_has_no_navigation_point_and_target_reads_keep_parent_scope()
    {
        var (cabinet, node) = await MaintenanceAssets();
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var device = await db.Set<LuxMap.Modules.IOT.Entities.IotNode>().IgnoreQueryFilters().SingleAsync(n => n.NodeId == node);
            device.CabinetId = null;
            await db.SaveChangesAsync(); return 0;
        });
        var id = await MaintenanceOrder([MaintenanceTarget("iot_node", node), MaintenanceTarget("cabinet", cabinet)]);
        var agenda = await AgendaOf("a", "?near=16,108");
        var group = Assert.Single(Groups(agenda));
        Assert.Equal(JsonValueKind.Null, group.GetProperty("distance_m").ValueKind);
        Assert.Equal(JsonValueKind.Null, Assert.Single(group.GetProperty("work_orders").EnumerateArray()).GetProperty("location").ValueKind);
        var bundle = JsonDocument.Parse(await clients["a"].GetStringAsync("/api/v1/sync/bundle")).RootElement;
        Assert.Equal(JsonValueKind.Null, bundle.GetProperty("maintenance_assets")[0].GetProperty("location").ValueKind);
        Assert.Equal(JsonValueKind.Null, bundle.GetProperty("maintenance_assets")[0].GetProperty("cabinet_id").ValueKind);
        var ordinary = await Send("manager", "POST", "", new { task_kind = "inspection", title = "Ordinary target reader", segment_id = segment }, 201);
        var empty = await Send("manager", "GET", "/" + ordinary.GetProperty("work_order_id").GetString() + "/assets", null, 200);
        Assert.Equal(0, empty.GetProperty("total").GetInt32()); Assert.Empty(empty.GetProperty("items").EnumerateArray());
        var (outside, _) = await MaintenanceAssets(foreign);
        var hidden = await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var order = new WorkOrder { CommuneId = foreign, Title = "Foreign maintenance", CreatedBy = users["manager"].UserId, TaskKind = TaskKind.Maintenance };
            db.Add(order); await db.SaveChangesAsync();
            db.Add(new WorkOrderAssetTarget { WorkOrderId = order.WorkOrderId, Position = 0, CommuneId = foreign,
                AssetKind = MaintenanceAssetKind.Cabinet, CabinetId = outside });
            await db.SaveChangesAsync(); return order.WorkOrderId;
        });
        await Send("manager", "GET", "/" + hidden + "/assets", null, 404, "WORK_ORDER_NOT_FOUND");
        await Send("b", "GET", "/" + id + "/assets", null, 404, "WORK_ORDER_NOT_FOUND");
    }
}
