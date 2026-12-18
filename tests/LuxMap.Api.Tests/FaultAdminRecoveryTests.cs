using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Accounts;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class FaultAdminRecoveryTests(AssetImportFixture fixture)
{
    [Theory]
    [InlineData(FaultStatus.Detected, "ina226_unavailable", FaultType.IotHardwareFault)]
    [InlineData(FaultStatus.Confirmed, "bh1750_read_failed", FaultType.IotHardwareFault)]
    [InlineData(FaultStatus.InProgress, "microsd_unavailable", FaultType.IotHardwareFault)]
    [InlineData(FaultStatus.Detected, "telemetry_stale", FaultType.NodeOffline)]
    [InlineData(FaultStatus.Rejected, "ina226_unavailable", FaultType.IotHardwareFault)]
    [InlineData(FaultStatus.Rejected, "telemetry_stale", FaultType.NodeOffline)]
    public async Task Recovered_hardware_is_reported_once_and_can_be_completed_without_losing_recovery(
        FaultStatus status, string code, FaultType type)
    {
        var (id, recovered) = await Seed(status, code, type, engineRejected: status == FaultStatus.Rejected);
        using var manager = await fixture.ManagerClientAsync();
        using var admin = await fixture.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        using var foreign = await fixture.ForeignCommuneClientAsync();
        var url = $"/api/v1/faults/{id}/report-to-admin";
        using var denied = await foreign.PostAsJsonAsync(url, new { }); Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        var requests = await Task.WhenAll(manager.PostAsJsonAsync(url, new { note = "Kiểm tra dù đã tự phục hồi." }),
            manager.PostAsJsonAsync(url, new { note = "Kiểm tra dù đã tự phục hồi." }));
        var reports = new List<JsonElement>();
        foreach (var response in requests)
        {
            using (response) { Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync()); reports.Add(await response.Content.ReadFromJsonAsync<JsonElement>()); }
        }
        Assert.Equal(reports[0].GetProperty("reported_to_admin_at").GetDateTime(), reports[1].GetProperty("reported_to_admin_at").GetDateTime());
        var detail = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/faults/{id}");
        Assert.Equal(status switch { FaultStatus.Detected => "detected", FaultStatus.Confirmed => "confirmed", FaultStatus.InProgress => "in_progress", _ => "rejected" }, detail.GetProperty("fault_status").GetString());
        Assert.Equal(recovered, detail.GetProperty("recovered_at").GetDateTime());
        Assert.Equal("reported", detail.GetProperty("admin_report").GetProperty("status").GetString());
        var contexts = fixture.Services.GetRequiredService<JobContextFactory>();
        await using (var db = contexts.Open(fixture.CommuneId))
        {
            var notices = await db.Set<Notification>().AsNoTracking().Where(n => n.EntityId == id).ToListAsync();
            Assert.Equal(reports[0].GetProperty("notification_count").GetInt32(), notices.Count);
            Assert.Equal(notices.Count, notices.Select(n => n.RecipientUserId).Distinct().Count());
            Assert.All(notices, n => { Assert.Contains("đã tự phục hồi", n.Body); Assert.Contains("Phục hồi:", n.Body); });
            Assert.Single(await db.Set<AuditEvent>().AsNoTracking().Where(a => a.EntityId == id && a.Action == AuditAction.DetailsChanged).ToListAsync());
        }
        var sender = new CaptureEmailSender();
        var job = new FaultAdminEmailJob(contexts, sender, fixture.Services.GetRequiredService<EmailOptions>(), NullLogger<FaultAdminEmailJob>.Instance);
        await job.RunAsync(DateTime.UtcNow.AddMinutes(10), "test:recovered-admin-mail", default);
        var emails = sender.Messages.Where(m => m.Body.Contains(id, StringComparison.Ordinal)).ToList();
        Assert.Equal(reports[0].GetProperty("notification_count").GetInt32(), emails.Count);
        Assert.All(emails, m => { Assert.Contains("đã tự phục hồi", m.Body); Assert.Contains("Phục hồi:", m.Body); });
        using var completed = await admin.PostAsJsonAsync($"/api/v1/faults/{id}/complete-admin-report", new { note = "Đã kiểm tra phần cứng." });
        Assert.True(completed.IsSuccessStatusCode, await completed.Content.ReadAsStringAsync());
        detail = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/faults/{id}");
        Assert.Equal("completed", detail.GetProperty("admin_report").GetProperty("status").GetString());
        Assert.Equal(recovered, detail.GetProperty("recovered_at").GetDateTime());
        Assert.Equal(status == FaultStatus.Rejected ? "rejected" : "resolved", detail.GetProperty("fault_status").GetString());
        using var repeated = await manager.PostAsJsonAsync(url, new { note = "Không gửi lại" });
        Assert.True(repeated.IsSuccessStatusCode, await repeated.Content.ReadAsStringAsync());
        Assert.Equal(reports[0].GetProperty("reported_to_admin_at").GetDateTime(), (await repeated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reported_to_admin_at").GetDateTime());
        await job.RunAsync(DateTime.UtcNow.AddMinutes(20), "test:recovered-admin-mail-repeat", default);
        Assert.Equal(emails.Count, sender.Messages.Count(m => m.Body.Contains(id, StringComparison.Ordinal)));
        var noticesToManager = await manager.GetFromJsonAsync<JsonElement>("/api/v1/notifications?page_size=200");
        Assert.Single(noticesToManager.GetProperty("items").EnumerateArray(), n => n.GetProperty("entity_id").GetString() == id);
    }

    [Fact]
    public async Task Recovery_does_not_override_a_human_rejection_or_allow_unproven_legacy_rejection()
    {
        var (manual, _) = await Seed(FaultStatus.Detected, "ina226_read_failed", FaultType.IotHardwareFault);
        using var manager = await fixture.ManagerClientAsync();
        using var rejected = await manager.PatchAsJsonAsync($"/api/v1/faults/{manual}", new { fault_status = "rejected", note = "Báo sai, đã kiểm tra." });
        Assert.True(rejected.IsSuccessStatusCode, await rejected.Content.ReadAsStringAsync());
        using var refused = await manager.PostAsJsonAsync($"/api/v1/faults/{manual}/report-to-admin", new { });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var contexts = fixture.Services.GetRequiredService<JobContextFactory>();
        await using (var db = contexts.Open(fixture.CommuneId))
        using (db.EnterUnscopedSystemWriteBackdoor())
        {
            var fault = await db.Set<Fault>().SingleAsync(f => f.FaultId == manual);
            fault.ConfirmedBy = null; // Simulate legacy data with a lost reviewer pointer; human audit still wins.
            db.Add(new AuditEvent { OccurredAt = DateTime.UtcNow, ActorKind = AuditActorKind.Iot, EntityType = AuditEntityType.Fault,
                EntityId = manual, CommuneId = fixture.CommuneId, Action = AuditAction.Rejected, AfterState = JsonSerializer.Serialize(new { fault_status = "rejected" }), CorrelationId = "test:legacy-engine-and-human" });
            await db.SaveChangesAsync();
        }
        using var stillRefused = await manager.PostAsJsonAsync($"/api/v1/faults/{manual}/report-to-admin", new { });
        Assert.Equal(HttpStatusCode.Conflict, stillRefused.StatusCode);
        var (unproven, _) = await Seed(FaultStatus.Rejected, "bh1750_unavailable", FaultType.IotHardwareFault);
        using var denied = await manager.PostAsJsonAsync($"/api/v1/faults/{unproven}/report-to-admin", new { });
        Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        foreach (var status in new[] { FaultStatus.Resolved, FaultStatus.Verified })
        {
            var (id, _) = await Seed(status, "ina226_read_failed", FaultType.IotHardwareFault);
            using var closed = await manager.PostAsJsonAsync($"/api/v1/faults/{id}/report-to-admin", new { });
            Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        }
    }

    private async Task<(string Id, DateTime Recovered)> Seed(FaultStatus status, string code, FaultType type, bool engineRejected = false)
    {
        var contexts = fixture.Services.GetRequiredService<JobContextFactory>();
        await using var db = contexts.Open(fixture.CommuneId);
        using var seed = db.EnterUnscopedSystemWriteBackdoor();
        var now = UtcMicrosecondClock.UtcNow();
        var recovered = now.AddMinutes(-1);
        var fault = new Fault { CommuneId = fixture.CommuneId, SourceChannel = SourceChannel.Iot,
            DataSource = DataSource.CalibrationRig, IotAnomalyCode = code, FaultType = type, FaultStatus = status,
            Severity = Severity.Medium, Lat = 10.97, Lng = 106.49, DetectedAt = now.AddMinutes(-10),
            CreatedAt = now.AddMinutes(-10), UpdatedAt = recovered, RecoveredAt = recovered };
        db.Add(fault); await db.SaveChangesAsync();
        if (engineRejected)
        {
            db.Add(new AuditEvent { OccurredAt = recovered, ActorKind = AuditActorKind.Iot, EntityType = AuditEntityType.Fault,
                EntityId = fault.FaultId, CommuneId = fixture.CommuneId, Action = AuditAction.Rejected, AfterState = JsonSerializer.Serialize(new { fault_status = "rejected" }),
                CorrelationId = "test:auto-recovery-rejection", Note = "Thiết bị đã tự phục hồi." });
            await db.SaveChangesAsync();
        }
        return (fault.FaultId, recovered);
    }

    private sealed class CaptureEmailSender : IEmailSender
    {
        public List<EmailMessage> Messages { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct) { Messages.Add(message); return Task.CompletedTask; }
    }
}

