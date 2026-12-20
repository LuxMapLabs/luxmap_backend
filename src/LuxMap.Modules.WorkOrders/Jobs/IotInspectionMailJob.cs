using LuxMap.Modules.Identity.Accounts;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LuxMap.Modules.WorkOrders.Jobs;

public sealed class IotInspectionMailJob(JobContextFactory contexts, IEmailSender sender, EmailOptions options,
    ILogger<IotInspectionMailJob> log) : IScheduledJob
{
    public string Name => "iot_inspection_mail";
    public TimeSpan Interval => TimeSpan.FromSeconds(15);
    public async Task RunAsync(DateTime now, string correlationId, CancellationToken ct)
    {
        await using var scan = contexts.Unscoped();
        var pending = await scan.Set<IotInspectionMail>().IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.NextAttemptAt <= now).OrderBy(m => m.NextAttemptAt).ThenBy(m => m.ReportId).ThenBy(m => m.RecipientId)
            .Take(20).Select(m => new { m.ReportId, m.RecipientId, m.CommuneId }).ToArrayAsync(ct);
        foreach (var item in pending)
        {
            await using var db = contexts.Open(item.CommuneId);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM iot_inspection_mail WHERE report_id = {item.ReportId} AND recipient_id = {item.RecipientId} FOR UPDATE", ct);
            var mail = await db.Set<IotInspectionMail>().SingleAsync(m => m.ReportId == item.ReportId && m.RecipientId == item.RecipientId, ct);
            if (mail.NextAttemptAt is not { } due || due > now) continue;
            var report = await db.Set<IotInspectionReport>().AsNoTracking().SingleAsync(r => r.ReportId == item.ReportId, ct);
            var admin = await db.Set<AppUser>().AsNoTracking().SingleOrDefaultAsync(u => u.UserId == item.RecipientId &&
                u.Role == UserRole.SystemAdmin && !u.IsLocked && u.PasswordSetAt != null, ct);
            mail.NextAttemptAt = null;
            if (report.SupersededAt == null && report.AdminReportedAt != null && report.CompletedAt == null && admin != null)
            {
                mail.Attempts++;
                var body = $"Manager đã chuyển báo cáo IoT đo sai.\nPhiếu: {report.WorkOrderId}\nSự cố: {report.FaultId} ({report.AnomalyCode})\nNode: {report.NodeId}\nMạch: {report.FeederId}\nTủ: {report.CabinetId}\nKỹ sư: {report.ReportedBy}\nManager: {report.AdminReportedBy}\nGhi chú Manager: {report.AdminReportNote}\nKết luận: {report.DiagnosisNote}";
                var link = new Uri(options.WebAppBaseUrl, $"/admin/iot-bridge?inspection_report={report.ReportId}");
                var (subject, text, html) = AccountMailTemplate.RenderHardwareFault(admin.FullName, report.FaultId, body, link);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(15));
                try
                {
                    await sender.SendAsync(new EmailMessage(admin.Email, admin.FullName, subject, text, html)
                        { MessageId = $"iot-inspection.{report.ReportId}.{item.RecipientId}@{options.WebAppBaseUrl.IdnHost}" }, deadline.Token);
                    mail.SentAt = UtcMicrosecondClock.UtcNow();
                }
                catch (Exception error) when (!ct.IsCancellationRequested)
                {
                    log.LogWarning("IoT inspection mail {ReportId}, attempt {Attempt}: {ErrorType}", report.ReportId, mail.Attempts, error.GetType().Name);
                    if (mail.Attempts < 3) mail.NextAttemptAt = now.AddMinutes(mail.Attempts);
                }
            }
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
    }
}
