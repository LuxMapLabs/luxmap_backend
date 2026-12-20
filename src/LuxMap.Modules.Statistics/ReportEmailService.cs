using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Identity.Accounts;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LuxMap.Modules.Statistics;

public enum ReportEmailTarget { Superiors, Self }
public enum ReportEmailStatus { Sent, Failed }
public sealed record ReportEmailRecipient([property: Required] string DisplayName, [property: Required] ReportEmailStatus Status);
public sealed record ReportEmailResult(
    [property: Required] string FileName,
    [property: Required] int SentCount,
    [property: Required] int FailedCount,
    [property: Required] IReadOnlyList<ReportEmailRecipient> Recipients);

public sealed class ReportEmailService(LuxMapDbContext db, ICommuneScopeAccessor scopes, ICurrentActorAccessor actor,
    IEmailSender sender, IAuditTrail audit, TimeProvider clock, ILogger<ReportEmailService> logger)
{
    public const int MaxPdfBytes = 5 * 1024 * 1024;
    public const int MaxRequestBytes = 6 * 1024 * 1024;
    private const string PdfContentType = "application/pdf";
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<ReportEmailResult> SendAsync(IFormFile? file, string? rawTarget, string? segmentId, string? note,
        string? rawFrom, string? rawTo, CancellationToken ct)
    {
        var target = ParseTarget(rawTarget);
        var period = ParsePeriod(rawFrom, rawTo);
        if (note?.Length > 1000) throw Invalid("note", "Lời nhắn tối đa 1000 ký tự.");
        segmentId = segmentId?.Trim();
        if (segmentId is { Length: 0 or > 32 }) throw Invalid("segment_id", "Mã tuyến không hợp lệ.");

        var scope = scopes.Scope;
        if (scope.IsSystemWide || scope.CommuneIds is not [var communeId])
            throw new LuxMapException(ErrorCodes.CommuneForbidden, HttpStatusCode.Forbidden,
                "Tài khoản Quản lý phải được phân công đúng một xã.");
        var assignment = await (from member in db.Set<AppUserCommune>().AsNoTracking()
                                where member.UserId == actor.UserId && member.CommuneId == communeId
                                    && member.User.Role == UserRole.Manager && !member.User.IsLocked
                                    && member.User.PasswordSetAt != null
                                select new
                                {
                                    member.Commune.Name,
                                    Contact = new Contact(member.UserId, member.User.FullName, member.User.Email),
                                }).SingleOrDefaultAsync(ct)
            ?? throw new LuxMapException(ErrorCodes.CommuneForbidden, HttpStatusCode.Forbidden,
                "Tài khoản Quản lý không còn hoạt động trong xã được phân công.");

        var segmentName = segmentId is null ? null : await ResolveSegmentAsync(segmentId, communeId, ct);
        var pdf = await ReadPdfAsync(file, ct);
        var recipients = target == ReportEmailTarget.Self
            ? [assignment.Contact]
            : await db.Set<AppUserCommune>().AsNoTracking()
                .Where(member => member.CommuneId == communeId && member.User.Role == UserRole.Superior
                    && !member.User.IsLocked && member.User.PasswordSetAt != null)
                .OrderBy(member => member.User.FullName).ThenBy(member => member.UserId)
                .Select(member => new Contact(member.UserId, member.User.FullName, member.User.Email))
                .ToArrayAsync(ct);
        if (recipients.Length == 0)
            throw new LuxMapException(ErrorCodes.NoReportRecipient, HttpStatusCode.Conflict,
                "Xã chưa có tài khoản cấp trên đang hoạt động.");

        var now = clock.GetUtcNow();
        var local = now.ToOffset(VietnamOffset);
        var fileName = FormattableString.Invariant($"bao-cao-dashboard-{communeId}-{local:yyyyMMdd-HHmm}.pdf");
        var attachment = new EmailAttachment(fileName, PdfContentType, pdf);
        var replyTo = target == ReportEmailTarget.Superiors ? assignment.Contact.Email : null;
        var mail = ReportEmailTemplate.Render(assignment.Contact.FullName, assignment.Name, segmentName, note, local, period);
        var results = new List<ReportEmailRecipient>(recipients.Length);
        var attempted = 0;
        var sent = 0;
        try
        {
            foreach (var recipient in recipients)
            {
                ct.ThrowIfCancellationRequested();
                attempted++;
                var status = ReportEmailStatus.Failed;
                try
                {
                    await sender.SendAsync(new(recipient.Email, recipient.FullName, mail.Subject, mail.Text, mail.Html)
                    {
                        ReplyToAddress = replyTo,
                        Attachments = [attachment],
                    }, ct);
                    status = ReportEmailStatus.Sent;
                    sent++;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    // SMTP exceptions may contain recipient addresses or server replies.
                    logger.LogWarning("Dashboard report mail failed ({ErrorType})", ex.GetType().Name);
                }
                results.Add(new(recipient.FullName, status));
            }
        }
        finally
        {
            if (attempted > 0)
            {
                audit.Record(new(now.UtcDateTime, AuditActorKind.User, assignment.Contact.UserId, UserRole.Manager,
                    communeId, AuditEntityType.DashboardReport, Guid.NewGuid().ToString("D"), AuditAction.Reported, null,
                    new
                    {
                        target,
                        segmentId,
                        from = period?.From,
                        to = period?.To,
                        recipientCount = recipients.Length,
                        sentCount = sent,
                        failedCount = results.Count - sent,
                        unknownCount = attempted - results.Count,
                        notAttemptedCount = recipients.Length - attempted,
                        superiorUserIds = target == ReportEmailTarget.Superiors
                            ? recipients.Take(attempted).Select(recipient => recipient.UserId).ToArray()
                            : [],
                        sizeBytes = pdf.Length,
                        sha256 = Convert.ToHexStringLower(SHA256.HashData(pdf)),
                    }));
                await db.SaveChangesAsync(CancellationToken.None);
            }
        }

        if (sent == 0)
            throw new LuxMapException(ErrorCodes.MailSendFailed, HttpStatusCode.BadGateway,
                "Không gửi được báo cáo qua máy chủ email.");
        return new(fileName, sent, results.Count - sent, results);
    }

    private async Task<string> ResolveSegmentAsync(string segmentId, string communeId, CancellationToken ct)
    {
        var name = await db.Set<RoadSegment>().Where(s => s.SegmentId == segmentId && s.CommuneId == communeId)
            .Select(s => s.SegmentName).SingleOrDefaultAsync(ct);
        if (name is not null) return name;

        // The report contract distinguishes missing and foreign IDs. Only query existence unscoped.
        var exists = await db.Set<RoadSegment>().IgnoreQueryFilters()
            .AnyAsync(s => s.SegmentId == segmentId, ct);
        throw new LuxMapException(exists ? ErrorCodes.SegmentNotAccessible : ErrorCodes.SegmentNotFound,
            exists ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound,
            exists ? "Tuyến không thuộc xã của người gửi." : "Không tìm thấy tuyến.",
            new Dictionary<string, object?> { ["field"] = "segment_id" });
    }

    /// <summary>The report's nights, both or neither.</summary>
    private static (DateOnly From, DateOnly To)? ParsePeriod(string? from, string? to)
    {
        if (string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(to)) return null;
        DateOnly Night(string? raw, string field) => DateOnly.TryParseExact(raw?.Trim(), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var night)
            ? night : throw Invalid(field, "Cần cả from và to dạng YYYY-MM-DD.");
        var period = (From: Night(from, "from"), To: Night(to, "to"));
        NightRange.RequireOrdered(period.From, period.To);
        return period;
    }

    private static ReportEmailTarget ParseTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Contains(','))
            throw Invalid("target", "Chọn superiors hoặc self.");
        try { return WireEnum.Parse<ReportEmailTarget>(target, "target"); }
        catch (LuxMapException ex) when (ex.Code == ErrorCodes.ValidationFailed)
        {
            throw Invalid("target", "Chọn superiors hoặc self.");
        }
    }

    private static async Task<byte[]> ReadPdfAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) throw Invalid("file", "Cần một file PDF có nội dung.");
        if (file.Length > MaxPdfBytes)
            throw new LuxMapException(ErrorCodes.ReportFileTooLarge, HttpStatusCode.RequestEntityTooLarge,
                "File báo cáo vượt quá 5 MiB.",
                new Dictionary<string, object?> { ["field"] = "file", ["max_bytes"] = MaxPdfBytes });

        if (!MediaTypeHeaderValue.TryParse(file.ContentType, out var contentType)
            || !string.Equals(contentType.MediaType, PdfContentType, StringComparison.OrdinalIgnoreCase))
            throw NotPdf();

        await using var input = file.OpenReadStream();
        var pdf = new byte[(int)file.Length];
        await input.ReadExactlyAsync(pdf, ct);
        if (!pdf.AsSpan().StartsWith("%PDF-"u8)) throw NotPdf();
        return pdf;
    }

    private static LuxMapException NotPdf() => new(ErrorCodes.UnsupportedMediaType, HttpStatusCode.UnsupportedMediaType,
        "File phải có Content-Type application/pdf và bắt đầu bằng %PDF-.",
        new Dictionary<string, object?> { ["field"] = "file" });

    internal static LuxMapException Invalid(string field, string message) =>
        new(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest, message,
            new Dictionary<string, object?> { ["field"] = field });

    private sealed record Contact(string UserId, string FullName, string Email);
}
