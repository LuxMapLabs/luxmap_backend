using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace LuxMap.Api.Tests;

// Uses WorkOrderTests' isolated communes/accounts and FK-ordered teardown, in AssetDatabaseCollection.
public partial class WorkOrderTests
{
    private static readonly DateTime MaintenanceTime = new(2026, 11, 1, 12, 30, 0, DateTimeKind.Utc);

    private async Task<string> MaintenanceOrder(WorkOrderStatus status, DateTime completed, TaskKind kind = TaskKind.Repair,
        string? faultPole = null, string? assigned = null)
    {
        var id = await Plant(status, assigned: assigned, created: completed.AddDays(-1));
        var fault = faultPole is null ? null : await PlantPoleFault(faultPole, FaultStatus.Resolved);
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var order = await db.Set<WorkOrder>().IgnoreQueryFilters().SingleAsync(w => w.WorkOrderId == id);
            order.TaskKind = kind;
            // Include a timestamp even for excluded statuses, proving the filter checks status too.
            order.CompletedAt = completed;
            if (fault is not null)
            {
                order.SegmentId = null;
                db.Add(new WorkOrderFault { WorkOrderId = id, FaultId = fault, CommuneId = home,
                    LinkedAt = completed.AddHours(-1), ReleasedAt = completed });
            }
            if (kind == TaskKind.Survey)
            {
                order.SegmentId = null;
                db.Add(new WorkOrderSegment { WorkOrderId = id, SegmentId = segment, CommuneId = home, Position = 0 });
            }
            await db.SaveChangesAsync();
            return 0;
        });
        return id;
    }

    private static void AssertMaintenance(JsonElement row, DateTime? at, string? order, string? source = null)
    {
        Assert.Equal(source ?? (order is null ? null : "repair"), row.GetProperty("last_maintenance_source").GetString());
        Assert.Equal(order, row.GetProperty("last_maintenance_work_order_id").GetString());
        var value = row.GetProperty("last_maintained_at");
        if (at is null) Assert.Equal(JsonValueKind.Null, value.ValueKind);
        else
        {
            Assert.EndsWith("Z", value.GetString());
            Assert.Equal(DateTimeKind.Utc, value.GetDateTime().Kind);
            Assert.Equal(at.Value, value.GetDateTime());
        }
    }

    private async Task AssertMaintenanceReads(string pole, DateTime? at, string? order, string caller = "manager", string? source = null)
    {
        var client = clients[caller];
        var map = await client.GetFromJsonAsync<JsonElement>($"/api/v1/map/poles/{pole}");
        var detail = await client.GetFromJsonAsync<JsonElement>($"/api/v1/assets/poles/{pole}");
        var list = await client.GetFromJsonAsync<JsonElement>($"/api/v1/assets/poles?commune_id={home}&page_size=200");
        AssertMaintenance(map, at, order, source);
        AssertMaintenance(detail.GetProperty("pole"), at, order, source);
        AssertMaintenance(Assert.Single(list.GetProperty("items").EnumerateArray(), x => x.GetProperty("pole_id").GetString() == pole), at, order, source);
    }

    [Fact]
    public async Task Pole_without_repairs_has_null_maintenance_on_all_reads()
    {
        await AssertMaintenanceReads(await PlantPole(.2), null, null);
    }

    [Fact]
    public async Task Done_repair_counts_and_later_verified_repair_wins_by_completion_not_creation()
    {
        var pole = await PlantPole(.2);
        var done = await MaintenanceOrder(WorkOrderStatus.Done, MaintenanceTime);
        await AssertMaintenanceReads(pole, MaintenanceTime, done);
        var verified = await MaintenanceOrder(WorkOrderStatus.Verified, MaintenanceTime.AddDays(1));
        // Reverse creation order so completed_at must drive the answer.
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var row = await db.Set<WorkOrder>().IgnoreQueryFilters().SingleAsync(w => w.WorkOrderId == done);
            row.CreatedAt = MaintenanceTime.AddDays(2);
            await db.SaveChangesAsync(); return 0;
        });
        await AssertMaintenanceReads(pole, MaintenanceTime.AddDays(1), verified);
    }

    [Theory]
    [InlineData(WorkOrderStatus.Cancelled, TaskKind.Repair)]
    [InlineData(WorkOrderStatus.InProgress, TaskKind.Repair)]
    [InlineData(WorkOrderStatus.Open, TaskKind.Repair)]
    [InlineData(WorkOrderStatus.Assigned, TaskKind.Repair)]
    [InlineData(WorkOrderStatus.Done, TaskKind.Inspection)]
    [InlineData(WorkOrderStatus.Verified, TaskKind.Survey)]
    public async Task Unfinished_cancelled_and_non_repair_orders_never_count(WorkOrderStatus status, TaskKind kind)
    {
        var pole = await PlantPole(.2);
        var done = await MaintenanceOrder(WorkOrderStatus.Done, MaintenanceTime);
        await MaintenanceOrder(status, MaintenanceTime.AddDays(3), kind);
        await AssertMaintenanceReads(pole, MaintenanceTime, done);
    }

    private async Task ManualPoleVisit(string pole, DateTime at)
    {
        var response = await clients["manager"].PostAsJsonAsync("/api/v1/assets/maintenance", new
        {
            asset_kind = "pole", asset_id = pole, performed_at = at,
            performed_by = users["a"].UserId, note = "Pole last-maintenance test", client_op_id = Guid.NewGuid(),
        });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Manual_pole_history_and_repairs_compete_by_actual_time_on_all_three_reads()
    {
        var pole = await PlantPole(.2);
        await ManualPoleVisit(pole, MaintenanceTime);
        await AssertMaintenanceReads(pole, MaintenanceTime, null, source: "maintenance");
        // A backfill inserted later must not replace a more recent visit.
        await ManualPoleVisit(pole, MaintenanceTime.AddDays(-1));
        await AssertMaintenanceReads(pole, MaintenanceTime, null, source: "maintenance");
        var repair = await MaintenanceOrder(WorkOrderStatus.Done, MaintenanceTime.AddDays(1));
        await AssertMaintenanceReads(pole, MaintenanceTime.AddDays(1), repair);
        await ManualPoleVisit(pole, MaintenanceTime.AddDays(2));
        await AssertMaintenanceReads(pole, MaintenanceTime.AddDays(2), null, source: "maintenance");
        // Repair visibility stays assignee-scoped; manual history has commune scope only.
        await MaintenanceOrder(WorkOrderStatus.Verified, MaintenanceTime.AddDays(3), assigned: users["b"].UserId);
        await AssertMaintenanceReads(pole, MaintenanceTime.AddDays(2), null, "a", "maintenance");
        Assert.Equal(3, await Db(db => db.Set<LuxMap.Modules.Assets.Entities.AssetMaintenance>().IgnoreQueryFilters()
            .CountAsync(m => m.PoleId == pole))); // Repairs are never copied into history.
    }

    [Fact]
    public async Task Equal_manual_and_repair_times_keep_repair_attribution()
    {
        var pole = await PlantPole(.2);
        var repair = await MaintenanceOrder(WorkOrderStatus.Verified, MaintenanceTime);
        await ManualPoleVisit(pole, MaintenanceTime);
        await AssertMaintenanceReads(pole, MaintenanceTime, repair);
    }

    [Fact]
    public async Task Inventory_page_keeps_each_poles_maintenance_and_fault_only_coverage()
    {
        var roadPole = await PlantPole(.2);
        var faultPole = await UnassignedPole();
        var untouched = await UnassignedPole();
        var roadRepair = await MaintenanceOrder(WorkOrderStatus.Done, MaintenanceTime);
        var faultRepair = await MaintenanceOrder(WorkOrderStatus.Verified, MaintenanceTime.AddDays(1), faultPole: faultPole);
        var list = await clients["manager"].GetFromJsonAsync<JsonElement>($"/api/v1/assets/poles?commune_id={home}&page_size=200");
        var rows = list.GetProperty("items").EnumerateArray().ToDictionary(x => x.GetProperty("pole_id").GetString()!);
        Assert.Equal(3, rows.Count);
        AssertMaintenance(rows[roadPole], MaintenanceTime, roadRepair);
        AssertMaintenance(rows[faultPole], MaintenanceTime.AddDays(1), faultRepair);
        AssertMaintenance(rows[untouched], null, null);
        await AssertMaintenanceReads(faultPole, MaintenanceTime.AddDays(1), faultRepair);
    }

    [Fact]
    public async Task Maintenance_retains_work_order_assignee_filter_and_foreign_poles_remain_404()
    {
        var pole = await PlantPole(.2);
        await MaintenanceOrder(WorkOrderStatus.Done, MaintenanceTime, assigned: users["b"].UserId);
        await AssertMaintenanceReads(pole, null, null, "a");
        var outside = await PlantPole(.3, commune: foreign);
        foreach (var route in new[] { "assets", "map" })
            Assert.Equal(HttpStatusCode.NotFound, (await clients["manager"].GetAsync($"/api/v1/{route}/poles/{outside}")).StatusCode);
    }

    [Fact]
    public async Task Maintenance_uses_one_batched_query_per_source_for_one_or_many_poles_on_an_inventory_page()
    {
        var pole = await PlantPole(.2);
        await PlantPole(.4);
        await ManualPoleVisit(pole, MaintenanceTime.AddDays(1));
        await MaintenanceOrder(WorkOrderStatus.Done, MaintenanceTime);
        var probe = new MaintenanceQueryProbe();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<LuxMapDbContext>((_, options) => options.AddInterceptors(probe))));
        using var client = host.CreateClient();
        var tokens = await (await client.PostLoginAsync(users["manager"].Username, factory.AccountPassword)).ReadTokensAsync();
        client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.AccessToken);
        foreach (var size in new[] { 1, 200 })
        {
            probe.Commands.Clear();
            var response = await client.GetAsync($"/api/v1/assets/poles?commune_id={home}&page_size={size}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Single(probe.Commands, sql => sql.Contains("FROM work_order AS", StringComparison.Ordinal));
            Assert.Single(probe.Commands, sql => sql.Contains("FROM asset_maintenance AS", StringComparison.Ordinal));
        }
    }

    private sealed class MaintenanceQueryProbe : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task Bbox_properties_do_not_include_maintenance_fields()
    {
        var pole = await PlantPole(.2);
        await MaintenanceOrder(WorkOrderStatus.Done, MaintenanceTime);
        var map = await clients["manager"].GetFromJsonAsync<JsonElement>("/api/v1/map/poles?bbox=108,16,108.01,16.01");
        var row = Assert.Single(map.GetProperty("features").EnumerateArray(), x => x.GetProperty("properties").GetProperty("pole_id").GetString() == pole);
        Assert.False(row.GetProperty("properties").TryGetProperty("last_maintenance_source", out _));
        Assert.False(row.GetProperty("properties").TryGetProperty("last_maintained_at", out _));
        Assert.False(row.GetProperty("properties").TryGetProperty("last_maintenance_work_order_id", out _));
    }
}
