using LuxMap.Modules.Assets.Warranty;
using LuxMap.Modules.Identity.Accounts;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.WorkOrders;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace LuxMap.Modules.Statistics;

/// <summary>Sends queued report mails, one recipient per transaction, up to three attempts.</summary>
public sealed class ReportDeliveryJob(JobContextFactory contexts, IEmailSender sender, EmailOptions options,
    ILogger<ReportDeliveryJob> log) : IScheduledJob
{
    private const int MaxAttempts = 3;

    public string Name => "report_mail_delivery";
    public TimeSpan Interval => TimeSpan.FromSeconds(3);

    public async Task RunAsync(DateTime now, string correlationId, CancellationToken ct)
    {
        await using var scan = contexts.Unscoped();
        var pending = await scan.Set<ReportDelivery>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.NextAttemptAt <= now).OrderBy(x => x.NextAttemptAt)
            .ThenBy(x => x.DispatchId).ThenBy(x => x.RecipientUserId).Take(20)
            .Select(x => new { x.DispatchId, x.RecipientUserId, x.CommuneId }).ToListAsync(ct);
        foreach (var candidate in pending)
            await DeliverAsync(candidate.DispatchId, candidate.RecipientUserId, candidate.CommuneId, now, ct);
    }

    private async Task DeliverAsync(Guid dispatchId, string recipientId, string communeId, DateTime now, CancellationToken ct)
    {
        await using var db = contexts.Open(communeId);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // The dispatch row serializes its deliveries, so the last one to finish can drop the attachment.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM report_dispatch WHERE dispatch_id = {dispatchId} AND commune_id = {communeId} FOR UPDATE", ct);
        var delivery = await db.Set<ReportDelivery>().SingleAsync(
            x => x.DispatchId == dispatchId && x.RecipientUserId == recipientId, ct);
        if (delivery.NextAttemptAt is not { } due || due > now) return;
        var dispatch = await db.Set<ReportDispatch>().SingleAsync(x => x.DispatchId == dispatchId, ct);

        // Still assigned and active: the content is commune data, and it may have waited in the queue.
        var recipient = await db.Set<AppUserCommune>().AsNoTracking()
            .Where(m => m.UserId == recipientId && m.CommuneId == communeId && !m.User.IsLocked && m.User.PasswordSetAt != null
                && (m.User.Role == UserRole.Superior || m.User.Role == UserRole.Manager))
            .Select(m => new { m.User.FullName, m.User.Email }).SingleOrDefaultAsync(ct);
        delivery.NextAttemptAt = null;
        if (recipient is not null)
        {
            delivery.Attempts++;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                await sender.SendAsync(new EmailMessage(recipient.Email, recipient.FullName,
                    dispatch.Subject, dispatch.BodyText, dispatch.BodyHtml)
                {
                    ReplyToAddress = dispatch.ReplyToAddress,
                    MessageId = $"report.{dispatchId:N}.{recipientId}@{options.WebAppBaseUrl.IdnHost}",
                    Attachments = dispatch is { Pdf: { } pdf, FileName: { } name }
                        ? [new EmailAttachment(name, "application/pdf", pdf)]
                        : [],
                }, deadline.Token);
                delivery.SentAt = UtcMicrosecondClock.UtcNow();
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                // SMTP exceptions may contain recipient addresses or server replies.
                log.LogWarning("Report mail {DispatchId}, attempt {Attempt} failed ({FailureType})",
                    dispatchId, delivery.Attempts, error.GetType().Name);
                if (delivery.Attempts < MaxAttempts) delivery.NextAttemptAt = now.AddMinutes(delivery.Attempts);
            }
        }

        if (delivery.NextAttemptAt is null && !await db.Set<ReportDelivery>().AnyAsync(
                x => x.DispatchId == dispatchId && x.RecipientUserId != recipientId && x.NextAttemptAt != null, ct))
            dispatch.Pdf = null;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

/// <summary>Queues the weekly and monthly report mails that are due (see <see cref="ReportCalendar"/>).</summary>
public sealed class ReportScheduleJob(JobContextFactory contexts, EmailOptions options, WorkOrderAgendaOptions nights,
    TimeProvider clock, WarrantyCalendar warranty, ILogger<ReportScheduleJob> log) : IScheduledJob
{
    public string Name => "report_mail_schedule";
    public TimeSpan Interval => TimeSpan.FromMinutes(5);

    public async Task RunAsync(DateTime now, string correlationId, CancellationToken ct)
    {
        await using var scan = contexts.Unscoped();
        var communes = await scan.Set<ReportSchedule>().IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.WeeklyEnabledAt != null || s.MonthlyEnabledAt != null)
            .Select(s => s.CommuneId).ToListAsync(ct);
        foreach (var communeId in communes)
        {
            foreach (var kind in new[] { ReportDispatchKind.Weekly, ReportDispatchKind.Monthly })
            {
                try
                {
                    await QueueAsync(communeId, kind, now, correlationId, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception error)
                {
                    log.LogError(error, "Scheduled report for {Commune} could not be queued ({Correlation}).", communeId, correlationId);
                }
            }
        }
    }

    private async Task QueueAsync(string communeId, ReportDispatchKind kind, DateTime now, string correlationId, CancellationToken ct)
    {
        await using var db = contexts.Open(communeId);
        var schedule = await db.Set<ReportSchedule>().AsNoTracking().SingleAsync(s => s.CommuneId == communeId, ct);
        var enabledAt = kind == ReportDispatchKind.Weekly ? schedule.WeeklyEnabledAt : schedule.MonthlyEnabledAt;
        var (due, from, to) = ReportCalendar.Latest(kind, new DateTimeOffset(now), nights.Zone());
        if (enabledAt is null || due <= enabledAt) return;
        if (await db.Set<ReportDispatch>().AnyAsync(d => d.CommuneId == communeId && d.Kind == kind && d.PeriodFrom == from, ct))
            return;

        var recipients = await ReportEmailService.SuperiorsAsync(db, communeId, ct);
        if (recipients.Length == 0)
        {
            log.LogWarning("Scheduled report for {Commune} has no active superior.", communeId);
            return;
        }
        var name = await db.Set<AdministrativeUnit>().Where(u => u.CommuneId == communeId).Select(u => u.Name).SingleAsync(ct);
        var author = await db.Set<AppUserCommune>().AsNoTracking()
            .Where(m => m.UserId == schedule.UpdatedByUserId && m.CommuneId == communeId
                && m.User.Role == UserRole.Manager && !m.User.IsLocked)
            .Select(m => new { m.User.FullName, m.User.Email }).SingleOrDefaultAsync(ct);
        var summary = await ReportSummary.LoadAsync(db, nights, clock, warranty, communeId, null, from, to, ct);
        var rendered = ReportEmailTemplate.Render(kind, author?.FullName, name, null, null,
            TimeZoneInfo.ConvertTime(new DateTimeOffset(now), nights.Zone()), from, to, summary, hasPdf: false,
            new Uri(options.WebAppBaseUrl, "/dashboard"));

        var dispatch = new ReportDispatch
        {
            DispatchId = Guid.NewGuid(), CommuneId = communeId, Kind = kind, PeriodFrom = from, PeriodTo = to,
            CreatedAt = now, Subject = rendered.Subject, BodyText = rendered.Text, BodyHtml = rendered.Html,
            ReplyToAddress = author?.Email,
        };
        db.Add(dispatch);
        db.AddRange(recipients.Select(r => new ReportDelivery
        {
            DispatchId = dispatch.DispatchId, RecipientUserId = r.UserId, CommuneId = communeId, NextAttemptAt = now,
        }));
        JobContextFactory.AuditFor(db, correlationId).Record(new(now, AuditActorKind.System, null, null, communeId,
            AuditEntityType.DashboardReport, dispatch.DispatchId.ToString("D"), AuditAction.Reported, null,
            new { kind, from, to, superiorUserIds = recipients.Select(r => r.UserId).ToArray() }));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ReportDispatchConfiguration.ScheduledPeriodIndex })
        {
            // Another run queued the same period.
        }
    }
}
