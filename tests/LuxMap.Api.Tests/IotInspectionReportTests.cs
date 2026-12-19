using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Accounts;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Modules.WorkOrders.Jobs;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class IotInspectionReportTests(AssetImportFixture fixture)
{
    private const string Reports = "/api/v1/iot/inspection-reports";
    [Fact]
    public async Task Mixed_inspection_routes_reports_without_changing_fault_types_and_admin_completion_is_idempotent()
    {
        var (wo, faults) = await Seed(2);
        using var engineer = await fixture.FieldEngineerClientAsync(); using var manager = await fixture.ManagerClientAsync();
        using var admin = await fixture.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD"); using var foreign = await fixture.ForeignCommuneClientAsync();
        var url = "/api/v1/work-orders/" + wo;
        using var started = await engineer.PostAsJsonAsync(url + "/start", new { }); Assert.True(started.IsSuccessStatusCode, await started.Content.ReadAsStringAsync());
        var submission = new { report_note = "Đã kiểm tra thực tế cả hai lỗi điện.", fault_outcomes = new[] {
            new { fault_id = faults[0], outcome = "fault_present", diagnosis = "circuit_fault", diagnosis_note = "Đường dây bị đứt." },
            new { fault_id = faults[1], outcome = "fault_present", diagnosis = "iot_measurement_fault", diagnosis_note = "Đồng hồ đo đúng, IoT đo sai <INA226>." } } };
        var completed = await Task.WhenAll(engineer.PostAsJsonAsync(url + "/complete", submission), engineer.PostAsJsonAsync(url + "/complete", submission));
        Assert.Single(completed, r => r.IsSuccessStatusCode);
        foreach (var response in completed) response.Dispose();
        var detail = await manager.GetFromJsonAsync<JsonElement>(url);
        var items = detail.GetProperty("inspection_reports").EnumerateArray().ToArray(); Assert.Equal(2, items.Length);
        var measurement = items.Single(i => i.GetProperty("diagnosis").GetString() == "iot_measurement_fault");
        var circuit = items.Single(i => i.GetProperty("diagnosis").GetString() == "circuit_fault");
        var reportId = measurement.GetProperty("report_id").GetGuid();
        using var denied = await foreign.GetAsync(Reports + "/" + reportId); Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var forbidden = await manager.PostAsJsonAsync(Reports + "/" + reportId + "/complete", new { note = "Không được tự hoàn thành" }); Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var circuitDenied = await admin.PostAsJsonAsync(Reports + "/" + circuit.GetProperty("report_id").GetGuid() + "/complete", new { note = "Đây là lỗi mạch" }); Assert.Equal(HttpStatusCode.Conflict, circuitDenied.StatusCode);
        var page = await manager.GetFromJsonAsync<JsonElement>(Reports + "?work_order_id=" + wo + "&page_size=1");
        Assert.Equal(2, page.GetProperty("total").GetInt32()); Assert.Single(page.GetProperty("items").EnumerateArray());
        var fault = await manager.GetFromJsonAsync<JsonElement>("/api/v1/faults/" + faults[1]);
        Assert.Equal("current_anomaly", fault.GetProperty("fault_type").GetString());
        Assert.Single(fault.GetProperty("inspection_reports").EnumerateArray());
        Assert.DoesNotContain(fault.GetProperty("allowed_actions").EnumerateArray(), x => x.GetString() == "reject");
        using var rejected = await manager.PatchAsJsonAsync("/api/v1/faults/" + faults[1],
            new { fault_status = "rejected", note = "Không được từ chối sau bàn giao Admin" });
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Contains("FAULT_REPORTED_TO_ADMIN", await rejected.Content.ReadAsStringAsync());
        var circuitFault = await manager.GetFromJsonAsync<JsonElement>("/api/v1/faults/" + faults[0]);
        Assert.Contains(circuitFault.GetProperty("allowed_actions").EnumerateArray(), x => x.GetString() == "reject");
        using var verification = await manager.PostAsJsonAsync(url + "/verify", new { }); verification.EnsureSuccessStatusCode();
        using var wrongRepair = await manager.PostAsJsonAsync(url + "/follow-up", new { task_kind = "repair", fault_ids = new[] { faults[1] } });
        Assert.Equal(HttpStatusCode.BadRequest, wrongRepair.StatusCode);
        using var repair = await manager.PostAsJsonAsync(url + "/follow-up", new { task_kind = "repair" });
        Assert.True(repair.IsSuccessStatusCode, await repair.Content.ReadAsStringAsync());
        Assert.Equal(faults[0], Assert.Single((await repair.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("fault_ids").EnumerateArray()).GetString());
        var contexts = fixture.Services.GetRequiredService<JobContextFactory>(); var sender = new Mail();
        var job = new IotInspectionMailJob(contexts, sender, fixture.Services.GetRequiredService<EmailOptions>(), NullLogger<IotInspectionMailJob>.Instance);
        var now = DateTime.UtcNow.AddMinutes(1); await job.RunAsync(now, "test:inspection-mail", default);
        await job.RunAsync(now.AddMinutes(2), "test:inspection-mail-retry", default);
        var sent = sender.Messages.Where(m => m.MessageId!.Contains(reportId.ToString(), StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(sent); Assert.All(sent, m => { Assert.Contains("IoT đo sai", m.Body); Assert.Contains("&lt;INA226&gt;", m.HtmlBody); });
        Assert.All(sent.GroupBy(m => m.MessageId), g => Assert.Equal(2, g.Count()));
        var count = sender.Messages.Count; await job.RunAsync(now.AddMinutes(10), "test:inspection-mail-dedup", default); Assert.Equal(count, sender.Messages.Count);
        using var done = await admin.PostAsJsonAsync(Reports + "/" + reportId + "/complete", new { note = "Đã hiệu chuẩn lại INA226." }); Assert.True(done.IsSuccessStatusCode, await done.Content.ReadAsStringAsync());
        var first = await done.Content.ReadFromJsonAsync<JsonElement>();
        var resolved = await manager.GetFromJsonAsync<JsonElement>("/api/v1/faults/" + faults[1]);
        Assert.Equal("resolved", resolved.GetProperty("fault_status").GetString());
        Assert.Empty(resolved.GetProperty("allowed_actions").EnumerateArray());
        using var rejectedAfterCompletion = await manager.PatchAsJsonAsync("/api/v1/faults/" + faults[1],
            new { fault_status = "rejected", note = "Không được từ chối sau khi Admin hoàn thành" });
        Assert.Equal(HttpStatusCode.Conflict, rejectedAfterCompletion.StatusCode);
        using var replay = await admin.PostAsJsonAsync(Reports + "/" + reportId + "/complete", new { note = "Không gửi lại" }); replay.EnsureSuccessStatusCode();
        Assert.Equal(first.GetProperty("completed_at").GetDateTime(), (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("completed_at").GetDateTime());
        var read = await engineer.GetFromJsonAsync<JsonElement>(Reports + "/" + reportId); Assert.Equal("completed", read.GetProperty("status").GetString());
        await fixture.QueryAsync(async db => {
            var original = await db.Set<Fault>().IgnoreQueryFilters().Where(f => faults.Contains(f.FaultId)).ToListAsync();
            Assert.All(original, f => Assert.Equal(FaultType.CurrentAnomaly, f.FaultType));
            Assert.Equal(FaultStatus.Confirmed, original.Single(f => f.FaultId == faults[0]).FaultStatus);
            Assert.Equal(FaultStatus.Resolved, original.Single(f => f.FaultId == faults[1]).FaultStatus);
            Assert.NotNull(original.Single(f => f.FaultId == faults[1]).ResolvedAt);
            Assert.Equal(first.GetProperty("completed_by").GetString(), original.Single(f => f.FaultId == faults[1]).ResolvedBy);
            Assert.False(db.Database.HasPendingModelChanges()); return true;
        });
    }

    [Fact]
    public async Task Admin_resolution_survives_later_manager_verification()
    {
        var (wo, faults) = await Seed(1);
        using var engineer = await fixture.FieldEngineerClientAsync();
        using var manager = await fixture.ManagerClientAsync();
        using var admin = await fixture.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        var url = "/api/v1/work-orders/" + wo;
        using var started = await engineer.PostAsJsonAsync(url + "/start", new { });
        started.EnsureSuccessStatusCode();
        using var submitted = await engineer.PostAsJsonAsync(url + "/complete", new {
            report_note = "Đã kiểm tra và xác định IoT đo sai.",
            fault_outcomes = new[] { new { fault_id = faults[0], outcome = "fault_present",
                diagnosis = "iot_measurement_fault", diagnosis_note = "Đã so sánh với đồng hồ đo đối chứng." } }
        });
        submitted.EnsureSuccessStatusCode();
        var body = await submitted.Content.ReadFromJsonAsync<JsonElement>();
        var report = body.GetProperty("inspection_reports")[0].GetProperty("report_id").GetGuid();
        using var completed = await admin.PostAsJsonAsync(Reports + "/" + report + "/complete", new { note = "Đã hiệu chuẩn thiết bị." });
        completed.EnsureSuccessStatusCode();
        using var verified = await manager.PostAsJsonAsync(url + "/verify", new { });
        verified.EnsureSuccessStatusCode();
        var fault = await manager.GetFromJsonAsync<JsonElement>("/api/v1/faults/" + faults[0]);
        Assert.Equal("resolved", fault.GetProperty("fault_status").GetString());
        Assert.Empty(fault.GetProperty("allowed_actions").EnumerateArray());
    }

    [Fact]
    public async Task Invalid_conclusions_rollback_and_return_preserves_history_but_supersedes_old_admin_request()
    {
        var (wo, faults) = await Seed(1); var id = faults[0]; var url = "/api/v1/work-orders/" + wo;
        using var engineer = await fixture.FieldEngineerClientAsync(); using var manager = await fixture.ManagerClientAsync();
        using var admin = await fixture.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        using var start = await engineer.PostAsJsonAsync(url + "/start", new { }); start.EnsureSuccessStatusCode();
        object Payload(string? diagnosis, string? note, string outcome = "fault_present") => new { report_note = "Đã kiểm tra đối chiếu dòng điện.",
            fault_outcomes = new[] { new { fault_id = id, outcome, diagnosis, diagnosis_note = note } } };
        foreach (var payload in new[] { Payload(null, null), Payload("unsupported", "Sai kết luận"), Payload("iot_measurement_fault", " "), Payload("iot_measurement_fault", new string('A',2001)), Payload("iot_measurement_fault", "Không được gửi kèm", "fault_absent"), Payload(null, null, "inconclusive"), Payload(null, null, "fault_absent") })
        { using var bad = await engineer.PostAsJsonAsync(url + "/complete", payload); Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode); }
        var empty = await manager.GetFromJsonAsync<JsonElement>(Reports + "?work_order_id=" + wo); Assert.Equal(0, empty.GetProperty("total").GetInt32());
        using var first = await engineer.PostAsJsonAsync(url + "/complete", Payload("iot_measurement_fault", "IoT đo sai, cần kiểm tra")); first.EnsureSuccessStatusCode();
        var old = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inspection_reports")[0].GetProperty("report_id").GetGuid();
        using var returned = await manager.PostAsJsonAsync(url + "/return", new { note = "Kiểm tra lại bằng thiết bị đối chiếu." }); returned.EnsureSuccessStatusCode();
        using var obsolete = await admin.PostAsJsonAsync(Reports + "/" + old + "/complete", new { note = "Không được hoàn thành báo cáo cũ" }); Assert.Equal(HttpStatusCode.Conflict, obsolete.StatusCode);
        using var revised = await engineer.PostAsJsonAsync(url + "/complete", Payload("circuit_fault", "Đã tìm được dây dẫn hỏng.", "fault_present"));
        Assert.True(revised.IsSuccessStatusCode, await revised.Content.ReadAsStringAsync());
        var rows = (await revised.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inspection_reports").EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length); Assert.Equal("superseded", rows.Single(r => r.GetProperty("report_id").GetGuid() == old).GetProperty("status").GetString());
        Assert.Equal(2, rows.Single(r => r.GetProperty("status").GetString() == "reported").GetProperty("revision").GetInt32());
        var contexts = fixture.Services.GetRequiredService<JobContextFactory>(); var sender = new Mail();
        await new IotInspectionMailJob(contexts, sender, fixture.Services.GetRequiredService<EmailOptions>(), NullLogger<IotInspectionMailJob>.Instance)
            .RunAsync(DateTime.UtcNow.AddHours(1), "test:superseded-inspection-mail", default);
        Assert.DoesNotContain(sender.Messages, m => m.MessageId!.Contains(old.ToString(), StringComparison.Ordinal));
        using var verify = await manager.PostAsJsonAsync(url + "/verify", new { }); verify.EnsureSuccessStatusCode();
        using var repair = await manager.PostAsJsonAsync(url + "/follow-up", new { task_kind = "repair" });
        Assert.True(repair.IsSuccessStatusCode, await repair.Content.ReadAsStringAsync());

    }

    [Theory]
    [InlineData("circuit_fault")]
    [InlineData("iot_measurement_fault")]
    public async Task Offline_complete_with_diagnosis_replays_one_receipt_and_one_report(string diagnosis)
    {
        var (wo, faults) = await Seed(1);
        using var engineer = await fixture.FieldEngineerClientAsync();
        var operations = new object[] {
            new { client_op_id = Guid.NewGuid(), op_type = "work_order_start", payload = new { work_order_id = wo } },
            new { client_op_id = Guid.NewGuid(), op_type = "work_order_complete", payload = new {
                work_order_id = wo, report_note = "Đã kiểm tra lỗi mạch tại hiện trường.",
                fault_outcomes = new[] { new { fault_id = faults[0], outcome = "fault_present", diagnosis, diagnosis_note = "Đã kiểm tra thực tế tại tủ điện." } }
            } }
        };
        foreach (var attempt in Enumerable.Range(0,2))
        {
            using var response = await engineer.PostAsJsonAsync("/api/v1/sync/push", new { operations });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Empty(result.GetProperty("conflicts").EnumerateArray()); Assert.Empty(result.GetProperty("rejected").EnumerateArray());
            Assert.Equal(2, result.GetProperty("applied").GetArrayLength());
        }
        var detail = await engineer.GetFromJsonAsync<JsonElement>("/api/v1/work-orders/" + wo);
        Assert.Single(detail.GetProperty("inspection_reports").EnumerateArray());
    }

    [Theory]
    [InlineData("current_drop")]
    [InlineData("current_when_off")]
    [InlineData("voltage_loss")]
    [InlineData("voltage_deviation")]
    public async Task Fault_absent_creates_no_report_or_admin_delivery_and_verifies_as_rejected(string code)
    {
        var (wo, faults) = await Seed(1, code); var url = "/api/v1/work-orders/" + wo;
        using var engineer = await fixture.FieldEngineerClientAsync(); using var manager = await fixture.ManagerClientAsync();
        using var start = await engineer.PostAsJsonAsync(url + "/start", new { }); start.EnsureSuccessStatusCode();
        using var done = await engineer.PostAsJsonAsync(url + "/complete", new { report_note = "Đã kiểm tra, không có sự cố.",
            fault_outcomes = new[] { new { fault_id = faults[0], outcome = "fault_absent" } } });
        Assert.True(done.IsSuccessStatusCode, await done.Content.ReadAsStringAsync());
        Assert.Empty((await done.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inspection_reports").EnumerateArray());
        await fixture.QueryAsync(async db => {
            Assert.False(await db.Set<IotInspectionReport>().IgnoreQueryFilters().AnyAsync(x => x.WorkOrderId == wo));
            Assert.False(await db.Set<Notification>().IgnoreQueryFilters().AnyAsync(n => n.EntityId == wo && db.Set<AppUser>().Any(u => u.UserId == n.RecipientUserId && u.Role == UserRole.SystemAdmin)));
            return true;
        });
        using var verify = await manager.PostAsJsonAsync(url + "/verify", new { }); verify.EnsureSuccessStatusCode();
        var fault = await manager.GetFromJsonAsync<JsonElement>("/api/v1/faults/" + faults[0]); Assert.Equal("rejected", fault.GetProperty("fault_status").GetString());
        using var follow = await manager.PostAsJsonAsync(url + "/follow-up", new { task_kind = "repair" }); Assert.Equal(HttpStatusCode.Conflict, follow.StatusCode);
    }

    [Theory]
    [InlineData("fault_absent", false, true)]
    [InlineData("inconclusive", false, true)]
    [InlineData("fault_absent", true, false)]
    [InlineData("inconclusive", true, false)]
    [InlineData("fault_present", false, false)]
    public async Task Sync_uses_the_same_omission_rules_and_rejects_invalid_payload_without_reports(string outcome, bool attachNull, bool valid)
    {
        var (wo, faults) = await Seed(1); var url = "/api/v1/work-orders/" + wo;
        using var engineer = await fixture.FieldEngineerClientAsync();
        using var start = await engineer.PostAsJsonAsync(url + "/start", new { }); start.EnsureSuccessStatusCode();
        var finding = new Dictionary<string, object?> { ["fault_id"] = faults[0], ["outcome"] = outcome };
        if (attachNull) { finding["diagnosis"] = null; finding["diagnosis_note"] = null; }
        using var response = await engineer.PostAsJsonAsync("/api/v1/sync/push", new { operations = new[] {
            new { client_op_id = Guid.NewGuid(), op_type = "work_order_complete", payload = new {
                work_order_id = wo, report_note = "Đã kiểm tra kết quả tại hiện trường.", fault_outcomes = new[] { finding } } } } });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(result.GetProperty("conflicts").EnumerateArray());
        if (valid) { Assert.Single(result.GetProperty("applied").EnumerateArray()); Assert.Empty(result.GetProperty("rejected").EnumerateArray()); }
        else { Assert.Empty(result.GetProperty("applied").EnumerateArray()); Assert.Equal("VALIDATION_FAILED", Assert.Single(result.GetProperty("rejected").EnumerateArray()).GetProperty("error").GetProperty("code").GetString()); }
        var detail = await engineer.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(valid ? "done" : "in_progress", detail.GetProperty("wo_status").GetString());
        Assert.Empty(detail.GetProperty("inspection_reports").EnumerateArray());
        await fixture.QueryAsync(async db => {
            Assert.False(await db.Set<IotInspectionMail>().IgnoreQueryFilters().AnyAsync(m => db.Set<IotInspectionReport>().IgnoreQueryFilters().Any(r => r.ReportId == m.ReportId && r.WorkOrderId == wo)));
            return true;
        });
    }

    [Fact]
    public async Task Legacy_absent_measurement_report_still_reads_verifies_and_completes_without_rewriting_history()
    {
        var (wo, faults) = await Seed(1); var url = "/api/v1/work-orders/" + wo;
        using var engineer = await fixture.FieldEngineerClientAsync(); using var manager = await fixture.ManagerClientAsync();
        using var admin = await fixture.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        using var start = await engineer.PostAsJsonAsync(url + "/start", new { }); start.EnsureSuccessStatusCode();
        using var done = await engineer.PostAsJsonAsync(url + "/complete", new { report_note = "Đã kiểm tra, IoT đo sai.", fault_outcomes = new[] {
            new { fault_id = faults[0], outcome = "fault_present", diagnosis = "iot_measurement_fault", diagnosis_note = "Đo đối chiếu xác định IoT đo sai." } } });
        done.EnsureSuccessStatusCode();
        var reportId = (await done.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inspection_reports")[0].GetProperty("report_id").GetGuid();
        await fixture.QueryAsync(async db => {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var link = await db.Set<WorkOrderFault>().IgnoreQueryFilters().SingleAsync(l => l.WorkOrderId == wo && l.FaultId == faults[0]);
            link.InspectionOutcome = InspectionOutcome.FaultAbsent; // Fixture emulates a report persisted by the old API.
            await db.SaveChangesAsync(); return true;
        });
        using var verify = await manager.PostAsJsonAsync(url + "/verify", new { }); verify.EnsureSuccessStatusCode();
        using var follow = await manager.PostAsJsonAsync(url + "/follow-up", new { task_kind = "repair", fault_ids = faults }); Assert.Equal(HttpStatusCode.Conflict, follow.StatusCode);
        using var finish = await admin.PostAsJsonAsync(Reports + "/" + reportId + "/complete", new { note = "Đã kiểm tra thiết bị theo báo cáo cũ." }); finish.EnsureSuccessStatusCode();
        var fault = await manager.GetFromJsonAsync<JsonElement>("/api/v1/faults/" + faults[0]); Assert.Equal("resolved", fault.GetProperty("fault_status").GetString());
        var detail = await manager.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal("fault_absent", detail.GetProperty("faults")[0].GetProperty("inspection_outcome").GetString());
        Assert.Equal("iot_measurement_fault", detail.GetProperty("inspection_reports")[0].GetProperty("diagnosis").GetString());
    }

    private async Task<(string WorkOrder, string[] Faults)> Seed(int count, string code = "current_drop")
    {
        var data = await fixture.QueryAsync(async db => {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var faults = Enumerable.Range(0,count).Select(_ => new Fault { CommuneId = fixture.CommuneId,
                FaultType = FaultType.CurrentAnomaly, SourceChannel = SourceChannel.Iot, IotAnomalyCode = code,
                FaultStatus = FaultStatus.Detected, Severity = Severity.Medium, DataSource = DataSource.CalibrationRig,
                Lat = 10.97, Lng = 106.49, DetectedAt = DateTime.UtcNow }).ToArray();
            db.AddRange(faults); await db.SaveChangesAsync();
            var engineer = await db.Set<AppUser>().SingleAsync(u => u.Username == fixture.FieldEngineerUsername);
            return (Ids: faults.Select(f => f.FaultId).ToArray(), Engineer: engineer.UserId);
        });
        using var manager = await fixture.ManagerClientAsync();
        using var response = await manager.PostAsJsonAsync("/api/v1/work-orders", new { task_kind = "inspection", title = "Kiểm tra lỗi điện IoT", fault_ids = data.Ids, assigned_to = data.Engineer });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return ((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("work_order_id").GetString()!, data.Ids);
    }
    private sealed class Mail : IEmailSender
    {
        public List<EmailMessage> Messages { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            Messages.Add(message);
            return Messages.Count(m => m.MessageId == message.MessageId) == 1 ? Task.FromException(new IOException("Temporary mail error")) : Task.CompletedTask;
        }
    }
}
