using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.WorkOrders.Configurations;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace LuxMap.Modules.WorkOrders.Jobs;

public sealed class SurveyRecurringGenerateJob(JobContextFactory contexts, WorkOrderAgendaOptions agenda,
    ILogger<SurveyRecurringGenerateJob> log) : IScheduledJob
{
    public string Name => "survey_recurring_generate";
    public TimeSpan Interval => TimeSpan.FromMinutes(15);

    public async Task RunAsync(DateTime now, string correlationId, CancellationToken ct)
    {
        var local = TimeZoneInfo.ConvertTime(new DateTimeOffset(now), agenda.Zone()).DateTime;
        await using var scan = contexts.Unscoped();
        var candidates = await scan.Set<SurveyRecurringSchedule>().IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.IsActive).OrderBy(s => s.CreatedAt).ThenBy(s => s.ScheduleId.Length).ThenBy(s => s.ScheduleId)
            .Select(s => new { s.ScheduleId, s.CommuneId }).ToListAsync(ct);
        var generated = 0;
        foreach (var candidate in candidates)
        {
            try
            {
                generated += await Generate(candidate.ScheduleId, candidate.CommuneId, local, now, correlationId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                log.LogError(error, "Recurring survey {Schedule} could not be published ({Correlation}).", candidate.ScheduleId, correlationId);
            }
        }
        log.LogInformation("Generated {Count} recurring survey orders ({Correlation}).", generated, correlationId);
    }

    private async Task<int> Generate(string id, string commune, DateTime local, DateTime now,
        string correlationId, CancellationToken ct)
    {
        await using var db = contexts.Open(commune);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockSchedule(db, id, ct);
        var schedule = await db.Set<SurveyRecurringSchedule>().AsNoTracking().SingleOrDefaultAsync(x => x.ScheduleId == id, ct);
        if (schedule is null) return 0;

        try
        {
            var generated = await Publish(db, JobContextFactory.AuditFor(db, correlationId), schedule, local, now, log, ct);
            await transaction.CommitAsync(ct);
            return generated;
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: SurveyRecurringOccurrenceConfiguration.PrimaryKey })
        {
            await transaction.RollbackAsync(ct);
            return 0;
        }
    }

    internal static Task<int> LockSchedule(LuxMapDbContext db, string id, CancellationToken ct)
        => db.Database.ExecuteSqlAsync($"SELECT 1 FROM survey_recurring_schedule WHERE schedule_id = {id} FOR UPDATE", ct);

    // The job and the editor both hold the schedule lock. The first one through publishes all
    // eligible dates from the saved configuration before an edit can replace it.
    internal static async Task<int> Publish(LuxMapDbContext db, IAuditTrail audit, SurveyRecurringSchedule schedule,
        DateTime local, DateTime now, ILogger log, CancellationToken ct)
    {
        if (!schedule.IsActive) return 0;

        var generated = 0;
        foreach (var date in SurveyScheduleCalendar.Dates(local, schedule.StartsOnWeek, schedule.DayOfWeek))
            if (await PublishDate(db, audit, schedule, date, now, log, ct)) generated++;
        return generated;
    }

    private static async Task<bool> PublishDate(LuxMapDbContext db, IAuditTrail audit, SurveyRecurringSchedule schedule,
        DateOnly date, DateTime now, ILogger log, CancellationToken ct)
    {
        var id = schedule.ScheduleId;
        var commune = schedule.CommuneId;
        if (await db.Set<SurveyRecurringOccurrence>().AnyAsync(x => x.ScheduleId == id && x.ScheduledDate == date, ct)) return false;
        // Any survey order, manual ones included, suppresses a second visit to this road on THIS DATE only (SURVEY-SCHED-2):
        // a road scheduled on several weekdays gets an order for each of them.
        if (await db.Set<WorkOrder>().IgnoreQueryFilters().AnyAsync(w => w.TaskKind == TaskKind.Survey && w.WoStatus != WorkOrderStatus.Cancelled
            && w.ScheduledDate == date
            && db.Set<WorkOrderSegment>().IgnoreQueryFilters().Any(link => link.WorkOrderId == w.WorkOrderId && link.SegmentId == schedule.SegmentId), ct)) return false;
        var road = await db.Set<RoadSegment>().IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.SegmentId == schedule.SegmentId, ct);
        var eligible = await WorkOrderAssignees.EligibleUsers(db, commune).AsNoTracking()
            .Select(u => new DispatchEngineer(u.UserId, u.FullName, commune)).ToListAsync(ct);
        var required = await WorkOrderAssignees.SurveyCommunes(db, [road.SegmentId], ct, publicationCommune: commune);
        foreach (var requiredCommune in required)
        {
            var ids = await WorkOrderAssignees.EligibleUsers(db, requiredCommune).Select(u => u.UserId).ToArrayAsync(ct);
            eligible.RemoveAll(u => !ids.Contains(u.UserId));
        }
        var assigned = eligible.FirstOrDefault(u => u.UserId == schedule.AssignedTo)?.UserId;
        if (assigned is null)
        {
            var monday = EngineerLoadBoard.WeekStart(date);
            var sunday = monday.AddDays(6);
            var loads = await WorkOrderLoads.Read(db, eligible.Select(u => u.UserId).ToArray(), monday, sunday, ct, acrossCommunes: true);
            assigned = new EngineerLoadBoard(loads, 1).SelectOn(eligible, date)?.UserId;
        }
        if (assigned is null) log.LogWarning("No eligible engineer for recurring survey {Schedule} on {Date}.", id, date);
        var wo = await WorkOrderService.StageSurvey(db, audit, commune,
            [road.SegmentId], $"Khảo sát toàn tuyến - {road.SegmentName}", assigned, date, date,
            schedule.Note ?? $"Tự động sinh từ lịch khảo sát định kỳ {id}", null, schedule.CreatedBy, null, now, ct);
        db.Add(new SurveyRecurringOccurrence { ScheduleId = id, ScheduledDate = date, CommuneId = commune,
            WorkOrderId = wo.WorkOrderId, CreatedAt = now });
        // Each save stages a single system audit event together with the order, receipt and notice.
        await db.SaveChangesAsync(ct);
        return true;
    }
}
