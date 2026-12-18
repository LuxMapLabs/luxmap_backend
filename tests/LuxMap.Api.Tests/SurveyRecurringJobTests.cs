using System.Globalization;
using System.Net.Http.Json;
using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.WorkOrders.Jobs;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace LuxMap.Api.Tests;

public partial class WorkOrderTests
{
    private static async Task RunRecurring(IServiceProvider services, FakeTimeProvider clock, string? correlation = null,
        RecurringLog? logger = null, bool expectError = false)
    {
        logger ??= new RecurringLog();
        var job = new SurveyRecurringGenerateJob(services.GetRequiredService<JobContextFactory>(),
            services.GetRequiredService<WorkOrderAgendaOptions>(), logger);
        Assert.Equal("survey_recurring_generate", job.Name);
        Assert.Equal(TimeSpan.FromMinutes(15), job.Interval);
        await job.RunAsync(clock.GetUtcNow().UtcDateTime, correlation ?? "job:survey_recurring_generate:" + Guid.NewGuid().ToString("N"), default);
        if (expectError) Assert.Contains(LogLevel.Error, logger.Levels);
        else Assert.DoesNotContain(logger.Levels, level => level >= LogLevel.Error);
    }

    private Task<List<WorkOrder>> RecurringOrders() => Db(db => db.Set<WorkOrder>().IgnoreQueryFilters()
        .Where(w => w.CommuneId == home && w.TaskKind == TaskKind.Survey).OrderBy(w => w.ScheduledDate).ToListAsync());

    private Task ChangeRecurring(string id, Action<SurveyRecurringSchedule> change) => Db(async db =>
    {
        using var system = db.EnterUnscopedSystemWriteBackdoor();
        var schedule = await db.Set<SurveyRecurringSchedule>().IgnoreQueryFilters().SingleAsync(x => x.ScheduleId == id);
        change(schedule);
        return await db.SaveChangesAsync();
    });

    [Fact]
    public async Task Recurring_job_stages_order_receipt_audit_and_assigned_notice_once_and_is_visible_in_agenda()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            var schedule = await NewRecurring(client, assigned: users["a"].UserId, note: "Survey notes");
            var id = schedule.GetProperty("schedule_id").GetString()!;
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T09:59:59Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            Assert.Empty(await RecurringOrders());
            clock.Advance(TimeSpan.FromSeconds(1));
            var correlation = "job:survey_recurring_generate:" + Guid.NewGuid().ToString("N");
            await RunRecurring(services, clock, correlation);
            await RunRecurring(services, clock);
            var order = Assert.Single(await RecurringOrders());
            Assert.Equal("Khảo sát toàn tuyến - WO test road", order.Title);
            Assert.Equal("Survey notes", order.Note);
            Assert.Equal(users["manager"].UserId, order.CreatedBy);
            Assert.Equal(users["a"].UserId, order.AssignedTo);
            Assert.Equal(WorkOrderStatus.Assigned, order.WoStatus);
            Assert.Equal(new DateOnly(2025, 11, 12), order.ScheduledDate);
            Assert.Equal(order.ScheduledDate, order.DueDate);
            await Db(async db =>
            {
                var receipt = await db.Set<SurveyRecurringOccurrence>().IgnoreQueryFilters().SingleAsync(x => x.ScheduleId == id);
                Assert.Equal(order.WorkOrderId, receipt.WorkOrderId);
                Assert.Equal(new DateOnly(2025, 11, 12), receipt.ScheduledDate);
                Assert.Equal(home, receipt.CommuneId);
                var target = await db.Set<WorkOrderSegment>().IgnoreQueryFilters().SingleAsync(x => x.WorkOrderId == order.WorkOrderId);
                Assert.Equal(segment, target.SegmentId);
                Assert.Equal(0, target.Position);
                var audit = await db.Set<AuditEvent>().IgnoreQueryFilters().SingleAsync(x => x.CorrelationId == correlation);
                Assert.Equal(AuditAction.Created, audit.Action);
                Assert.Equal(AuditActorKind.System, audit.ActorKind);
                Assert.Null(audit.ActorUserId);
                Assert.Equal(order.WorkOrderId, audit.EntityId);
                var notice = await db.Set<Notification>().IgnoreQueryFilters().SingleAsync(x => x.EntityId == order.WorkOrderId);
                Assert.Equal(NotificationType.WorkOrderAssigned, notice.Type);
                Assert.Equal(users["a"].UserId, notice.RecipientUserId);
                return 0;
            });
            var list = await Send("manager", "GET", "?task_kind=survey", null, 200);
            Assert.Equal(order.WorkOrderId, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("work_order_id").GetString());
            var agenda = await AgendaOf("a", "?night_of=2025-11-12");
            Assert.Equal([order.WorkOrderId], Groups(agenda).SelectMany(OrderIds));
            Assert.Contains("scheduled_tonight", Strings(Assert.Single(Groups(agenda)).GetProperty("work_orders")[0], "flags"));
            await RecurringSend(client, "DELETE", "/" + id, null, 204);
            Assert.Single(await RecurringOrders());
            Assert.Equal(0, await Db(db => db.Set<SurveyRecurringOccurrence>().IgnoreQueryFilters().CountAsync(x => x.ScheduleId == id)));
        });
    }

    [Fact]
    public async Task Recurring_edit_after_cutoff_before_job_keeps_the_frozen_assignee_and_note()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            var schedule = await NewRecurring(client, day: 1, assigned: users["a"].UserId, note: "Kế hoạch đã chốt");
            var route = "/" + schedule.GetProperty("schedule_id").GetString();
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T09:59:59Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            Assert.Empty(await RecurringOrders());

            clock.Advance(TimeSpan.FromMinutes(5).Add(TimeSpan.FromSeconds(1)));
            var changed = await RecurringSend(client, "PATCH", route,
                new { assigned_to = users["b"].UserId, note = "Kế hoạch kỳ sau" }, 200, published: 1);
            Assert.Equal("2025-11-17", changed.GetProperty("starts_on_week").GetString());

            clock.Advance(TimeSpan.FromMinutes(5));
            await RunRecurring(services, clock);
            var first = Assert.Single(await RecurringOrders());
            Assert.Equal(new DateOnly(2025, 11, 10), first.ScheduledDate);
            Assert.Equal(users["a"].UserId, first.AssignedTo);
            Assert.Equal("Kế hoạch đã chốt", first.Note);
            var notice = await Db(db => db.Set<Notification>().IgnoreQueryFilters().SingleAsync(n => n.EntityId == first.WorkOrderId));
            Assert.Equal(NotificationType.WorkOrderAssigned, notice.Type);
            Assert.Equal(users["a"].UserId, notice.RecipientUserId);
            Assert.Equal([first.WorkOrderId], Groups(await AgendaOf("a", "?night_of=2025-11-10")).SelectMany(OrderIds));

            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-13T10:00:00Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            var orders = await RecurringOrders();
            Assert.Equal(2, orders.Count);
            var next = orders[1];
            Assert.Equal(new DateOnly(2025, 11, 17), next.ScheduledDate);
            Assert.Equal(users["b"].UserId, next.AssignedTo);
            Assert.Equal("Kế hoạch kỳ sau", next.Note);
        });
    }

    [Theory]
    [InlineData("PATCH", "2025-11-06T09:59:59Z", 0)]
    [InlineData("DELETE", "2025-11-06T09:59:59Z", 0)]
    [InlineData("PATCH", "2025-11-06T10:00:00Z", 1)]
    [InlineData("DELETE", "2025-11-06T10:00:00Z", 1)]
    public async Task Recurring_pause_or_delete_only_preserves_the_next_week_once_cutoff_has_passed(
        string method, string at, int published)
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            var schedule = await NewRecurring(client, day: 1, assigned: users["a"].UserId);
            var route = "/" + schedule.GetProperty("schedule_id").GetString();
            clock.SetUtcNow(DateTimeOffset.Parse(at, CultureInfo.InvariantCulture));
            var delete = method == "DELETE";
            await RecurringSend(client, method, route, delete ? null : new { is_active = false }, delete ? 204 : 200,
                published: published);
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:10:00Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            var orders = await RecurringOrders();
            Assert.Equal(published, orders.Count);
            if (published == 1) Assert.Equal(new DateOnly(2025, 11, 10), orders[0].ScheduledDate);
        });
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Recurring_job_and_manager_serialize_publication_on_the_schedule_row(string method)
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            var schedule = await NewRecurring(client, day: 1, assigned: users["a"].UserId);
            var id = schedule.GetProperty("schedule_id").GetString()!;
            var route = $"{RecurringRoute}/{id}";
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:05:00Z", CultureInfo.InvariantCulture));
            await using var holder = services.GetRequiredService<JobContextFactory>().Open(home);
            await using var transaction = await holder.Database.BeginTransactionAsync();
            await holder.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM survey_recurring_schedule WHERE schedule_id = {id} FOR NO KEY UPDATE");

            var job = RunRecurring(services, clock);
            var edit = method == "PATCH" ? client.PatchAsJsonAsync(route, new { assigned_to = users["b"].UserId })
                : client.DeleteAsync(route);
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                while (true)
                {
                    var waiters = await Db(db => db.Database.SqlQuery<int>($"""
                        SELECT count(*)::int AS "Value" FROM pg_stat_activity
                        WHERE datname = current_database() AND wait_event_type = 'Lock'
                          AND query LIKE 'SELECT 1 FROM survey_recurring_schedule WHERE schedule_id = % FOR UPDATE'
                        """).SingleAsync(deadline.Token));
                    if (waiters == 2) break;
                    Assert.False(job.IsCompleted || edit.IsCompleted, "Both callers must wait for the explicit schedule lock.");
                    await Task.Delay(10, deadline.Token);
                }
                Assert.Empty(await RecurringOrders());
            }
            finally
            {
                await transaction.RollbackAsync();
            }

            await job;
            using var response = await edit;
            Assert.Equal(method == "PATCH" ? 200 : 204, (int)response.StatusCode);
            var published = Assert.Single(await RecurringOrders());
            Assert.Equal(new DateOnly(2025, 11, 10), published.ScheduledDate);
            Assert.Equal(users["a"].UserId, published.AssignedTo);
            Assert.Equal(1, await Db(db => db.Set<Notification>().IgnoreQueryFilters()
                .CountAsync(x => x.EntityId == published.WorkOrderId)));
        });
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Recurring_publication_failure_rolls_back_the_order_notice_audit_and_edit(string method)
    {
        await WithRecurringHost(async (client, clock, _) =>
        {
            var schedule = await NewRecurring(client, day: 1, assigned: users["a"].UserId);
            var route = "/" + schedule.GetProperty("schedule_id").GetString();
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:05:00Z", CultureInfo.InvariantCulture));
            await RecurringSend(client, method, route, method == "PATCH" ? new { is_active = false } : null,
                500, "INTERNAL_ERROR");
            Assert.Empty(await RecurringOrders());
            Assert.Equal(0, await Receipts());
            Assert.Equal(0, await Db(db => db.Set<Notification>().IgnoreQueryFilters().CountAsync(n => n.CommuneId == home)));
            var result = await RecurringSend(client, "GET", "?commune_id=" + home, null, 200);
            Assert.True(Assert.Single(result.GetProperty("items").EnumerateArray()).GetProperty("is_active").GetBoolean());
        }, interceptor: new RejectSavedRecurringOrder());
    }

    [Fact]
    public async Task Recurring_job_rolls_back_an_earlier_order_when_the_later_save_fails()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            await NewRecurring(client, day: 7, assigned: users["a"].UserId, note: "recurring-job-rollback-test");
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-13T10:05:00Z", CultureInfo.InvariantCulture));
            var correlation = "recurring-job-rollback-" + Guid.NewGuid().ToString("N");

            // At this cutoff, Sunday 16/11 and Sunday 23/11 are both eligible. Reject only the
            // second insert tagged by this fixture, after the first has staged notice and audit.
            await Db(db => db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE work_order ADD CONSTRAINT recurring_test_reject_later_order
                CHECK (note IS DISTINCT FROM 'recurring-job-rollback-test' OR scheduled_date <> DATE '2025-11-23') NOT VALID
                """));
            try
            {
                await RunRecurring(services, clock, correlation, expectError: true);
                Assert.Empty(await RecurringOrders());
                Assert.Equal(0, await Receipts());
                Assert.Equal(0, await Db(db => db.Set<Notification>().IgnoreQueryFilters().CountAsync(n => n.CommuneId == home)));
                Assert.Equal(0, await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(x => x.CorrelationId == correlation)));
            }
            finally
            {
                await Db(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE work_order DROP CONSTRAINT recurring_test_reject_later_order"));
            }
            await RunRecurring(services, clock);
            Assert.Equal(2, (await RecurringOrders()).Count);
        });
    }

    [Fact]
    public async Task Recurring_publication_from_a_multi_commune_manager_uses_the_same_poles_as_the_job()
    {
        await WithRecurringHost(async (client, clock, _) =>
        {
            var schedule = await NewRecurring(client, day: 1, assigned: users["a"].UserId);
            await Db(async db =>
            {
                using var system = db.EnterUnscopedSystemWriteBackdoor();
                var road = await db.Set<RoadSegment>().IgnoreQueryFilters().SingleAsync(r => r.SegmentId == segment);
                road.RoadClass = RoadClass.InterCommune;
                return await db.SaveChangesAsync();
            });
            await PlantPole(0.2, road: segment, commune: foreign);
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:05:00Z", CultureInfo.InvariantCulture));

            await RecurringSend(client, "PATCH", "/" + schedule.GetProperty("schedule_id").GetString(),
                new { assigned_to = users["a"].UserId, note = "Next week only" }, 200, published: 1);
            Assert.Equal(users["a"].UserId, Assert.Single(await RecurringOrders()).AssignedTo);
            await NewRecurring(client, day: 2, assigned: users["a"].UserId);
        }, communes: [home, foreign]);
    }

    private sealed class RejectSavedRecurringOrder : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<SurveyRecurringOccurrence>().Any())
                throw new DbUpdateException("Injected failure after writing the recurring order and its receipt.");
            return base.SavedChangesAsync(eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task Recurring_two_concurrent_jobs_commit_only_one_order_receipt_audit_and_notice()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            await NewRecurring(client, assigned: users["a"].UserId);
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            var before = await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(x => x.CommuneId == home && x.EntityType == AuditEntityType.WorkOrder));
            await Task.WhenAll(RunRecurring(services, clock), RunRecurring(services, clock));
            var order = Assert.Single(await RecurringOrders());
            Assert.Equal(1, await Db(db => db.Set<SurveyRecurringOccurrence>().IgnoreQueryFilters().CountAsync(x => x.CommuneId == home)));
            Assert.Equal(before + 1, await Db(db => db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(x => x.CommuneId == home && x.EntityType == AuditEntityType.WorkOrder)));
            Assert.Equal(1, await Db(db => db.Set<Notification>().IgnoreQueryFilters().CountAsync(x => x.EntityId == order.WorkOrderId)));
        });
    }

    [Fact]
    public async Task Recurring_and_manual_creation_share_the_same_slot_lock()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            await NewRecurring(client);
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            var job = RunRecurring(services, clock);
            var manual = clients["manager"].PostAsJsonAsync("/api/v1/work-orders", new
            {
                task_kind = "survey", title = "Concurrent manual visit", commune_id = home,
                segment_ids = new[] { segment }, scheduled_date = "2025-11-12",
            });
            await Task.WhenAll(job, manual);
            using var response = await manual;
            var order = Assert.Single(await RecurringOrders());
            if ((int)response.StatusCode == 201)
                Assert.Equal(0, await Receipts());
            else
            {
                Assert.Equal(409, (int)response.StatusCode);
                var error = (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("error");
                Assert.Equal("SURVEY_ALREADY_SCHEDULED", error.GetProperty("code").GetString());
                Assert.Equal(order.WorkOrderId, error.GetProperty("details").GetProperty("work_order_id").GetString());
                Assert.Equal(1, await Receipts());
            }
        });
    }

    [Fact]
    public async Task Recurring_manual_survey_on_the_same_date_suppresses_until_cancelled_but_cancelled_generated_order_never_regenerates()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            await NewRecurring(client); // Wednesday 12/11.
            var manualId = await ManualSurvey("2025-11-12");
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            Assert.Single(await RecurringOrders());
            Assert.Equal(0, await Receipts());
            await Send("manager", "POST", "/" + manualId + "/cancel", new { note = "Cancel manual visit" }, 200);
            await RunRecurring(services, clock);
            var generated = Assert.Single(await RecurringOrders(), x => x.WorkOrderId != manualId);
            await Send("manager", "POST", "/" + generated.WorkOrderId + "/cancel", new { note = "Do not regenerate" }, 200);
            await RunRecurring(services, clock);
            Assert.Equal(2, (await RecurringOrders()).Count);
            Assert.Equal(1, await Receipts());
        });
    }

    [Theory]
    [InlineData("2025-11-11")]
    [InlineData("2025-11-14")]
    public async Task Recurring_manual_survey_on_another_date_of_the_week_does_not_suppress(string manualDate)
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            await NewRecurring(client); // Wednesday 12/11.
            await ManualSurvey(manualDate);
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            Assert.Equal(new[] { DateOnly.ParseExact(manualDate, "yyyy-MM-dd", CultureInfo.InvariantCulture), new DateOnly(2025, 11, 12) }.Order(),
                (await RecurringOrders()).Select(w => w.ScheduledDate!.Value));
            Assert.Equal(1, await Receipts());
        });
    }

    [Fact]
    public async Task Recurring_several_weekdays_on_one_road_each_get_their_own_order()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            // Created out of weekday order: no schedule of the week may win over the others.
            foreach (var day in new[] { 6, 2, 4 }) await NewRecurring(client, day: day);
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            var orders = await RecurringOrders();
            Assert.Equal([new DateOnly(2025, 11, 11), new DateOnly(2025, 11, 13), new DateOnly(2025, 11, 15)],
                orders.Select(w => w.ScheduledDate!.Value));
            await Send("manager", "POST", "/" + orders[1].WorkOrderId + "/cancel", new { note = "Skip Thursday" }, 200);
            await RunRecurring(services, clock);
            Assert.Equal(3, (await RecurringOrders()).Count);
            Assert.Equal(3, await Receipts());
        });
    }

    private async Task<string> ManualSurvey(string date)
        => (await Send("manager", "POST", "", new { task_kind = "survey", title = "Manual visit",
            commune_id = home, segment_ids = new[] { segment }, scheduled_date = date }, 201)).GetProperty("work_order_id").GetString()!;

    private Task<int> Receipts()
        => Db(db => db.Set<SurveyRecurringOccurrence>().IgnoreQueryFilters().CountAsync(x => x.CommuneId == home));

    [Theory]
    [InlineData("inactive")]
    [InlineData("future")]
    [InlineData("past")]
    public async Task Recurring_job_skips_inactive_future_starts_and_past_days(string reason)
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            var id = (await NewRecurring(client)).GetProperty("schedule_id").GetString()!;
            if (reason == "inactive") await RecurringSend(client, "PATCH", "/" + id, new { is_active = false }, 200);
            if (reason == "future") await ChangeRecurring(id, s => s.StartsOnWeek = new(2025, 11, 17));
            clock.SetUtcNow(DateTimeOffset.Parse(reason == "past" ? "2025-11-13T09:59:59Z" : "2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            Assert.Empty(await RecurringOrders());
        });
    }

    [Theory]
    [InlineData("2025-11-06T09:59:59Z", 1)]
    [InlineData("2025-11-06T10:00:00Z", 2)]
    [InlineData("2025-11-09T17:00:00Z", 1)] // Monday midnight local: current week only.
    public async Task Recurring_job_generates_sundays_in_the_exact_local_window(string instant, int expected)
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            var id = (await NewRecurring(client, day: 7)).GetProperty("schedule_id").GetString()!;
            await ChangeRecurring(id, s => s.StartsOnWeek = new(2025, 11, 3));
            clock.SetUtcNow(DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            var dates = (await RecurringOrders()).Select(w => w.ScheduledDate).ToArray();
            Assert.Equal(expected, dates.Length);
            if (expected == 2) Assert.Equal([new DateOnly(2025, 11, 9), new DateOnly(2025, 11, 16)], dates);
            else Assert.Equal(instant == "2025-11-09T17:00:00Z" ? new DateOnly(2025, 11, 16) : new DateOnly(2025, 11, 9), dates[0]);
        });
    }

    [Fact]
    public async Task Recurring_locked_preferred_engineer_falls_back_to_lowest_week_load_and_counts_new_orders()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            var secondRoad = await PlantRoad(0.1);
            await NewRecurring(client, assigned: users["a"].UserId);
            await NewRecurring(client, road: secondRoad, assigned: users["a"].UserId);
            await Db(async db =>
            {
                var user = await db.Set<AppUser>().SingleAsync(x => x.UserId == users["a"].UserId);
                user.IsLocked = true;
                return await db.SaveChangesAsync();
            });
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            var orders = await RecurringOrders();
            Assert.Equal(2, orders.Count);
            Assert.All(orders, w => Assert.Equal(users["b"].UserId, w.AssignedTo));
            Assert.All(orders, w => Assert.StartsWith("Tự động sinh từ lịch khảo sát định kỳ SSCH-", w.Note));
        });
    }

    [Fact]
    public async Task Recurring_fallback_tie_goes_to_the_engineer_who_has_waited_longest()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            await NewRecurring(client);
            // Both idle in the target week. The lower ID has both the oldest and newest history: only the newest counts.
            foreach (var (name, date) in new[] { ("lower", new DateOnly(2025, 11, 7)), ("higher", new DateOnly(2025, 11, 3)),
                         ("lower", new DateOnly(2025, 10, 1)) })
            {
                var order = await Plant(WorkOrderStatus.Assigned, assigned: Eng(name).UserId);
                await SetDates(order, date, date);
            }
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            Assert.Equal(Eng("higher").UserId, Assert.Single(await RecurringOrders()).AssignedTo);
        });
    }

    [Fact]
    public async Task Recurring_fallback_uses_week_then_day_load_ignores_quota_and_reserves_each_generated_order()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            var secondRoad = await PlantRoad(0.1);
            await NewRecurring(client);
            await NewRecurring(client, road: secondRoad);
            // Equal weekly counts; lower ID already has two orders on the requested date (over quota).
            for (var i = 0; i < 2; i++)
            {
                var onDate = await Plant(WorkOrderStatus.Assigned, assigned: Eng("lower").UserId);
                await SetDates(onDate, new(2025, 11, 12), new(2025, 11, 12));
                var otherDay = await Plant(WorkOrderStatus.Assigned, assigned: Eng("higher").UserId);
                await SetDates(otherDay, new(2025, 11, 10), new(2025, 11, 10));
            }
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            await RunRecurring(services, clock);
            var orders = (await RecurringOrders()).OrderBy(w => w.CreatedAt).ThenBy(w => w.WorkOrderId.Length).ThenBy(w => w.WorkOrderId).ToArray();
            Assert.Equal(2, orders.Length);
            Assert.Equal(Eng("higher").UserId, orders[0].AssignedTo); // equal week, fewer today
            Assert.Equal(Eng("lower").UserId, orders[1].AssignedTo); // fewer this week, despite two today
            Assert.All(orders, w => Assert.Equal(new DateOnly(2025, 11, 12), w.ScheduledDate));
        });
    }

    [Fact]
    public async Task Recurring_without_any_eligible_engineer_stays_open_with_no_assigned_notification()
    {
        await WithRecurringHost(async (client, clock, services) =>
        {
            await NewRecurring(client);
            await Db(async db =>
            {
                var ids = new[] { users["a"].UserId, users["b"].UserId };
                foreach (var user in await db.Set<AppUser>().Where(u => ids.Contains(u.UserId)).ToListAsync()) user.IsLocked = true;
                return await db.SaveChangesAsync();
            });
            clock.SetUtcNow(DateTimeOffset.Parse("2025-11-06T10:00:00Z", CultureInfo.InvariantCulture));
            var logger = new RecurringLog();
            await RunRecurring(services, clock, logger: logger);
            Assert.Contains(LogLevel.Warning, logger.Levels);
            var order = Assert.Single(await RecurringOrders());
            Assert.Equal(WorkOrderStatus.Open, order.WoStatus);
            Assert.Null(order.AssignedTo);
            Assert.Null(order.AssignedAt);
            Assert.Equal(0, await Db(db => db.Set<Notification>().IgnoreQueryFilters().CountAsync(x => x.EntityId == order.WorkOrderId)));
        });
    }
    private sealed class RecurringLog : ILogger<SurveyRecurringGenerateJob>
    {
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Levels.Add(logLevel);
    }

}
