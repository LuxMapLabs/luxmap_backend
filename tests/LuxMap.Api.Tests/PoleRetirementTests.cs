using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using LuxMap.Shared.Authorization;
using LuxMap.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Citizen.Entities;
using LuxMap.Modules.Survey.Review;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LuxMap.Api.Tests;

public partial class WorkOrderTests
{
    private static string PoleRetirementRoute(string pole) => $"/api/v1/assets/poles/{pole}/retirement";

    [Fact]
    public async Task New_orders_and_sync_do_not_pick_a_retired_pole_but_old_orders_keep_it()
    {
        var retired = await PlantPole(.2);
        var active = await PlantPole(.4);
        var historic = await Plant(WorkOrderStatus.Verified);
        await RetirePole(retired);
        var current = await Plant(WorkOrderStatus.Assigned);
        Assert.Contains(retired, (await PolesOf(historic)).GetRawText());
        var today = (await PolesOf(current)).GetRawText();
        Assert.DoesNotContain(retired, today);
        Assert.Contains(active, today);
        var bundle = await clients["a"].GetStringAsync($"/api/v1/sync/bundle?segment_id={segment}");
        Assert.DoesNotContain(retired, bundle);
        Assert.Contains(active, bundle);
    }

    [Fact]
    public async Task Every_pole_reference_table_has_a_retirement_trigger()
    {
        var missing = await Db(db => db.Database.SqlQuery<string>($"""
            SELECT c.table_name AS "Value" FROM information_schema.columns c
            WHERE c.table_schema = 'public' AND c.column_name = 'pole_id' AND c.table_name <> 'pole'
            AND NOT EXISTS (SELECT 1 FROM pg_trigger t JOIN pg_class r ON r.oid = t.tgrelid
                WHERE r.relname = c.table_name AND t.tgname = c.table_name || '_pole_not_retired' AND NOT t.tgisinternal)
            """).ToArrayAsync());
        Assert.Empty(missing);
    }

    private async Task RetirePole(string pole)
    {
        var response = await clients["manager"].PutAsync(PoleRetirementRoute(pole), null);
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Retirement_is_idempotent_removes_fittings_and_current_reads_but_keeps_detail()
    {
        var pole = await PlantPole(.4, lamp: true, status: FixtureStatus.Out);
        await RetirePole(pole);
        var retired = await Db(db => db.Set<Pole>().IgnoreQueryFilters().Where(p => p.PoleId == pole).Select(p => p.RetiredAt).SingleAsync());
        Assert.NotNull(retired);
        var removed = await Db(db => db.Set<Fixture>().IgnoreQueryFilters().Where(f => f.PoleId == pole).Select(f => f.RemovedDate).SingleAsync());
        Assert.Equal(DateOnly.FromDateTime(retired.Value), removed);
        await RetirePole(pole);
        Assert.Equal(retired, await Db(db => db.Set<Pole>().IgnoreQueryFilters().Where(p => p.PoleId == pole).Select(p => p.RetiredAt).SingleAsync()));
        var detail = await clients["manager"].GetStringAsync($"/api/v1/assets/poles/{pole}");
        Assert.Contains("retired_at", detail);
        Assert.Contains(pole, detail);
        Assert.Contains("retired_at", await clients["manager"].GetStringAsync($"/api/v1/map/poles/{pole}"));
        foreach (var route in new[]
        {
            $"/api/v1/assets/poles?commune_id={home}",
            $"/api/v1/assets/segments/{segment}/poles",
            "/api/v1/map/poles?bbox=107.99,15.99,108.02,16.02&data_source=simulated",
            $"/api/v1/statistics/warranty?commune_id={home}&data_source=simulated",
        })
            Assert.DoesNotContain(pole, await clients["manager"].GetStringAsync(route));
        using var segmentDetail = JsonDocument.Parse(await clients["manager"].GetStringAsync($"/api/v1/assets/segments/{segment}"));
        Assert.Equal(0, segmentDetail.RootElement.GetProperty("segment").GetProperty("pole_count").GetInt32());
        using var statistics = JsonDocument.Parse(await clients["manager"].GetStringAsync($"/api/v1/statistics/fixture-status?commune_id={home}&data_source=simulated"));
        Assert.Equal(0, statistics.RootElement.GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task A_removed_fitting_keeps_its_lamp_code_and_cannot_be_remounted_on_a_retired_pole()
    {
        var pole = await PlantPole(.2);
        var code = "retire-test-" + Guid.NewGuid().ToString("N");
        var current = await clients["manager"].PostAsJsonAsync("/api/v1/assets/fixtures", new
        {
            pole_id = pole, fixture_type = "led_road_lamp", power_source = "grid", lamp_watt = 60,
            install_date = "2025-01-01", lamp_code = code, data_source = "simulated",
        });
        Assert.Equal(HttpStatusCode.Created, current.StatusCode);
        var history = await clients["manager"].PostAsJsonAsync("/api/v1/assets/fixtures", new
        {
            pole_id = pole, fixture_type = "led_road_lamp", power_source = "grid", lamp_watt = 60,
            install_date = "2024-01-01", removed_date = "2024-12-31", lamp_code = code, data_source = "simulated",
        });
        // RFC-8 stands on a pole in service: only retiring the pole gives a code back.
        Assert.Equal(HttpStatusCode.Conflict, history.StatusCode);
        await RetirePole(pole);
        await Db(async db =>
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
                UPDATE fixture SET removed_date = NULL WHERE pole_id = {pole} AND install_date = DATE '2025-01-01'
                """));
            Assert.Equal("pole_not_retired", error.ConstraintName);
            return 0;
        });
    }

    [Theory]
    [InlineData("a")]
    [InlineData("superior")]
    [InlineData("admin")]
    public async Task Only_a_manager_can_retire_a_pole(string role)
    {
        var pole = await PlantPole(.2);
        Assert.Equal(HttpStatusCode.Forbidden, (await clients[role].PutAsync(PoleRetirementRoute(pole), null)).StatusCode);
    }

    [Fact]
    public async Task Retirement_outside_the_managers_commune_is_404()
    {
        var pole = await PlantPole(.2, commune: foreign, road: foreignSegment);
        Assert.Equal(HttpStatusCode.NotFound, (await clients["manager"].PutAsync(PoleRetirementRoute(pole), null)).StatusCode);
    }

    [Theory]
    [InlineData(FaultStatus.Detected)]
    [InlineData(FaultStatus.Confirmed)]
    [InlineData(FaultStatus.InProgress)]
    public async Task Open_faults_block_retirement_and_name_the_fault(FaultStatus status)
    {
        var pole = await PlantPole(.2);
        var fault = await PlantPoleFault(pole, status);
        var response = await clients["manager"].PutAsync(PoleRetirementRoute(pole), null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("POLE_IN_USE", body.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(fault, body.RootElement.GetProperty("error").GetProperty("details").GetProperty("fault_ids").GetRawText());
    }

    [Theory]
    [InlineData(WorkOrderStatus.Open)]
    [InlineData(WorkOrderStatus.Assigned)]
    [InlineData(WorkOrderStatus.InProgress)]
    [InlineData(WorkOrderStatus.Done)]
    public async Task Unfinished_whole_road_orders_block_retirement_including_done(WorkOrderStatus status)
    {
        var pole = await PlantPole(.2);
        var order = await Plant(status);
        var response = await clients["manager"].PutAsync(PoleRetirementRoute(pole), null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(order, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_order_holds_a_pole_through_its_resolved_fault_even_on_a_different_road()
    {
        var otherRoad = await PlantRoad(.1);
        var pole = await PlantPole(.2, road: otherRoad);
        var fault = await PlantPoleFault(pole, FaultStatus.Resolved);
        var order = await Plant(WorkOrderStatus.Done);
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            db.Add(new WorkOrderFault { WorkOrderId = order, FaultId = fault, CommuneId = home, LinkedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });
        var response = await clients["manager"].PutAsync(PoleRetirementRoute(pole), null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains(order, body.RootElement.GetProperty("error").GetProperty("details").GetProperty("work_order_ids").GetRawText());
        Assert.Equal(0, body.RootElement.GetProperty("error").GetProperty("details").GetProperty("fault_ids").GetArrayLength());
    }

    [Fact]
    public async Task Pending_citizen_reports_block_retirement_and_decided_reports_keep_their_history()
    {
        var pole = await PlantPole(.2);
        var report = await Db(async db => (await db.Database.SqlQuery<string>($"""
            INSERT INTO citizen_report(pole_id, commune_id, data_source, night_of, status, created_at, last_submitted_at)
            VALUES ({pole}, {home}, 'simulated', CURRENT_DATE, 'pending', now(), now()) RETURNING report_id AS "Value"
            """).ToArrayAsync()).Single());
        try
        {
            var response = await clients["manager"].PutAsync(PoleRetirementRoute(pole), null);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains(report, await response.Content.ReadAsStringAsync());
            await Db(db => db.Database.ExecuteSqlAsync($"""
                UPDATE citizen_report SET status = 'rejected', decided_by = {users["manager"].UserId}, decided_at = now(), decision_note = 'Not a lighting fault'
                WHERE report_id = {report}
                """));
            await RetirePole(pole);
            Assert.Equal(CitizenReportStatus.Rejected, await Db(db => db.Set<CitizenReport>().IgnoreQueryFilters()
                .Where(r => r.ReportId == report).Select(r => r.Status).SingleAsync()));
        }
        finally { await Db(db => db.Database.ExecuteSqlAsync($"DELETE FROM citizen_report WHERE report_id = {report}")); }
    }

    [Fact]
    public async Task New_attachments_are_409_but_old_faults_and_orders_remain_readable_and_editable()
    {
        var pole = await PlantPole(.2);
        var fault = await PlantPoleFault(pole, FaultStatus.Rejected);
        var order = await Plant(WorkOrderStatus.Verified);
        await RetirePole(pole);
        Assert.Contains(pole, (await PolesOf(order)).GetRawText());
        Assert.Contains(fault, await clients["manager"].GetStringAsync($"/api/v1/faults/{fault}"));
        // History may still change; this must not be interpreted as attaching a new fault.
        await Db(db => db.Database.ExecuteSqlAsync($"UPDATE fault SET severity = 'high' WHERE fault_id = {fault}"));
        var fitting = await clients["manager"].PostAsJsonAsync("/api/v1/assets/fixtures", new
        {
            pole_id = pole, fixture_type = "led_road_lamp", power_source = "grid", lamp_watt = 60,
            install_date = "2026-01-01", data_source = "simulated",
        });
        Assert.Equal(HttpStatusCode.Conflict, fitting.StatusCode);
        Assert.Contains("POLE_RETIRED", await fitting.Content.ReadAsStringAsync());
        await Db(async db =>
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
                INSERT INTO work_order_fault(work_order_id, fault_id, commune_id, linked_at)
                VALUES ({order}, {fault}, {home}, now())
                """));
            Assert.Equal("pole_not_retired", error.ConstraintName);
            return 0;
        });
    }

    [Fact]
    public async Task Repair_publication_skips_retired_poles_without_losing_other_poles_in_the_batch()
    {
        var retired = await PlantPole(.2);
        var active = await PlantPole(.4);
        var order = await Plant(WorkOrderStatus.Verified);
        await RetirePole(retired);
        // The publisher reads through the commune scope, so it needs a context that has one.
        await using var scoped = factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<ICommuneScopeAccessor>(new MaintenanceCommunes([home])))));
        await using var scope = scoped.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LuxMapDbContext>();
        await using var tx = await context.Database.BeginTransactionAsync();
        var outcomes = await new RepairStatusPublisher(context).StageAsync(order, [retired, active], [], DateTime.UtcNow,
            DateTime.UtcNow, default);
        await context.SaveChangesAsync();
        await tx.CommitAsync();
        Assert.Contains(outcomes, o => o.PoleId == retired && !o.Applied && o.Reason == "pole_retired");
        Assert.Contains(outcomes, o => o.PoleId == active && o.Applied);
    }
}
