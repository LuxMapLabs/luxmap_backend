using System.Net;
using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Notifications;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.WorkOrders;

public sealed record IotInspectionReportItem(Guid ReportId, string WorkOrderId, string FaultId, int Revision,
    string CommuneId, string Diagnosis, string DiagnosisNote, string Status, string ReportedBy, DateTime ReportedAt,
    string? ServerId, string? NodeId, string? FeederId, string? CabinetId, string AnomalyCode, DateTime? SupersededAt,
    DateTime? CompletedAt, string? CompletedBy, string? CompletionNote, string EvidenceUrl);

public sealed partial class WorkOrderService
{
    private static bool Electrical(Fault f) => f.SourceChannel == SourceChannel.Iot &&
        f.IotAnomalyCode is "current_drop" or "current_when_off" or "voltage_loss" or "voltage_deviation";

    private async Task StageInspectionReports(WorkOrder wo, WorkOrderFault[] links, FaultOutcomeRequest[] outcomes, CancellationToken ct)
    {
        var ids = links.Select(l => l.FaultId).ToArray();
        var faults = await db.Set<Fault>().Where(f => ids.Contains(f.FaultId)).ToDictionaryAsync(f => f.FaultId, ct);
        if (outcomes.Any(o => o.Diagnosis == "iot_measurement_fault" && !FaultStatusSets.IsOpen(faults[o.FaultId].FaultStatus)))
            throw Error("INVALID_STATE_TRANSITION", HttpStatusCode.Conflict);
        // Validate the entire submission before staging reports, deliveries or notifications.
        foreach (var outcome in outcomes)
        {
            var fault = faults[outcome.FaultId];
            var decided = outcome.Outcome == InspectionOutcome.FaultPresent;
            if (!Electrical(fault))
            {
                if (outcome.DiagnosisProvided || outcome.DiagnosisNoteProvided) throw OptionalJson.Invalid("diagnosis");
                continue;
            }
            if (!decided)
            {
                if (outcome.DiagnosisProvided || outcome.DiagnosisNoteProvided) throw OptionalJson.Invalid("diagnosis");
                continue;
            }
            if (outcome.Diagnosis is not ("circuit_fault" or "iot_measurement_fault")) throw OptionalJson.Invalid("diagnosis");
            if (string.IsNullOrWhiteSpace(outcome.DiagnosisNote) || outcome.DiagnosisNote.Trim().Length > 2000)
                throw OptionalJson.Invalid("diagnosis_note");
        }
        var now = UtcMicrosecondClock.UtcNow();
        var servers = await inspectionDevices.ServersAsync(faults.Values.Where(f => f.OriginNodeId != null).Select(f => f.OriginNodeId!).Distinct().ToArray(), ct);
        var old = await db.Set<IotInspectionReport>().Where(r => r.WorkOrderId == wo.WorkOrderId).ToListAsync(ct);
        foreach (var outcome in outcomes.Where(o => o.Diagnosis != null))
        {
            var fault = faults[outcome.FaultId];
            var report = new IotInspectionReport { ReportId = Guid.NewGuid(), CommuneId = wo.CommuneId,
                WorkOrderId = wo.WorkOrderId, FaultId = fault.FaultId,
                Revision = old.Where(r => r.FaultId == fault.FaultId).Select(r => r.Revision).DefaultIfEmpty(0).Max() + 1,
                Diagnosis = outcome.Diagnosis!, DiagnosisNote = outcome.DiagnosisNote!.Trim(), ReportedBy = ActorId,
                ReportedAt = now, ServerId = fault.OriginNodeId == null ? null : servers.GetValueOrDefault(fault.OriginNodeId), NodeId = fault.OriginNodeId, FeederId = fault.FeederId, CabinetId = fault.CabinetId,
                AnomalyCode = fault.IotAnomalyCode! };
            db.Add(report);
            var managers = await Notifier.ManagersCoveringAsync(db, [wo.CommuneId], ct);
            var body = $"Phiếu {wo.WorkOrderId}, sự cố {fault.FaultId}: {report.Diagnosis}. {report.DiagnosisNote}";
            Notifier.Stage(db, new(NotificationType.FaultReported, wo.CommuneId, NotificationEntityType.WorkOrder,
                wo.WorkOrderId, report.Diagnosis == "circuit_fault" ? "Kỹ sư xác nhận lỗi mạch" : "Kỹ sư báo IoT đo sai", body), managers, ActorId, now);
            if (report.Diagnosis == "iot_measurement_fault")
            {
                var admins = await db.Set<AppUser>().Where(u => u.Role == UserRole.SystemAdmin && !u.IsLocked && u.PasswordSetAt != null)
                    .Select(u => u.UserId).ToArrayAsync(ct);
                if (admins.Length == 0) throw Error("FAULT_ADMIN_NO_RECIPIENT", HttpStatusCode.Conflict);
                Notifier.Stage(db, new(NotificationType.FaultReported, wo.CommuneId, NotificationEntityType.WorkOrder,
                    wo.WorkOrderId, "Kỹ sư báo IoT đo sai", body), admins, ActorId, now);
                foreach (var admin in admins) db.Add(new IotInspectionMail { ReportId = report.ReportId,
                    RecipientId = admin, CommuneId = wo.CommuneId, NextAttemptAt = now });
            }
        }
    }

    private async Task SupersedeInspectionReports(string workOrderId, CancellationToken ct)
    {
        var now = UtcMicrosecondClock.UtcNow();
        var reports = await db.Set<IotInspectionReport>().Where(r => r.WorkOrderId == workOrderId && r.SupersededAt == null).ToListAsync(ct);
        foreach (var report in reports) report.SupersededAt = now;
    }
}

public sealed class IotInspectionReportService(LuxMapDbContext db, ICurrentActorAccessor actor, IAuditTrail audit)
{
    private IQueryable<IotInspectionReport> Visible()
    {
        if (actor.Role is not (UserRole.Manager or UserRole.FieldEngineer or UserRole.SystemAdmin))
            throw new LuxMapException("ROLE_FORBIDDEN", HttpStatusCode.Forbidden, "Role cannot read inspection reports.");
        return db.Set<IotInspectionReport>().Where(r => db.Set<WorkOrder>().Any(w => w.WorkOrderId == r.WorkOrderId));
    }
    internal static IotInspectionReportItem Item(IotInspectionReport r) => new(r.ReportId, r.WorkOrderId, r.FaultId, r.Revision,
        r.CommuneId, r.Diagnosis, r.DiagnosisNote, r.SupersededAt != null ? "superseded" : r.CompletedAt != null ? "completed" : "reported",
        r.ReportedBy, r.ReportedAt, r.ServerId, r.NodeId, r.FeederId, r.CabinetId, r.AnomalyCode, r.SupersededAt,
        r.CompletedAt, r.CompletedBy, r.CompletionNote, $"/api/v1/work-orders/{r.WorkOrderId}/evidence");
    public async Task<PagedResult<IotInspectionReportItem>> List(PageRequest page, string? workOrderId, string? faultId,
        string? diagnosis, DateTime? from, DateTime? to, CancellationToken ct)
    {
        if (from > to) throw OptionalJson.Invalid("from");
        if (diagnosis is not (null or "circuit_fault" or "iot_measurement_fault")) throw OptionalJson.Invalid("diagnosis");
        var q = Visible().AsNoTracking();
        if (workOrderId != null) q = q.Where(r => r.WorkOrderId == workOrderId);
        if (faultId != null) q = q.Where(r => r.FaultId == faultId);
        if (diagnosis != null) q = q.Where(r => r.Diagnosis == diagnosis);
        if (from != null) q = q.Where(r => r.ReportedAt >= from);
        if (to != null) q = q.Where(r => r.ReportedAt <= to);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(r => r.ReportedAt).ThenBy(r => r.ReportId).Skip(page.Skip).Take(page.PageSize).ToArrayAsync(ct);
        return PagedResult<IotInspectionReportItem>.From(page, total, rows.Select(Item).ToArray());
    }
    public async Task<IotInspectionReportItem> Detail(Guid id, CancellationToken ct) => Item(await Visible().AsNoTracking().SingleOrDefaultAsync(r => r.ReportId == id, ct)
        ?? throw new LuxMapException("IOT_INSPECTION_REPORT_NOT_FOUND", HttpStatusCode.NotFound, "Report not found in scope."));
    public async Task<IotInspectionReportItem> Complete(Guid id, string? note, CancellationToken ct)
    {
        if (actor.Role != UserRole.SystemAdmin) throw new LuxMapException("ROLE_FORBIDDEN", HttpStatusCode.Forbidden, "Admin only.");
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 2000) throw OptionalJson.Invalid("note");
        var report = await Visible().SingleOrDefaultAsync(r => r.ReportId == id, ct)
            ?? throw new LuxMapException("IOT_INSPECTION_REPORT_NOT_FOUND", HttpStatusCode.NotFound, "Report not found in scope.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Same lock order as engineer submission/manager return, preventing completion of a superseded report.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work_order WHERE work_order_id = {report.WorkOrderId} FOR UPDATE", ct);
        await db.Entry(report).ReloadAsync(ct);
        await FaultLocks.LockAsync(db, [report.FaultId], ct);
        var fault = await db.Set<Fault>().SingleOrDefaultAsync(f => f.FaultId == report.FaultId, ct)
            ?? throw new LuxMapException("FAULT_NOT_FOUND", HttpStatusCode.NotFound, "Không tìm thấy sự cố.");
        if (report.CompletedAt != null) return Item(report);
        if (report.Diagnosis != "iot_measurement_fault" || report.SupersededAt != null)
            throw new LuxMapException("IOT_INSPECTION_REPORT_NOT_ALLOWED", HttpStatusCode.Conflict, "Report is not an active IoT measurement report.");
        if (!FaultStatusSets.IsOpen(fault.FaultStatus))
            throw new LuxMapException("IOT_INSPECTION_REPORT_NOT_ALLOWED", HttpStatusCode.Conflict, "Sự cố đã đóng.");
        var now = UtcMicrosecondClock.UtcNow();
        var before = new { Report = Item(report), Fault = new { fault.FaultStatus, fault.ResolvedAt, fault.ResolvedBy, fault.UpdatedAt } };
        fault.FaultStatus = FaultStatus.Resolved;
        fault.ResolvedAt = now;
        fault.ResolvedBy = actor.UserId;
        fault.UpdatedAt = now;
        report.CompletedAt = now; report.CompletedBy = actor.UserId; report.CompletionNote = note.Trim();
        var managers = await Notifier.ManagersCoveringAsync(db, [report.CommuneId], ct);
        Notifier.Stage(db, new(NotificationType.FaultReported, report.CommuneId, NotificationEntityType.WorkOrder,
            report.WorkOrderId, "Admin đã kiểm tra IoT đo sai", $"{report.FaultId}: {report.CompletionNote}"),
            managers.Append(report.ReportedBy), actor.UserId, now);
        audit.Record(new(now, AuditActorKind.User, actor.UserId, actor.Role, fault.CommuneId,
            AuditEntityType.Fault, fault.FaultId, AuditAction.Completed, before,
            new { Report = Item(report), Fault = new { fault.FaultStatus, fault.ResolvedAt, fault.ResolvedBy, fault.UpdatedAt } }, note));
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return Item(report);
    }
}
