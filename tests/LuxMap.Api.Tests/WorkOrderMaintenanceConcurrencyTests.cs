using System.Net;
using System.Net.Http.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace LuxMap.Api.Tests;

public partial class WorkOrderTests
{
    [Fact]
    public async Task Maintenance_concurrent_creates_with_reversed_target_order_serialize_without_losing_audits_or_notices()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var targets = new[] { MaintenanceTarget("cabinet", cabinet), MaintenanceTarget("iot_node", node) };
        var responses = await Task.WhenAll(new[] { targets, targets.Reverse().ToArray() }.Select(t => clients["manager"].PostAsJsonAsync(Route,
            new { task_kind = "maintenance", title = "Concurrent maintenance", assigned_to = users["a"].UserId, asset_targets = t })));
        Assert.Equal(new[] { 201, 409 }, responses.Select(r => (int)r.StatusCode).Order());
        Assert.Contains("ASSET_ALREADY_IN_MAINTENANCE", await responses.Single(r => r.StatusCode == HttpStatusCode.Conflict).Content.ReadAsStringAsync());
        Assert.Equal(1, await Db(db => db.Set<WorkOrder>().IgnoreQueryFilters().CountAsync(w => w.CommuneId == home)));
        Assert.Equal(1, await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(a => a.CommuneId == home)));
        Assert.Equal(1, await Db(db => db.Set<LuxMap.Modules.Notifications.Entities.Notification>().IgnoreQueryFilters().CountAsync(n => n.CommuneId == home)));
    }

    [Theory]
    [InlineData("cabinet")] [InlineData("iot_node")]
    public async Task Maintenance_create_takes_the_shared_asset_lock_before_reserving_targets(string kind)
    {
        var (cabinet, node) = await MaintenanceAssets();
        await Db(async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            if (kind == "cabinet") await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM electrical_cabinet WHERE cabinet_id = {cabinet} FOR NO KEY UPDATE");
            else await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM iot_node WHERE node_id = {node} FOR NO KEY UPDATE");
            var pending = clients["manager"].PostAsJsonAsync(Route, new { task_kind = "maintenance", title = "Lock probe",
                asset_targets = new[] { MaintenanceTarget(kind, kind == "cabinet" ? cabinet : node) } });
            try { await Assert.ThrowsAsync<TimeoutException>(() => pending.WaitAsync(TimeSpan.FromSeconds(1))); }
            finally { await tx.RollbackAsync(); }
            Assert.Equal(HttpStatusCode.Created, (await pending).StatusCode); return 0;
        });
    }

    [Fact]
    public async Task Maintenance_completion_rechecks_the_owner_after_waiting_for_the_work_order_lock()
    {
        var (cabinet, _) = await MaintenanceAssets(); var id = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet)]);
        await Send("a", "POST", "/" + id + "/start", new { }, 200);
        await Db(async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM work_order WHERE work_order_id = {id} FOR NO KEY UPDATE");
            var pending = clients["a"].PostAsJsonAsync(Route + "/" + id + "/complete", new { report_note = "Stale owner completing maintenance" });
            try
            {
                await Assert.ThrowsAsync<TimeoutException>(() => pending.WaitAsync(TimeSpan.FromSeconds(1)));
                using var system = db.EnterUnscopedSystemWriteBackdoor();
                var wo = await db.Set<WorkOrder>().IgnoreQueryFilters().SingleAsync(w => w.WorkOrderId == id);
                wo.AssignedTo = users["b"].UserId; wo.WoStatus = WorkOrderStatus.Assigned; wo.StartedAt = null;
                await db.SaveChangesAsync(); await tx.CommitAsync();
            }
            finally { if (db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); }
            Assert.Equal(HttpStatusCode.NotFound, (await pending).StatusCode); return 0;
        });
        Assert.Equal(0, await Db(db => db.Set<AssetMaintenance>().IgnoreQueryFilters().CountAsync(m => m.WorkOrderId == id)));
    }

    [Fact]
    public async Task Maintenance_reversed_mixed_batches_lock_the_asset_union_before_per_item_saves()
    {
        var (cabinet, node) = await MaintenanceAssets();
        object Cabinet() => new { task_kind = "maintenance", title = "Batch cabinet", assigned_to = users["a"].UserId,
            asset_targets = new[] { MaintenanceTarget("cabinet", cabinet) } };
        object Node() => new { task_kind = "maintenance", title = "Batch node", assigned_to = users["a"].UserId,
            asset_targets = new[] { MaintenanceTarget("iot_node", node) } };
        var batches = new[] { new[] { Cabinet(), Node() }, new[] { Node(), Cabinet() } };
        var responses = await Task.WhenAll(batches.Select(items => clients["manager"].PostAsJsonAsync(Route + "/batch", new { items })));
        Assert.Equal(new[] { 201, 409 }, responses.Select(r => (int)r.StatusCode).Order());
        Assert.Equal(2, await Db(db => db.Set<WorkOrder>().IgnoreQueryFilters().CountAsync(w => w.CommuneId == home)));
        Assert.Equal(2, await Db(db => db.Set<WorkOrderAssetTarget>().IgnoreQueryFilters().CountAsync(t => t.CommuneId == home)));
        Assert.Equal(2, await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(a => a.CommuneId == home)));
    }

    [Fact]
    public async Task Maintenance_node_deletion_winning_the_shared_lock_makes_waiting_create_fail_cleanly()
    {
        var (_, node) = await MaintenanceAssets();
        await Db(async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM iot_node WHERE node_id = {node} FOR NO KEY UPDATE");
            var pending = clients["manager"].PostAsJsonAsync(Route, new { task_kind = "maintenance", title = "Delete race",
                asset_targets = new[] { MaintenanceTarget("iot_node", node) } });
            try
            {
                await Assert.ThrowsAsync<TimeoutException>(() => pending.WaitAsync(TimeSpan.FromSeconds(1)));
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM iot_node WHERE node_id = {node}");
                await tx.CommitAsync();
            }
            finally { if (db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); }
            Assert.Equal(HttpStatusCode.NotFound, (await pending).StatusCode); return 0;
        });
        Assert.Equal(0, await Db(db => db.Set<WorkOrderAssetTarget>().IgnoreQueryFilters().CountAsync(t => t.CommuneId == home)));
    }

    [Fact]
    public async Task Maintenance_completion_snapshots_node_source_after_the_shared_lock_and_only_one_complete_wins()
    {
        var (_, node) = await MaintenanceAssets(); var id = await MaintenanceOrder([MaintenanceTarget("iot_node", node)]);
        await Send("a", "POST", "/" + id + "/start", new { }, 200);
        await Db(async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM iot_node WHERE node_id = {node} FOR NO KEY UPDATE");
            var pending = clients["a"].PostAsJsonAsync(Route + "/" + id + "/complete", new { report_note = "Read source after shared lock" });
            try
            {
                await Assert.ThrowsAsync<TimeoutException>(() => pending.WaitAsync(TimeSpan.FromSeconds(1)));
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE iot_node SET data_source = 'calibration_rig' WHERE node_id = {node}");
                await tx.CommitAsync();
            }
            finally { if (db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); }
            Assert.Equal(HttpStatusCode.OK, (await pending).StatusCode); return 0;
        });
        Assert.Equal(DataSource.CalibrationRig, await Db(db => db.Set<AssetMaintenance>().IgnoreQueryFilters().Where(m => m.WorkOrderId == id).Select(m => m.DataSource).SingleAsync()));
        await Send("manager", "POST", "/" + id + "/return", new { note = "Clarify report" }, 200);
        var twins = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => clients["a"].PostAsJsonAsync(Route + "/" + id + "/complete",
            new { report_note = "Only one report correction wins" })));
        Assert.Equal(new[] { 200, 409 }, twins.Select(r => (int)r.StatusCode).Order());
        Assert.Equal(1, await Db(db => db.Set<AssetMaintenance>().IgnoreQueryFilters().CountAsync(m => m.WorkOrderId == id)));
    }

    private sealed class RejectMaintenanceSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<AssetMaintenance>().Any(e => e.State == EntityState.Added && e.Entity.WorkOrderId != null))
                throw new LuxMapException("PROBE_SAVE_REFUSED", HttpStatusCode.Conflict, "Test: refuse the shared save.");
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task Maintenance_failed_shared_save_rolls_back_order_logs_audit_notice_and_sync_receipt()
    {
        var (cabinet, node) = await MaintenanceAssets();
        var id = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet), MaintenanceTarget("iot_node", node)]);
        await Send("a", "POST", "/" + id + "/start", new { }, 200);
        var audits = await AuditCount(id);
        var notices = await Db(db => db.Set<LuxMap.Modules.Notifications.Entities.Notification>().IgnoreQueryFilters().CountAsync(n => n.CommuneId == home));
        await using var broken = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddDbContext<LuxMapDbContext>((_, o) => o.AddInterceptors(new RejectMaintenanceSave()))));
        using var client = broken.CreateClient(); client.DefaultRequestHeaders.Authorization = clients["a"].DefaultRequestHeaders.Authorization;
        var result = await MaintenancePush([MaintenanceOp("work_order_complete", id, payload: new { work_order_id = id, report_note = "Should roll back the entire visit" })], client);
        Assert.Equal(1, result.GetProperty("conflicts").GetArrayLength());
        Assert.Equal(WorkOrderStatus.InProgress, await Db(db => db.Set<WorkOrder>().IgnoreQueryFilters().Where(w => w.WorkOrderId == id).Select(w => w.WoStatus).SingleAsync()));
        Assert.Equal(0, await Db(db => db.Set<AssetMaintenance>().IgnoreQueryFilters().CountAsync(m => m.WorkOrderId == id)));
        Assert.Equal(0, await Db(db => db.Set<LuxMap.Modules.Sync.Entities.SyncOperation>().CountAsync(o => o.UserId == users["a"].UserId && o.EntityId == id)));
        Assert.Equal(audits, await AuditCount(id));
        Assert.Equal(notices, await Db(db => db.Set<LuxMap.Modules.Notifications.Entities.Notification>().IgnoreQueryFilters().CountAsync(n => n.CommuneId == home)));
    }
}
