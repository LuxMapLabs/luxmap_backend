using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.WorkOrders;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Statistics;

public sealed class ReportScheduleRequest
{
    [Required, JsonRequired]
    public bool WeeklyEnabled { get; init; }

    [Required, JsonRequired]
    public bool MonthlyEnabled { get; init; }
}

public sealed record ReportDispatchSummary(
    [property: Required] Guid DispatchId,
    [property: Required] ReportDispatchKind Kind,
    [property: Required] DateOnly From,
    [property: Required] DateOnly To,
    [property: Required] DateTime CreatedAt,
    [property: Required] int SentCount,
    [property: Required] int FailedCount,
    [property: Required] int PendingCount);

public sealed record ReportScheduleView(
    [property: Required] bool WeeklyEnabled,
    [property: Required] bool MonthlyEnabled,
    DateTime? NextWeeklyAt,
    DateTime? NextMonthlyAt,
    [property: Required] IReadOnlyList<string> Recipients,
    [property: Required] IReadOnlyList<ReportDispatchSummary> History);

public sealed class ReportScheduleService(LuxMapDbContext db, ReportEmailService reports, IAuditTrail audit,
    TimeProvider clock, WorkOrderAgendaOptions nights)
{
    private const int HistoryCount = 10;

    public async Task<ReportScheduleView> GetAsync(CancellationToken ct)
        => await ViewAsync(await reports.ManagerAsync(ct), ct);

    public async Task<ReportScheduleView> SetAsync(ReportScheduleRequest request, CancellationToken ct)
    {
        var manager = await reports.ManagerAsync(ct);
        var now = UtcMicrosecondClock.UtcNow(clock);
        var schedule = await db.Set<ReportSchedule>().SingleOrDefaultAsync(s => s.CommuneId == manager.CommuneId, ct);
        if (schedule is null)
            db.Add(schedule = new ReportSchedule { CommuneId = manager.CommuneId, UpdatedByUserId = manager.Contact.UserId });
        var before = new { weekly = schedule.WeeklyEnabledAt != null, monthly = schedule.MonthlyEnabledAt != null };

        // Keeping a switch on keeps its date: only a period that ends after it was switched on is ever sent.
        schedule.WeeklyEnabledAt = request.WeeklyEnabled ? schedule.WeeklyEnabledAt ?? now : null;
        schedule.MonthlyEnabledAt = request.MonthlyEnabled ? schedule.MonthlyEnabledAt ?? now : null;
        schedule.UpdatedByUserId = manager.Contact.UserId;
        schedule.UpdatedAt = now;
        audit.Record(new(now, AuditActorKind.User, manager.Contact.UserId, UserRole.Manager, manager.CommuneId,
            AuditEntityType.DashboardReport, manager.CommuneId, AuditAction.DetailsChanged, before,
            new { weekly = request.WeeklyEnabled, monthly = request.MonthlyEnabled }));
        await db.SaveChangesAsync(ct);
        return await ViewAsync(manager, ct);
    }

    private async Task<ReportScheduleView> ViewAsync(ManagerAssignment manager, CancellationToken ct)
    {
        var communeId = manager.CommuneId;
        var schedule = await db.Set<ReportSchedule>().AsNoTracking().SingleOrDefaultAsync(s => s.CommuneId == communeId, ct);
        var recipients = await ReportEmailService.SuperiorsAsync(db, communeId, ct);
        var history = await db.Set<ReportDispatch>().Where(d => d.CommuneId == communeId)
            .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.DispatchId).Take(HistoryCount)
            .Select(d => new { d.DispatchId, d.Kind, d.PeriodFrom, d.PeriodTo, d.CreatedAt })
            .ToListAsync(ct);
        var ids = history.Select(h => h.DispatchId).ToArray();
        var counts = await db.Set<ReportDelivery>().Where(x => ids.Contains(x.DispatchId))
            .GroupBy(x => x.DispatchId)
            .Select(g => new
            {
                g.Key,
                Sent = g.Count(x => x.SentAt != null),
                Pending = g.Count(x => x.SentAt == null && x.NextAttemptAt != null),
                Total = g.Count(),
            })
            .ToDictionaryAsync(x => x.Key, ct);

        var now = clock.GetUtcNow();
        var zone = nights.Zone();
        return new(
            schedule?.WeeklyEnabledAt != null,
            schedule?.MonthlyEnabledAt != null,
            schedule?.WeeklyEnabledAt == null ? null : ReportCalendar.Next(ReportDispatchKind.Weekly, now, zone),
            schedule?.MonthlyEnabledAt == null ? null : ReportCalendar.Next(ReportDispatchKind.Monthly, now, zone),
            [.. recipients.Select(r => r.FullName)],
            [.. history.Select(h =>
            {
                var c = counts.GetValueOrDefault(h.DispatchId);
                return new ReportDispatchSummary(h.DispatchId, h.Kind, h.PeriodFrom, h.PeriodTo, h.CreatedAt,
                    c?.Sent ?? 0, c is null ? 0 : c.Total - c.Sent - c.Pending, c?.Pending ?? 0);
            })]);
    }
}
