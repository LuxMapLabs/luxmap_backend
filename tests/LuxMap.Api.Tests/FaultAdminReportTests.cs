using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Accounts;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class FaultAdminReportTests(AssetImportFixture fixture)
{
    [Fact]
    public async Task Hardware_report_is_scoped_and_idempotent_and_mail_retries_without_another_notice()
    {
        var contexts = fixture.Services.GetRequiredService<JobContextFactory>();
        var hardware = await Seed("ina226_unavailable", FaultType.IotHardwareFault);
        var electrical = await Seed("current_drop", FaultType.CurrentAnomaly);
        var closed = await Seed("bh1750_unavailable", FaultType.IotHardwareFault, FaultStatus.Rejected);

        using var manager = await fixture.ManagerClientAsync();
        using var foreign = await fixture.ForeignCommuneClientAsync();
        using var admin = await fixture.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        var body = new { note = "Đã kiểm tra <module>." };
        using var outOfScope = await foreign.PostAsJsonAsync(Path(hardware), body);
        Assert.True(outOfScope.StatusCode == HttpStatusCode.NotFound, await outOfScope.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(Path(hardware), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(Path(electrical), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(Path(closed), body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await manager.PostAsJsonAsync(Path(hardware), new { note = new string('x', 501) })).StatusCode);

        var responses = await Task.WhenAll(
            manager.PostAsJsonAsync(Path(hardware), body), manager.PostAsJsonAsync(Path(hardware), body));
        var reports = new List<FaultAdminReportResult>();
        foreach (var response in responses)
        {
            using (response)
            {
                response.EnsureSuccessStatusCode();
                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal(hardware, result.GetProperty("fault_id").GetString());
                Assert.Equal("queued", result.GetProperty("email_status").GetString());
                reports.Add(new(hardware, result.GetProperty("reported_to_admin_at").GetDateTime(),
                    result.GetProperty("notification_count").GetInt32(), "queued"));
            }
        }
        Assert.Equal(reports[0], reports[1]);
        Assert.True(reports[0].NotificationCount >= 1);
        await CheckNoticeAsync();
        using var storedFault = await admin.GetAsync($"/api/v1/faults/{hardware}");
        storedFault.EnsureSuccessStatusCode();
        Assert.Equal("detected", (await storedFault.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("fault_status").GetString());

        await using (var db = contexts.Open(fixture.CommuneId))
        {
            Assert.Single(await db.Set<AuditEvent>().AsNoTracking().Where(a => a.EntityId == hardware &&
                a.Action == AuditAction.DetailsChanged).ToListAsync());
        }

        var mail = new FlakyEmailSender();
        var job = new FaultAdminEmailJob(contexts, mail, fixture.Services.GetRequiredService<EmailOptions>(),
            NullLogger<FaultAdminEmailJob>.Instance);
        var now = DateTime.UtcNow;
        await job.RunAsync(now, "test:mail", default);
        Assert.Equal(reports[0].NotificationCount, mail.Attempts.Count);
        await CheckNoticeAsync();
        await job.RunAsync(now.AddSeconds(30), "test:mail", default);
        Assert.Equal(reports[0].NotificationCount, mail.Attempts.Count);
        await job.RunAsync(now.AddMinutes(1), "test:mail", default);
        Assert.Equal(reports[0].NotificationCount + 1, mail.Attempts.Count);
        Assert.Equal(mail.Attempts[0].MessageId, mail.Attempts[^1].MessageId);
        Assert.Contains("ina226_unavailable", mail.Attempts[^1].Body);
        Assert.Contains($"admin/iot-bridge?fault={hardware}", mail.Attempts[^1].Body);
        Assert.Contains("&lt;module&gt;", mail.Attempts[^1].HtmlBody);
        await job.RunAsync(now.AddMinutes(5), "test:mail", default);
        Assert.Equal(reports[0].NotificationCount + 1, mail.Attempts.Count);
        using var sent = await manager.PostAsJsonAsync(Path(hardware), new { });
        sent.EnsureSuccessStatusCode();
        Assert.Equal("sent", (await sent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("email_status").GetString());
        await CheckNoticeAsync();

        var completionPath = $"/api/v1/faults/{hardware}/complete-admin-report";
        using var forbidden = await manager.PostAsJsonAsync(completionPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var completion = new { note = "Đã thay INA226." };
        foreach (var attempt in Enumerable.Range(0, 2))
        {
            using var response = await admin.PostAsJsonAsync(completionPath, completion);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("completed", json.GetProperty("status").GetString());
        }
        var detail = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/faults/{hardware}");
        Assert.Equal("resolved", detail.GetProperty("fault_status").GetString());
        var report = detail.GetProperty("admin_report");
        Assert.Equal("completed", report.GetProperty("status").GetString());
        Assert.Equal("Đã thay INA226.", report.GetProperty("completion_note").GetString());
        var managerNotices = await manager.GetFromJsonAsync<JsonElement>("/api/v1/notifications?page_size=50");
        Assert.Single(managerNotices.GetProperty("items").EnumerateArray(),
            x => x.GetProperty("entity_id").GetString() == hardware);

        async Task CheckNoticeAsync()
        {
            var notices = await admin.GetFromJsonAsync<JsonElement>("/api/v1/notifications?page_size=50");
            var item = Assert.Single(notices.GetProperty("items").EnumerateArray(),
                x => x.GetProperty("entity_id").GetString() == hardware);
            Assert.Equal("fault_reported", item.GetProperty("type").GetString());
            Assert.Equal("fault", item.GetProperty("entity_type").GetString());
        }

        async Task<string> Seed(string code, FaultType type, FaultStatus status = FaultStatus.Detected)
        {
            await using var db = contexts.Open(fixture.CommuneId);
            using var seed = db.EnterUnscopedSystemWriteBackdoor();
            var at = DateTime.UtcNow;
            var fault = new Fault { CommuneId = fixture.CommuneId, SourceChannel = SourceChannel.Iot,
                DataSource = DataSource.CalibrationRig, IotAnomalyCode = code, FaultType = type,
                FaultStatus = status, Severity = Severity.Medium, Lat = 10.97, Lng = 106.49,
                DetectedAt = at, CreatedAt = at, UpdatedAt = at };
            db.Add(fault);
            await db.SaveChangesAsync();
            return fault.FaultId;
        }
    }

    private static string Path(string id) => $"/api/v1/faults/{id}/report-to-admin";

    private sealed class FlakyEmailSender : IEmailSender
    {
        public List<EmailMessage> Attempts { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            Attempts.Add(message);
            return Attempts.Count == 1 ? Task.FromException(new IOException("SMTP timeout")) : Task.CompletedTask;
        }
    }
}
