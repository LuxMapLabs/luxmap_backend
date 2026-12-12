using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Notifications;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Faults;

public sealed class FaultAdminReportRequest
{
    [MaxLength(500)]
    public string? Note { get; init; }
}
public sealed record FaultAdminReportResult(string FaultId, DateTime ReportedToAdminAt, int NotificationCount, string EmailStatus);

public sealed class FaultAdminReportService(LuxMapDbContext db, ICurrentActorAccessor actor, IAuditTrail audit)
{
    private const string Title = "Manager báo lỗi phần cứng IoT";

    public async Task<FaultAdminReportResult> ReportAsync(string id, FaultAdminReportRequest request, CancellationToken ct)
    {
        var actorId = actor.UserId
            ?? throw new LuxMapException(ErrorCodes.Unauthenticated, HttpStatusCode.Unauthorized, "Authentication required.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FaultLocks.LockAsync(db, [id], ct);
        var fault = await db.Set<Fault>().AsNoTracking().SingleOrDefaultAsync(x => x.FaultId == id, ct)
            ?? throw new LuxMapException("FAULT_NOT_FOUND", HttpStatusCode.NotFound,
                "Không tìm thấy sự cố trong phạm vi được giao.");

        var deliveries = await db.Set<FaultAdminDelivery>().AsNoTracking().Where(x => x.FaultId == id).ToListAsync(ct);
        if (deliveries.Count > 0) return Result(id, deliveries);

        if (fault.SourceChannel != SourceChannel.Iot || fault.FaultType != FaultType.IotHardwareFault ||
            string.IsNullOrWhiteSpace(fault.IotAnomalyCode) || !FaultStatusSets.IsOpen(fault.FaultStatus) ||
            fault.RecoveredAt is not null)
            throw new LuxMapException("FAULT_ADMIN_REPORT_NOT_ALLOWED", HttpStatusCode.Conflict,
                "Chỉ báo Admin được khi sự cố phần cứng IoT còn mở và chưa phục hồi.");

        var recipients = await db.Set<AppUser>().Where(u => u.Role == UserRole.SystemAdmin &&
                !u.IsLocked && u.PasswordSetAt != null)
            .Select(u => u.UserId).ToListAsync(ct);
        if (recipients.Count == 0)
            throw new LuxMapException("FAULT_ADMIN_NO_RECIPIENT", HttpStatusCode.Conflict, "Không có quản trị viên đang hoạt động.");

        var sender = await db.Set<AppUser>().Where(u => u.UserId == actorId).Select(u => u.FullName).SingleAsync(ct);
        var communeName = await db.Set<AdministrativeUnit>().Where(u => u.CommuneId == fault.CommuneId)
            .Select(u => u.Name).SingleAsync(ct);
        var now = UtcMicrosecondClock.UtcNow();
        var note = request.Note?.Trim();
        var detected = new DateTimeOffset(fault.DetectedAt, TimeSpan.Zero).ToOffset(TimeSpan.FromHours(7))
            .ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
        var body = $"""
            Sự cố: {id} · {HardwareIssueName(fault.IotAnomalyCode)} ({fault.IotAnomalyCode})
            Node: {fault.OriginNodeId ?? "—"} · Mạch: {fault.FeederId ?? "—"} · Tủ: {fault.CabinetId ?? "—"}
            Xã/phường: {communeName} ({fault.CommuneId})
            Phát hiện: {detected} (giờ Việt Nam)
            Người báo: {sender}
            """;
        if (!string.IsNullOrWhiteSpace(note)) body += $"\nGhi chú: {note}";

        deliveries = recipients.Select(recipient => new FaultAdminDelivery
        {
            FaultId = id, RecipientUserId = recipient, CommuneId = fault.CommuneId,
            Body = body, ReportedAt = now, NextAttemptAt = now,
        }).ToList();
        db.AddRange(deliveries);
        Notifier.Stage(db, new(NotificationType.FaultReported, fault.CommuneId, NotificationEntityType.Fault, id,
            Title, body), recipients, actorId, now);
        audit.Record(new(now, AuditActorKind.User, actorId, actor.Role, fault.CommuneId, AuditEntityType.Fault,
            id, AuditAction.DetailsChanged, null,
            new { reported_to_admin_at = now, notification_count = recipients.Count }, note));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result(id, deliveries);
    }

    private static string HardwareIssueName(string code) => code switch
    {
        "ds3231_unavailable" => "Không nhận đồng hồ DS3231",
        "ds3231_read_failed" => "Không đọc được đồng hồ DS3231",
        "ds3231_time_invalid" => "Giờ đồng hồ DS3231 không hợp lệ",
        "ina226_unavailable" => "Không nhận cảm biến INA226",
        "ina226_read_failed" => "Không đọc được cảm biến INA226",
        "ina226_shunt_out_of_range" => "INA226 đo điện áp shunt vượt dải",
        "bh1750_unavailable" => "Không nhận cảm biến ánh sáng BH1750",
        "bh1750_read_failed" => "Không đọc được cảm biến ánh sáng BH1750",
        "microsd_unavailable" => "Không nhận thẻ microSD",
        "microsd_read_failed" => "Không đọc được thẻ microSD",
        "microsd_write_failed" => "Không ghi được thẻ microSD",
        "lora_tx_blocked" => "Kênh phát LoRa bị nghẽn",
        "lora_rx_frame_error" => "Khung nhận LoRa bị lỗi",
        _ => "Lỗi phần cứng IoT",
    };

    private static FaultAdminReportResult Result(string id, List<FaultAdminDelivery> deliveries)
    {
        var status = deliveries.Any(x => x.NextAttemptAt != null) ? "queued"
            : deliveries.All(x => x.SentAt != null) ? "sent"
            : deliveries.Any(x => x.SentAt != null) ? "partial_failed" : "failed";
        return new(id, deliveries[0].ReportedAt, deliveries.Count, status);
    }
}
