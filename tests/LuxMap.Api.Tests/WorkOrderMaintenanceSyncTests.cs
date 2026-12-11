using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Sync.Entities;
using LuxMap.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LuxMap.Api.Tests;

public partial class WorkOrderTests
{
    private static object MaintenanceOp(string type, string id, Guid? key = null, object? payload = null)
        => new { client_op_id = key ?? Guid.NewGuid(), op_type = type, payload = payload ?? new { work_order_id = id } };

    private async Task<JsonElement> MaintenancePush(object[] operations, HttpClient? client = null)
    {
        var response = await (client ?? clients["a"]).PostAsJsonAsync("/api/v1/sync/push", new { operations });
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Maintenance_only_default_bundle_has_no_roads_and_all_assets_then_replaces_on_reassignment_or_done()
    {
        var (cabinet, node) = await MaintenanceAssets(installedOn: new DateOnly(2024, 1, 31));
        var id = await MaintenanceOrder([MaintenanceTarget("iot_node", node), MaintenanceTarget("cabinet", cabinet)]);
        var bundle = JsonDocument.Parse(await clients["a"].GetStringAsync("/api/v1/sync/bundle")).RootElement;
        Assert.Empty(bundle.GetProperty("segment_ids").EnumerateArray()); Assert.Empty(bundle.GetProperty("poles").GetProperty("features").EnumerateArray());
        Assert.Empty(bundle.GetProperty("segments").GetProperty("features").EnumerateArray()); Assert.Empty(bundle.GetProperty("open_faults").EnumerateArray());
        Assert.Equal(id, Assert.Single(bundle.GetProperty("work_orders").EnumerateArray()).GetProperty("work_order_id").GetString());
        var bundledAssets = bundle.GetProperty("maintenance_assets").EnumerateArray().ToArray();
        Assert.Equal(new[] { node, cabinet }, bundledAssets.Select(a => a.GetProperty("asset_id").GetString()));
        var page = await Send("a", "GET", $"/{id}/assets", null, 200);
        var targets = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(new[] { node, cabinet }, targets.Select(a => a.GetProperty("asset_id").GetString()));
        foreach (var assets in new[] { bundledAssets, targets })
        {
            Assert.Equal(new[] { "2024-03-31", "2024-02-29" }, assets.Select(a => a.GetProperty("next_maintenance_due").GetString()));
            Assert.All(assets, asset =>
            {
                Assert.Null(asset.GetProperty("last_maintained_at").GetString());
                Assert.Equal("overdue", asset.GetProperty("maintenance_status").GetString());
            });
        }
        var named = JsonDocument.Parse(await clients["a"].GetStringAsync("/api/v1/sync/bundle?segment_id=" + segment)).RootElement;
        Assert.Empty(named.GetProperty("work_orders").EnumerateArray()); Assert.Empty(named.GetProperty("maintenance_assets").EnumerateArray());
        await Send("manager", "PUT", "/" + id + "/assignee", new { assigned_to = users["b"].UserId }, 200);
        var replaced = JsonDocument.Parse(await clients["a"].GetStringAsync("/api/v1/sync/bundle")).RootElement;
        Assert.Empty(replaced.GetProperty("work_orders").EnumerateArray()); Assert.Empty(replaced.GetProperty("maintenance_assets").EnumerateArray());
        Assert.Equal(2, JsonDocument.Parse(await clients["b"].GetStringAsync("/api/v1/sync/bundle")).RootElement.GetProperty("maintenance_assets").GetArrayLength());
        var denied = await MaintenancePush([MaintenanceOp("work_order_start", id)]);
        var conflict = Assert.Single(denied.GetProperty("conflicts").EnumerateArray());
        Assert.Equal("WORK_ORDER_NOT_FOUND", conflict.GetProperty("reason").GetString()); Assert.Equal(JsonValueKind.Null, conflict.GetProperty("server_state").ValueKind);
        await Send("b", "POST", "/" + id + "/start", new { }, 200);
        await Send("b", "POST", "/" + id + "/complete", new { report_note = "Maintenance performed successfully" }, 200);
        Assert.Empty(JsonDocument.Parse(await clients["b"].GetStringAsync("/api/v1/sync/bundle")).RootElement.GetProperty("maintenance_assets").EnumerateArray());
        await Send("manager", "POST", "/" + id + "/return", new { note = "Improve wording" }, 200);
        Assert.Equal(2, JsonDocument.Parse(await clients["b"].GetStringAsync("/api/v1/sync/bundle")).RootElement.GetProperty("maintenance_assets").GetArrayLength());
    }

    [Fact]
    public async Task Maintenance_sync_twin_batches_replay_start_complete_and_write_one_log_per_target()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var id = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet), MaintenanceTarget("iot_node", node)]);
        var start = MaintenanceOp("work_order_start", id);
        var complete = MaintenanceOp("work_order_complete", id, payload: new { work_order_id = id, report_note = "Cleaned both assets offline", materials_used = "Brush" });
        var results = await Task.WhenAll(MaintenancePush([start, complete]), MaintenancePush([start, complete]));
        foreach (var result in results)
        {
            Assert.Equal(2, result.GetProperty("applied").GetArrayLength());
            Assert.Empty(result.GetProperty("conflicts").EnumerateArray()); Assert.Empty(result.GetProperty("rejected").EnumerateArray());
        }
        var replay = await MaintenancePush([start, complete]);
        Assert.All(replay.GetProperty("applied").EnumerateArray(), a => Assert.True(a.GetProperty("replayed").GetBoolean()));
        Assert.Equal(2, await Db(db => db.Set<AssetMaintenance>().IgnoreQueryFilters().CountAsync(m => m.WorkOrderId == id)));
        Assert.Equal(2, await Db(db => db.Set<SyncOperation>().CountAsync(o => o.UserId == users["a"].UserId && o.EntityId == id)));
        var foreignKey = JsonSerializer.SerializeToElement(start).GetProperty("client_op_id").GetGuid();
        var wrong = await MaintenancePush([MaintenanceOp("work_order_complete", id, foreignKey, new { work_order_id = id, report_note = "Same key wrong operation" })]);
        Assert.Equal("IDEMPOTENCY_CONFLICT", Assert.Single(wrong.GetProperty("rejected").EnumerateArray()).GetProperty("error").GetProperty("code").GetString());
    }

    private sealed class RefuseMaintenanceExecution(IAuthorizationService inner) : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, IEnumerable<IAuthorizationRequirement> requirements)
            => inner.AuthorizeAsync(user, resource, requirements);
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName)
            => policyName == LuxMapPolicies.ExecuteWorkOrders ? Task.FromResult(AuthorizationResult.Failed()) : inner.AuthorizeAsync(user, resource, policyName);
    }

    [Fact]
    public async Task Maintenance_sync_checks_execution_capability_per_operation_and_blocks_only_the_failed_order()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var id = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet)]);
        var other = await MaintenanceOrder([MaintenanceTarget("iot_node", node)]);
        var result = await MaintenancePush([
            MaintenanceOp("work_order_complete", id, payload: new { work_order_id = id, report_note = "Complete before start" }),
            MaintenanceOp("work_order_start", id), MaintenanceOp("work_order_start", other),
        ]);
        Assert.Single(result.GetProperty("conflicts").EnumerateArray()); Assert.Single(result.GetProperty("applied").EnumerateArray());
        Assert.Equal("BLOCKED_BY_EARLIER_OP", Assert.Single(result.GetProperty("rejected").EnumerateArray()).GetProperty("error").GetProperty("code").GetString());
        await using var deniedHost = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddTransient<IAuthorizationService>(p =>
            new RefuseMaintenanceExecution(ActivatorUtilities.CreateInstance<DefaultAuthorizationService>(p)))));
        using var denied = deniedHost.CreateClient(); denied.DefaultRequestHeaders.Authorization = clients["a"].DefaultRequestHeaders.Authorization;
        result = await MaintenancePush([MaintenanceOp("work_order_start", id)], denied);
        Assert.Equal("ROLE_FORBIDDEN", Assert.Single(result.GetProperty("rejected").EnumerateArray()).GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(0, await Db(db => db.Set<SyncOperation>().CountAsync(o => o.UserId == users["a"].UserId && o.EntityId == id)));
        result = await MaintenancePush([new { client_op_id = Guid.NewGuid(), op_type = "work_order_create", payload = new { task_kind = "maintenance" } }]);
        Assert.Single(result.GetProperty("rejected").EnumerateArray());
    }
}
