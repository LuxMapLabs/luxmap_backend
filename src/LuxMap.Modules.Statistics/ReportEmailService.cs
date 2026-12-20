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
using LuxMap.Modules.Assets.Warranty;
using LuxMap.Modules.WorkOrders;
using LuxMap.Shared.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Statistics;

public enum ReportEmailTarget { Superiors, Self }
public enum ReportEmailStatus { Pending, Sent, Failed }
public sealed record ReportEmailRecipient([property: Required] string DisplayName, [property: Required] ReportEmailStatus Status);
public sealed record ReportEmailResult(
    [property: Required] Guid DispatchId,
    string? FileName,
    [property: Required] int SentCount,
    [property: Required] int FailedCount,
    [property: Required] int PendingCount,
    [property: Required] IReadOnlyList<ReportEmailRecipient> Recipients);

public sealed class ReportEmailService(LuxMapDbContext db, ICommuneScopeAccessor scopes, ICurrentActorAccessor actor,
    IAuditTrail audit, TimeProvider clock, WorkOrderAgendaOptions nights, WarrantyCalendar warranty, EmailOptions mail)
{
    public const int MaxPdfBytes = 5 * 1024 * 1024;
    public const int MaxRequestBytes = 6 * 1024 * 1024;
    private const string PdfContentType = "application/pdf";

    public async Task<ReportEmailResult> SendAsync(IFormFile? file, string? rawTarget, string? segmentId, string? note,
        string? rawFrom, string? rawTo, CancellationToken ct)
    {
        var target = ParseTarget(rawTarget);
        var period = ParsePeriod(rawFrom, rawTo);
        if (note?.Length > 1000) throw Invalid("note", "Lời nhắn tối đa 1000 ký tự.");
        segmentId = segmentId?.Trim();
        if (segmentId is { Length: 0 or > 32 }) throw Invalid("segment_id", "Mã tuyến không hợp lệ.");

        var assignment = await ManagerAsync(ct);
        var communeId = assignment.CommuneId;

        var segmentName = segmentId is null ? null : await ResolveSegmentAsync(segmentId, communeId, ct);
        var pdf = await ReadPdfAsync(file, ct);
        var recipients = target == ReportEmailTarget.Self
            ? [assignment.Contact]
            : await SuperiorsAsync(db, communeId, ct);
        if (recipients.Length == 0)
            throw new LuxMapException(ErrorCodes.NoReportRecipient, HttpStatusCode.Conflict,
                "Xã chưa có tài khoản cấp trên đang hoạt động.");

        var now = UtcMicrosecondClock.UtcNow(clock);
        var local = TimeZoneInfo.ConvertTime(new DateTimeOffset(now), nights.Zone());
        var tonight = nights.NightOf(clock.GetUtcNow());
        var (from, to) = period ?? (tonight.AddDays(1 - StatisticsService.DefaultNights), tonight);
        var summary = await ReportSummary.LoadAsync(db, nights, clock, warranty, communeId, segmentId, from, to, ct);
        var rendered = ReportEmailTemplate.Render(ReportDispatchKind.Manual, assignment.Contact.FullName, assignment.Name,
            segmentName, note, local, from, to, summary, hasPdf: true, new Uri(mail.WebAppBaseUrl, "/dashboard"));

        var dispatch = new ReportDispatch
        {
            DispatchId = Guid.NewGuid(),
            CommuneId = communeId,
            Kind = ReportDispatchKind.Manual,
            PeriodFrom = from,
            PeriodTo = to,
            CreatedAt = now,
            Subject = rendered.Subject,
            BodyText = rendered.Text,
            BodyHtml = rendered.Html,
            ReplyToAddress = target == ReportEmailTarget.Superiors ? assignment.Contact.Email : null,
            FileName = FormattableString.Invariant($"bao-cao-dashboard-{communeId}-{local:yyyyMMdd-HHmm}.pdf"),
            Pdf = pdf,
        };
        db.Add(dispatch);
        db.AddRange(recipients.Select(recipient => new ReportDelivery
        {
            DispatchId = dispatch.DispatchId, RecipientUserId = recipient.UserId, CommuneId = communeId, NextAttemptAt = now,
        }));
        audit.Record(new(now, AuditActorKind.User, assignment.Contact.UserId, UserRole.Manager,
            communeId, AuditEntityType.DashboardReport, dispatch.DispatchId.ToString("D"), AuditAction.Reported, null,
            new
            {
                target,
                segmentId,
                from = period?.From,
                to = period?.To,
                recipientCount = recipients.Length,
                superiorUserIds = target == ReportEmailTarget.Superiors ? recipients.Select(r => r.UserId).ToArray() : [],
                sizeBytes = pdf.Length,
                sha256 = Convert.ToHexStringLower(SHA256.HashData(pdf)),
            }));
        await db.SaveChangesAsync(ct);

        return new(dispatch.DispatchId, dispatch.FileName, 0, 0, recipients.Length,
            [.. recipients.Select(r => new ReportEmailRecipient(r.FullName, ReportEmailStatus.Pending))]);
    }

    /// <summary>How the delivery of one queued report stands.</summary>
    public async Task<ReportEmailResult> GetAsync(Guid dispatchId, CancellationToken ct)
    {
        var dispatch = await db.Set<ReportDispatch>().Where(d => d.DispatchId == dispatchId)
            .Select(d => new { d.FileName }).SingleOrDefaultAsync(ct)
            ?? throw new LuxMapException(ErrorCodes.ReportDispatchNotFound, HttpStatusCode.NotFound, "Không tìm thấy lần gửi báo cáo.");
        var rows = await (from delivery in db.Set<ReportDelivery>()
                          join user in db.Set<AppUser>() on delivery.RecipientUserId equals user.UserId
                          where delivery.DispatchId == dispatchId
                          orderby user.FullName, user.UserId
                          select new { user.FullName, delivery.SentAt, delivery.NextAttemptAt })
            .ToListAsync(ct);
        var recipients = rows.Select(r => new ReportEmailRecipient(r.FullName,
            r.SentAt != null ? ReportEmailStatus.Sent : r.NextAttemptAt != null ? ReportEmailStatus.Pending : ReportEmailStatus.Failed))
            .ToArray();
        return new(dispatchId, dispatch.FileName,
            recipients.Count(r => r.Status == ReportEmailStatus.Sent),
            recipients.Count(r => r.Status == ReportEmailStatus.Failed),
            recipients.Count(r => r.Status == ReportEmailStatus.Pending), recipients);
    }

    /// <summary>The calling Manager's one commune, checked against the assignment as it is now.</summary>
    internal async Task<ManagerAssignment> ManagerAsync(CancellationToken ct)
    {
        var scope = scopes.Scope;
        if (scope.IsSystemWide || scope.CommuneIds is not [var communeId])
            throw new LuxMapException(ErrorCodes.CommuneForbidden, HttpStatusCode.Forbidden,
                "Tài khoản Quản lý phải được phân công đúng một xã.");
        return await (from member in db.Set<AppUserCommune>().AsNoTracking()
                      where member.UserId == actor.UserId && member.CommuneId == communeId
                          && member.User.Role == UserRole.Manager && !member.User.IsLocked
                          && member.User.PasswordSetAt != null
                      select new ManagerAssignment(communeId, member.Commune.Name,
                          new ReportContact(member.UserId, member.User.FullName, member.User.Email)))
            .SingleOrDefaultAsync(ct)
            ?? throw new LuxMapException(ErrorCodes.CommuneForbidden, HttpStatusCode.Forbidden,
                "Tài khoản Quản lý không còn hoạt động trong xã được phân công.");
    }

    internal static async Task<ReportContact[]> SuperiorsAsync(LuxMapDbContext db, string communeId, CancellationToken ct)
    {
        var rows = await db.Set<AppUserCommune>().AsNoTracking()
            .Where(member => member.CommuneId == communeId && member.User.Role == UserRole.Superior
                && !member.User.IsLocked && member.User.PasswordSetAt != null)
            .OrderBy(member => member.User.FullName).ThenBy(member => member.UserId)
            .Select(member => new { member.UserId, member.User.FullName, member.User.Email })
            .ToArrayAsync(ct);
        return [.. rows.Select(r => new ReportContact(r.UserId, r.FullName, r.Email))];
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

}

internal sealed record ReportContact(string UserId, string FullName, string Email);
internal sealed record ManagerAssignment(string CommuneId, string Name, ReportContact Contact);
