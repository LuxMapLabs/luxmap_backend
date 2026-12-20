using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Modules.WorkOrders.Jobs;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LuxMap.Api.Tests;

public sealed partial class IotInspectionReportTests
{
    private async Task<(string Order, string Fault, Guid Report)> MeasurementReport(bool verify = true, bool forward = false)
    {
        var (order, faults) = await Seed(1);
        using var engineer = await fixture.FieldEngineerClientAsync(); using var manager = await fixture.ManagerClientAsync();
        var url = "/api/v1/work-orders/" + order;
        (await engineer.PostAsJsonAsync(url + "/start", new { })).EnsureSuccessStatusCode();
        var response = await engineer.PostAsJsonAsync(url + "/complete", new {
            report_note = "Đã đo kiểm chứng và xác nhận IoT đo sai.", fault_outcomes = new[] {
                new { fault_id = faults[0], outcome = "fault_present", diagnosis = "iot_measurement_fault", diagnosis_note = "Đồng hồ đối chứng không khớp INA226." }
            }
        }); response.EnsureSuccessStatusCode();
        var report = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inspection_reports")[0].GetProperty("report_id").GetGuid();
        if (verify) (await manager.PostAsJsonAsync(url + "/verify", new { })).EnsureSuccessStatusCode();
        if (forward) (await manager.PostAsJsonAsync(Reports + "/" + report + "/report-to-admin", new { note = "Nhờ Admin kiểm tra thiết bị" })).EnsureSuccessStatusCode();
        return (order, faults[0], report);
    }

    [Theory]
    [InlineData(FaultStatus.Rejected)]
    [InlineData(FaultStatus.Verified)]
    [InlineData(FaultStatus.Resolved)]
    public async Task Admin_can_complete_a_forwarded_report_after_its_fault_was_closed(FaultStatus closed)
    {
        var item = await MeasurementReport(forward: true);
        var original = DateTime.SpecifyKind(new DateTime(2026, 12, 1), DateTimeKind.Utc);
        await fixture.QueryAsync(async db => {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var fault = await db.Set<Fault>().IgnoreQueryFilters().SingleAsync(f => f.FaultId == item.Fault);
            fault.FaultStatus = closed; fault.ResolvedAt = original; fault.ResolvedBy = fixture.ManagerUserId;
            await db.SaveChangesAsync(); return true;
        });
        using var admin = await fixture.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        var response = await admin.PostAsJsonAsync(Reports + "/" + item.Report + "/complete", new { note = "Đã kiểm tra cảm biến theo báo cáo" });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal("completed", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        await fixture.QueryAsync(async db => {
            var fault = await db.Set<Fault>().IgnoreQueryFilters().SingleAsync(f => f.FaultId == item.Fault);
            Assert.Equal(closed, fault.FaultStatus); Assert.Equal(original, fault.ResolvedAt);
            Assert.Equal(fixture.ManagerUserId, fault.ResolvedBy); Assert.NotNull(fault.AdminCompletedAt); return true;
        });
    }

    [Theory]
    [InlineData(FaultStatus.Detected, FaultStatus.Resolved)]
    [InlineData(FaultStatus.Resolved, FaultStatus.Resolved)]
    [InlineData(FaultStatus.Rejected, FaultStatus.Rejected)]
    [InlineData(FaultStatus.Verified, FaultStatus.Verified)]
    public async Task Reconcile_repairs_legacy_completion_once_with_original_Admin_and_audit(FaultStatus initial, FaultStatus expected)
    {
        var item = await MeasurementReport();
        using var admin = await fixture.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/me"); var adminId = me.GetProperty("user_id").GetString();
        var at = DateTime.UtcNow.AddHours(-1);
        await fixture.QueryAsync(async db => {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var report = await db.Set<IotInspectionReport>().IgnoreQueryFilters().SingleAsync(r => r.ReportId == item.Report);
            report.CompletedAt = at; report.CompletedBy = adminId; report.CompletionNote = "Legacy Admin completion";
            var fault = await db.Set<Fault>().IgnoreQueryFilters().SingleAsync(f => f.FaultId == item.Fault);
            fault.FaultStatus = initial; fault.AdminCompletedAt = null;
            await db.SaveChangesAsync(); return true;
        });
        var contexts = fixture.Services.GetRequiredService<JobContextFactory>();
        var job = new IotInspectionReconcileJob(contexts, NullLogger<IotInspectionReconcileJob>.Instance);
        await job.RunAsync(DateTime.UtcNow, "test:reconcile-legacy", default);
        await job.RunAsync(DateTime.UtcNow.AddMinutes(1), "test:reconcile-legacy", default);
        await fixture.QueryAsync(async db => {
            var fault = await db.Set<Fault>().IgnoreQueryFilters().SingleAsync(f => f.FaultId == item.Fault);
            Assert.Equal(expected, fault.FaultStatus); Assert.Equal(adminId, fault.AdminCompletedBy);
            Assert.Equal(at.Ticks / 10, fault.AdminCompletedAt!.Value.Ticks / 10);
            Assert.Equal(1, await db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(a => a.EntityId == item.Fault && a.CorrelationId == "test:reconcile-legacy"));
            return true;
        });
    }

    [Fact]
    public async Task Another_absent_inspection_cannot_reject_a_fault_waiting_for_measurement_review()
    {
        var item = await MeasurementReport();
        using var manager = await fixture.ManagerClientAsync(); using var engineer = await fixture.FieldEngineerClientAsync();
        var me = await engineer.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var created = await manager.PostAsJsonAsync("/api/v1/work-orders", new { task_kind = "inspection", title = "Independent field inspection",
            fault_ids = new[] { item.Fault }, assigned_to = me.GetProperty("user_id").GetString() });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        var second = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("work_order_id").GetString();
        var url = "/api/v1/work-orders/" + second;
        (await engineer.PostAsJsonAsync(url + "/start", new { })).EnsureSuccessStatusCode();
        (await engineer.PostAsJsonAsync(url + "/complete", new { report_note = "Đo đối chiếu không thấy lỗi mạch điện.", fault_outcomes = new[] {
            new { fault_id = item.Fault, outcome = "fault_absent" } } })).EnsureSuccessStatusCode();
        (await manager.PostAsJsonAsync(url + "/verify", new { })).EnsureSuccessStatusCode();
        var fault = await manager.GetFromJsonAsync<JsonElement>("/api/v1/faults/" + item.Fault);
        Assert.Equal("detected", fault.GetProperty("fault_status").GetString());
        (await manager.PostAsJsonAsync(Reports + "/" + item.Report + "/report-to-admin", new { })).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pending_review_and_forwarded_reports_are_not_scheduling_suggestions(bool forward)
    {
        var item = await MeasurementReport(forward: forward);
        using var manager = await fixture.ManagerClientAsync();
        foreach (var kind in new[] { "fault_inspection", "fault_repair" })
        {
            var page = 1; int total;
            do {
                var result = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders/suggestions/items?kind={kind}&data_source=calibration_rig&page={page}&page_size=200");
                total = result.GetProperty("total").GetInt32();
                Assert.DoesNotContain(result.GetProperty("items").EnumerateArray(), x => x.GetProperty("fault_id").GetString() == item.Fault);
                page++;
            } while ((page-1)*200 < total);
        }
    }
}
