using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Accounts;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LuxMap.Modules.Faults;

public sealed class FaultAdminEmailJob(JobContextFactory contexts, IEmailSender sender, EmailOptions options,
    ILogger<FaultAdminEmailJob> log) : IScheduledJob
{
    public string Name => "fault_admin_email";
    public TimeSpan Interval => TimeSpan.FromSeconds(15);

    public async Task RunAsync(DateTime now, string correlationId, CancellationToken ct)
    {
        await using var scan = contexts.Unscoped();
        var pending = await scan.Set<FaultAdminDelivery>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.NextAttemptAt <= now).OrderBy(x => x.NextAttemptAt)
            .ThenBy(x => x.FaultId).ThenBy(x => x.RecipientUserId).Take(20)
            .Select(x => new { x.FaultId, x.RecipientUserId, x.CommuneId }).ToListAsync(ct);
        foreach (var candidate in pending)
            await DeliverAsync(candidate.FaultId, candidate.RecipientUserId, candidate.CommuneId, now, ct);
    }

    private async Task DeliverAsync(string faultId, string recipientId, string communeId, DateTime now, CancellationToken ct)
    {
        await using var db = contexts.Open(communeId);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialize attempts even if the job lease expires while SMTP is in flight.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT 1 FROM fault_admin_delivery
            WHERE fault_id = {faultId} AND recipient_user_id = {recipientId} AND commune_id = {communeId}
            FOR UPDATE
            """, ct);
        var delivery = await db.Set<FaultAdminDelivery>().SingleAsync(
            x => x.FaultId == faultId && x.RecipientUserId == recipientId, ct);
        if (delivery.NextAttemptAt is not { } due || due > now) return;

        var admin = await db.Set<AppUser>().AsNoTracking().SingleOrDefaultAsync(u => u.UserId == recipientId &&
            u.Role == UserRole.SystemAdmin && !u.IsLocked && u.PasswordSetAt != null, ct);
        delivery.NextAttemptAt = null;
        if (admin is not null)
        {
            delivery.Attempts++;
            var link = new Uri(options.WebAppBaseUrl, $"/admin/iot-bridge?fault={Uri.EscapeDataString(faultId)}");
            var (subject, text, html) = AccountMailTemplate.RenderHardwareFault(admin.FullName, faultId, delivery.Body, link);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                await sender.SendAsync(new EmailMessage(admin.Email, admin.FullName, subject, text, html)
                {
                    MessageId = $"fault-admin.{faultId}.{recipientId}@{options.WebAppBaseUrl.IdnHost}",
                }, deadline.Token);
                delivery.SentAt = UtcMicrosecondClock.UtcNow();
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Fault report email for {FaultId} and recipient {RecipientId}, attempt {Attempt}: {FailureType}",
                    faultId, recipientId, delivery.Attempts, error.GetType().Name);
                if (delivery.Attempts < 3) delivery.NextAttemptAt = now.AddMinutes(delivery.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
