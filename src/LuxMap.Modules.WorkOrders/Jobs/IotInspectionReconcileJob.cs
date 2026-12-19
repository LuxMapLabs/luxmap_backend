using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LuxMap.Modules.WorkOrders.Jobs;

/// <summary>Repair historical Admin completions without reopening closed faults or duplicating audit.</summary>
public sealed class IotInspectionReconcileJob(JobContextFactory contexts, ILogger<IotInspectionReconcileJob> log) : IScheduledJob
{
    public string Name => "iot_inspection_reconcile";
    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public async Task RunAsync(DateTime now, string correlationId, CancellationToken ct)
    {
        await using var scan = contexts.Unscoped();
        var open = FaultStatusSets.Open.ToArray();
        var candidates = await (from report in scan.Set<IotInspectionReport>().IgnoreQueryFilters().AsNoTracking()
            join fault in scan.Set<Fault>().IgnoreQueryFilters().AsNoTracking() on report.FaultId equals fault.FaultId
            where report.Diagnosis == "iot_measurement_fault" && report.CompletedAt != null && report.SupersededAt == null
                && (fault.AdminCompletedAt == null || open.Contains(fault.FaultStatus))
            orderby report.CompletedAt, report.ReportId
            select new { report.ReportId, report.CommuneId }).Take(100).ToArrayAsync(ct);
        foreach (var item in candidates)
        {
            try
            {
                await using var db = contexts.Open(item.CommuneId);
                await RepairAsync(db, item.ReportId, now, correlationId, ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                log.LogError(error, "Cannot reconcile IoT inspection {ReportId}", item.ReportId);
            }
        }
    }

    internal static async Task RepairAsync(LuxMap.Persistence.LuxMapDbContext db, Guid id, DateTime now,
        string correlationId, CancellationToken ct)
    {
        var report = await db.Set<IotInspectionReport>().SingleAsync(r => r.ReportId == id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work_order WHERE work_order_id = {report.WorkOrderId} FOR UPDATE", ct);
        await db.Entry(report).ReloadAsync(ct);
        await FaultLocks.LockAsync(db, [report.FaultId], ct);
        var fault = await db.Set<Fault>().SingleAsync(f => f.FaultId == report.FaultId, ct);
        if (report.SupersededAt != null || report.CompletedAt is not { } completed || report.Diagnosis != "iot_measurement_fault") return;
        if (fault.AdminCompletedAt != null && !FaultStatusSets.IsOpen(fault.FaultStatus)) return;
        var before = new { fault.FaultStatus, fault.AdminReportedAt, fault.AdminReportedBy, fault.AdminCompletedAt,
            fault.AdminCompletedBy, fault.AdminCompletionNote, fault.ResolvedAt, fault.ResolvedBy, fault.UpdatedAt };
        FaultAdminCompletion.Apply(fault, completed, report.CompletedBy, report.CompletionNote);
        fault.AdminReportedAt ??= report.AdminReportedAt ?? report.ReportedAt;
        fault.AdminReportedBy ??= report.AdminReportedBy;
        fault.UpdatedAt = now;
        JobContextFactory.AuditFor(db, correlationId).Record(new(now, AuditActorKind.System, null, null,
            fault.CommuneId, AuditEntityType.Fault, fault.FaultId, AuditAction.Completed, before,
            new { report.ReportId, fault.FaultStatus, fault.AdminReportedAt, fault.AdminReportedBy,
                fault.AdminCompletedAt, fault.AdminCompletedBy, fault.AdminCompletionNote, fault.ResolvedAt, fault.ResolvedBy, fault.UpdatedAt },
            "Reconciled historical completed IoT inspection report; retained the original Admin identity and completion time."));
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
}
