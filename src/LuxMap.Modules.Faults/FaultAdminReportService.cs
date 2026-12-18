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

public sealed record FaultAdminReportState(string Status, DateTime? ReportedAt, DateTime? CompletedAt,
    string? CompletedBy, string? CompletionNote)
{
    public static FaultAdminReportState? From(Fault fault) =>
        fault.SourceChannel != SourceChannel.Iot ||
        (fault.FaultType != FaultType.IotHardwareFault && fault.IotAnomalyCode != "telemetry_stale") ? null :
        new(fault.AdminCompletedAt != null ? "completed" : fault.AdminReportedAt != null ? "reported" : "not_reported",
            fault.AdminReportedAt, fault.AdminCompletedAt, fault.AdminCompletedBy, fault.AdminCompletionNote);
}

public sealed class FaultAdminReportService(LuxMapDbContext db, ICurrentActorAccessor actor, IAuditTrail audit, IActiveWorkOrderLookup workOrders)
{
    private const string Title = "Manager báo lỗi phần cứng IoT";

    public async Task<FaultAdminReportResult> ReportAsync(string id, FaultAdminReportRequest request, CancellationToken ct)
    {
        var actorId = actor.UserId
            ?? throw new LuxMapException(ErrorCodes.Unauthenticated, HttpStatusCode.Unauthorized, "Authentication required.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FaultLocks.LockAsync(db, [id], ct);
        var fault = await db.Set<Fault>().SingleOrDefaultAsync(x => x.FaultId == id, ct)
            ?? throw new LuxMapException("FAULT_NOT_FOUND", HttpStatusCode.NotFound,
                "Không tìm thấy sự cố trong phạm vi được giao.");

        var deliveries = await db.Set<FaultAdminDelivery>().AsNoTracking().Where(x => x.FaultId == id).ToListAsync(ct);
        if (deliveries.Count > 0) return Result(id, deliveries);

        if (fault.SourceChannel != SourceChannel.Iot || (fault.FaultType != FaultType.IotHardwareFault && fault.IotAnomalyCode != "telemetry_stale") ||
            string.IsNullOrWhiteSpace(fault.IotAnomalyCode) || !await CanRequestInspectionAsync(fault, ct))
            throw new LuxMapException("FAULT_ADMIN_REPORT_NOT_ALLOWED", HttpStatusCode.Conflict,
                "Chỉ báo Admin được với sự cố phần cứng IoT còn mở hoặc đã được hệ thống tự từ chối khi phục hồi; không gửi sự cố đã bị từ chối thủ công hoặc đã xử lý xong.");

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
        if (fault.RecoveredAt is { } recovered)
        {
            var recoveredTime = new DateTimeOffset(recovered, TimeSpan.Zero).ToOffset(TimeSpan.FromHours(7))
                .ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
            body += $"\nTình trạng: Lỗi phần cứng đã tự phục hồi, Manager đề nghị kiểm tra.\nPhục hồi: {recoveredTime} (giờ Việt Nam)";
        }
        if (!string.IsNullOrWhiteSpace(note)) body += $"\nGhi chú: {note}";

        deliveries = recipients.Select(recipient => new FaultAdminDelivery
        {
            FaultId = id, RecipientUserId = recipient, CommuneId = fault.CommuneId,
            Body = body, ReportedAt = now, NextAttemptAt = now,
        }).ToList();
        fault.AdminReportedAt = now;
        fault.AdminReportedBy = actorId;
        fault.UpdatedAt = now;
        db.AddRange(deliveries);
        Notifier.Stage(db, new(NotificationType.FaultReported, fault.CommuneId, NotificationEntityType.Fault, id,
            Title, body), recipients, actorId, now);
        audit.Record(new(now, AuditActorKind.User, actorId, actor.Role, fault.CommuneId, AuditEntityType.Fault,
            id, AuditAction.DetailsChanged, null,
            new { reported_to_admin_at = now, notification_count = recipients.Count, fault.FaultStatus, fault.RecoveredAt }, note));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result(id, deliveries);
    }

    public async Task<FaultAdminReportState> CompleteAsync(string id, FaultAdminReportRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FaultLocks.LockAsync(db, [id], ct);
        var fault = await db.Set<Fault>().SingleOrDefaultAsync(x => x.FaultId == id, ct)
            ?? throw new LuxMapException("FAULT_NOT_FOUND", HttpStatusCode.NotFound, "Không tìm thấy sự cố.");
        if (fault.AdminCompletedAt != null) return FaultAdminReportState.From(fault)!;
        if (fault.AdminReportedAt == null || FaultAdminReportState.From(fault) == null ||
            !await CanRequestInspectionAsync(fault, ct))
            throw new LuxMapException("FAULT_ADMIN_REPORT_NOT_ALLOWED", HttpStatusCode.Conflict, "Sự cố chưa được báo Admin hoặc đã đóng.");
        if ((await workOrders.ActiveRepairsAsync([id], ct)).ContainsKey(id))
            throw new LuxMapException("FAULT_IN_ACTIVE_REPAIR", HttpStatusCode.Conflict, "Sự cố đang thuộc phiếu sửa chữa.");
        var now = UtcMicrosecondClock.UtcNow();
        var before = new { fault.FaultStatus, fault.AdminCompletedAt };
        fault.AdminCompletedAt = now;
        fault.AdminCompletedBy = actor.UserId;
        fault.AdminCompletionNote = request.Note?.Trim();
        // Completing an inspection does not reopen/reclassify an old auto-rejected fault.
        if (FaultStatusSets.IsOpen(fault.FaultStatus))
        {
            fault.FaultStatus = FaultStatus.Resolved;
            fault.ResolvedAt = now;
            fault.ResolvedBy = actor.UserId;
        }
        fault.UpdatedAt = now;
        var recipients = await Notifier.ManagersCoveringAsync(db, [fault.CommuneId], ct);
        if (fault.AdminReportedBy is { } reporter && recipients.Contains(reporter))
            recipients = [reporter];
        Notifier.Stage(db, new(NotificationType.FaultReported, fault.CommuneId, NotificationEntityType.Fault,
            id, "Admin đã hoàn thành sự cố IoT", $"{id}: {fault.AdminCompletionNote}"),
            recipients, actor.UserId, now);
        audit.Record(new(now, AuditActorKind.User, actor.UserId, actor.Role, fault.CommuneId,
            AuditEntityType.Fault, id, AuditAction.Completed, before, FaultAdminReportState.From(fault), request.Note));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return FaultAdminReportState.From(fault)!;
    }

    private async Task<bool> CanRequestInspectionAsync(Fault fault, CancellationToken ct)
    {
        if (FaultStatusSets.IsOpen(fault.FaultStatus)) return true;
        if (fault.FaultStatus != FaultStatus.Rejected || fault.RecoveredAt is null || fault.ConfirmedBy is not null)
            return false;
        // Legacy recovery used Rejected. Require positive engine evidence, not a note-text guess.
        var decisions = db.Set<AuditEvent>().AsNoTracking().Where(a =>
            a.EntityType == AuditEntityType.Fault && a.EntityId == fault.FaultId && a.CommuneId == fault.CommuneId);
        return await decisions.AnyAsync(a => a.ActorKind == AuditActorKind.Iot && a.Action == AuditAction.Rejected, ct)
            && !await decisions.AnyAsync(a => a.ActorKind == AuditActorKind.User &&
                (a.Action == AuditAction.Rejected || a.Action == AuditAction.Confirmed), ct);
    }

    private static string HardwareIssueName(string code) => code switch
    {
        "telemetry_stale" => "Dữ liệu điện quá hạn",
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
