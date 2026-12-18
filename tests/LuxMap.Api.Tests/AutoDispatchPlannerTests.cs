using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Api.Tests;

public class AutoDispatchPlannerTests
{
    private static readonly DateOnly Start = new(2026, 11, 14); // Saturday
    private static readonly DispatchEngineer[] People = [new("USR-9999", "A", "C"), new("USR-10000", "B", "C")];
    private static DispatchFault Fault(int i, string segment = "S", string? pole = null, Severity severity = Severity.Medium, double? score = null)
        => new($"F-{i:D4}", "C", segment, segment, pole ?? $"P-{i:D4}", i, severity, score, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
    private static AutoDispatchPreview Plan(IEnumerable<DispatchFault> faults, DispatchEngineer[]? people = null,
        EngineerLoad[]? loads = null, AutoDispatchOptions? options = null, IEnumerable<DispatchPole>? poles = null)
        => AutoDispatchPlanner.Plan(Start, faults, people ?? People, loads ?? [], options ?? new(), poles);

    [Fact]
    public void Seven_faults_on_two_roads_get_two_engineers_on_the_same_night()
    {
        var p = Plan(Enumerable.Range(1, 4).Select(i => Fault(i, "Tuyến A"))
            .Concat(Enumerable.Range(5, 3).Select(i => Fault(i, "Tuyến B"))));
        Assert.Equal(7, p.FaultCount);
        Assert.Equal(2, p.OrderCount);
        Assert.Equal(["Kiểm tra 4 cột sự cố - Tuyến A", "Kiểm tra 3 cột sự cố - Tuyến B"], p.Proposals.Select(x => x.Title));
        Assert.Equal(["USR-9999", "USR-10000"], p.Proposals.Select(x => x.AssignedTo));
        Assert.All(p.Proposals, x => Assert.Equal(Start, x.ScheduledDate));
    }

    [Theory]
    [InlineData(8, 1, 8)]
    [InlineData(9, 2, 1)]
    [InlineData(16, 2, 8)]
    [InlineData(17, 3, 1)]
    public void Splitting_uses_road_order_and_distinct_poles(int count, int orders, int last)
    {
        var faults = Enumerable.Range(1, count).Reverse().Select(i => Fault(i)).Append(Fault(100, pole: "P-0008") with { Along = 8 });
        var p = Plan(faults);
        Assert.Equal(orders, p.OrderCount);
        Assert.Equal(last, p.Proposals[^1].PoleCount);
        Assert.Equal(Enumerable.Range(1, 8).Select(i => $"P-{i:D4}"), p.Proposals[0].PoleIds);
        Assert.Contains("F-0008", p.Proposals[0].FaultIds);
        Assert.Contains("F-0100", p.Proposals[0].FaultIds);
        Assert.Equal(9, p.Proposals[0].FaultIds.Length);
        Assert.Equal(orders == 1 ? "Kiểm tra 8 cột sự cố - S" : $"Kiểm tra 8 cột sự cố - S (ca 1/{orders})", p.Proposals[0].Title);
    }

    [Theory]
    [InlineData("2026-11-12T10:00:00Z", 14)]
    [InlineData("2026-11-13T10:00:00Z", 15)]
    [InlineData("2026-11-13T04:59:00Z", 14)]
    public void Nights_plus_lead_days_include_both_weekend_days(string now, int day)
    {
        var start = new WorkOrderAgendaOptions().NightOf(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)).AddDays(2);
        var p = AutoDispatchPlanner.Plan(start, [Fault(1)], People, [], new());
        Assert.Equal(new DateOnly(2026, 11, day), p.StartDate);
        Assert.Equal(p.StartDate, p.Proposals[0].ScheduledDate);
    }

    [Fact]
    public void Three_engineers_times_two_slots_prioritizes_critical_then_score_and_delays_low()
    {
        var people = People.Append(new DispatchEngineer("USR-10001", "C", "C")).ToArray();
        var faults = Enumerable.Range(1, 7).Select(i => Fault(i, $"S{i}", severity: i == 7 ? Severity.Critical : i == 1 ? Severity.Low : Severity.Medium, score: i)).ToArray();
        var p = Plan(faults, people);
        Assert.Equal(6, p.Proposals.Count(x => x.ScheduledDate == Start));
        Assert.Equal("F-0007", p.Proposals[0].FaultIds.Single());
        Assert.Equal("F-0006", p.Proposals[1].FaultIds.Single());
        Assert.Equal("F-0001", p.Proposals[^1].FaultIds.Single());
        Assert.Equal(Start.AddDays(1), p.Proposals[^1].ScheduledDate);
    }

    [Fact]
    public void Weekly_then_daily_load_then_numeric_id_break_ties_and_sunday_belongs_to_previous_week()
    {
        var monday = new DateOnly(2026, 11, 16);
        Assert.Equal(new DateOnly(2026, 11, 9), EngineerLoadBoard.WeekStart(monday.AddDays(-1)));
        var board = new EngineerLoadBoard([new("USR-9999", monday.AddDays(-1)), new("USR-10000", monday)], 2);
        Assert.Equal("USR-9999", board.Select(People, monday).Engineer!.UserId);
        // Both now have one weekly slot; A has none on Tuesday, B has one.
        board = new EngineerLoadBoard([new("USR-9999", monday), new("USR-10000", monday.AddDays(1))], 2);
        Assert.Equal("USR-9999", board.Select(People, monday.AddDays(1)).Engineer!.UserId);
        board = new EngineerLoadBoard([], 2);
        Assert.Equal("USR-9999", board.Select(People, monday).Engineer!.UserId);
        board = new EngineerLoadBoard([new("USR-9999", monday), new("USR-9999", monday)], 2);
        Assert.Equal("USR-10000", board.Select(People, monday).Engineer!.UserId);
    }

    [Fact]
    public void Equal_load_goes_to_the_engineer_who_has_waited_longest_and_never_assigned_first()
    {
        var monday = new DateOnly(2026, 11, 16);
        // Both idle this week: the higher ID worked longer ago, so it goes first.
        var board = new EngineerLoadBoard([new("USR-9999", monday.AddDays(-3)), new("USR-10000", monday.AddDays(-10))], 2);
        Assert.Equal("USR-10000", board.Select(People, monday).Engineer!.UserId);
        board = new EngineerLoadBoard([new("USR-9999", monday.AddDays(-30))], 2);
        Assert.Equal("USR-10000", board.Select(People, monday).Engineer!.UserId);
        // One order each this week, none on the night asked for: Monday waited longer than Tuesday.
        board = new EngineerLoadBoard([new("USR-9999", monday.AddDays(1)), new("USR-10000", monday)], 2);
        Assert.Equal("USR-10000", board.SelectOn(People, monday.AddDays(3))!.UserId);
    }

    [Fact]
    public void Groups_stay_in_their_commune_and_missing_engineers_keep_the_proposal()
    {
        var p = Plan([Fault(1), Fault(2) with { CommuneId = "D" }, Fault(3) with { SegmentId = null }]);
        Assert.Equal(2, p.OrderCount);
        Assert.Equal(new DispatchSkipped(TaskKind.Inspection, "F-0003", null, "NO_SEGMENT"), Assert.Single(p.Skipped));
        var other = Assert.Single(p.Proposals, x => x.CommuneId == "D");
        Assert.Null(other.AssignedTo);
        Assert.Equal("NO_ELIGIBLE_ENGINEER", other.UnassignedReason);
        Assert.Equal(Start, other.ScheduledDate);
    }

    private static DispatchFault Iot(int i, string? cabinet, string? name = null)
        => Fault(i, pole: null) with { SegmentId = null, SegmentName = "", PoleId = null, CabinetId = cabinet, CabinetName = name };

    [Fact]
    public void Iot_faults_with_no_road_group_by_cabinet_and_only_faults_with_neither_are_skipped()
    {
        var p = Plan([Iot(1, "CAB-001", "Tủ chợ"), Iot(2, "CAB-001", "Tủ chợ"), Iot(3, "CAB-002"), Iot(4, null), Fault(5)]);
        Assert.Equal(new DispatchSkipped(TaskKind.Inspection, "F-0004", null, "NO_SEGMENT"), Assert.Single(p.Skipped));
        Assert.Equal(3, p.OrderCount);
        // Same severity and detection: road before cabinet, then cabinet id.
        Assert.Equal(["Kiểm tra 1 cột sự cố - S", "Kiểm tra tủ Tủ chợ - 2 sự cố IoT", "Kiểm tra tủ CAB-002 - 1 sự cố IoT"],
            p.Proposals.Select(x => x.Title));
        var market = p.Proposals[1];
        Assert.Equal(["F-0001", "F-0002"], market.FaultIds);
        Assert.Equal(("CAB-001", (string?)null, (string?)null), (market.CabinetId, market.SegmentId, market.SegmentName));
        Assert.Empty(market.PoleIds);
        Assert.Equal(2, market.PoleCount);
        Assert.Equal((null, "S"), (p.Proposals[0].CabinetId, p.Proposals[0].SegmentId));
    }

    [Fact]
    public void A_fault_on_a_road_groups_by_road_even_when_it_names_a_cabinet()
    {
        var p = Plan([Fault(1) with { CabinetId = "CAB-001" }, Fault(2)]);
        var only = Assert.Single(p.Proposals);
        Assert.Equal(("S", (string?)null), (only.SegmentId, only.CabinetId));
        Assert.Equal(["F-0001", "F-0002"], only.FaultIds);
    }

    [Fact]
    public void A_cabinet_splits_into_shifts_and_stays_apart_per_commune()
    {
        var p = Plan(Enumerable.Range(1, 9).Select(i => Iot(i, "CAB-001")).Append(Iot(10, "CAB-001") with { CommuneId = "D" }));
        Assert.Equal(["Kiểm tra tủ CAB-001 - 8 sự cố IoT (ca 1/2)", "Kiểm tra tủ CAB-001 - 1 sự cố IoT (ca 2/2)"],
            p.Proposals.Where(x => x.CommuneId == "C").Select(x => x.Title));
        Assert.Equal("F-0010", Assert.Single(p.Proposals, x => x.CommuneId == "D").FaultIds.Single());
    }

    [Fact]
    public void Segment_faults_are_individual_units_after_poles_in_numeric_fault_order()
    {
        var p = Plan([Fault(1), Fault(9999) with { PoleId = null }, Fault(10000) with { PoleId = null }]);
        Assert.Equal(["F-0001", "F-9999", "F-10000"], Assert.Single(p.Proposals).FaultIds);
        Assert.Equal(3, p.Proposals[0].PoleCount);
    }

    [Fact]
    public void Cap_is_deterministic_and_search_has_a_reported_bound()
    {
        var faults = Enumerable.Range(1, 2001).Select(i => Fault(i)).ToArray();
        var p = Plan(faults);
        Assert.Equal(2000, p.FaultCount);
        Assert.Equal(new DispatchSkipped(TaskKind.Inspection, "F-2001", null, "LIMIT_EXCEEDED"), Assert.Single(p.Skipped));
        var loads = Enumerable.Range(0, EngineerLoadBoard.SearchDays).SelectMany(i => new[] {
            new EngineerLoad("USR-9999", Start.AddDays(i)), new EngineerLoad("USR-9999", Start.AddDays(i)) });
        var slot = new EngineerLoadBoard(loads, 2).Select([People[0]], Start);
        Assert.Null(slot.Engineer);
        Assert.Equal("SEARCH_LIMIT_EXCEEDED", slot.Reason);
    }

    [Fact]
    public void Priority_null_is_last_and_input_order_cannot_change_the_preview()
    {
        var faults = new[] { Fault(1, "S1"), Fault(2, "S2", score: 0), Fault(3, "S3", score: 10) };
        var first = Plan(faults);
        Assert.Equal(["F-0003", "F-0002", "F-0001"], first.Proposals.Select(p => p.FaultIds.Single()));
        var second = Plan(faults.Reverse(), People.Reverse().ToArray());
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first), System.Text.Json.JsonSerializer.Serialize(second));
    }

    [Theory]
    [InlineData(0, 2, 8, 20)]
    [InlineData(2, 0, 8, 20)]
    [InlineData(2, 2, 0, 20)]
    [InlineData(2, 2, 8, 0)]
    [InlineData(2, 2, 8, 201)] // PG-2: the create endpoint takes at most 200 poles.
    public void Configuration_out_of_range_is_rejected(int lead, int quota, int max, int gps)
        => Assert.Throws<InvalidOperationException>(() => new AutoDispatchOptions
            { LeadDays = lead, QuotaPerDay = quota, MaxPolesPerOrder = max, MaxPolesPerGpsOrder = gps }.Validate());

    [Fact]
    public void The_largest_gps_shift_the_create_endpoint_takes_is_allowed()
        => new AutoDispatchOptions { MaxPolesPerGpsOrder = 200 }.Validate();

    // ---- WO-AUTODISPATCH-3 -----------------------------------------------------------------------

    private static DispatchFault Repair(DispatchFault fault) => fault with { TaskKind = TaskKind.Repair };
    private static DispatchPole Pole(int i, string segment = "S", int day = 1, string? blocked = null)
        => new($"POLE-{i:D4}", "C", segment, segment, new DateTime(2026, 11, day, 0, 0, 0, DateTimeKind.Utc), blocked);

    [Theory]
    [InlineData(FaultStatus.Detected, TaskKind.Inspection)]
    [InlineData(FaultStatus.Confirmed, TaskKind.Repair)]
    [InlineData(FaultStatus.InProgress, TaskKind.Repair)]
    [InlineData(FaultStatus.Rejected, null)]
    [InlineData(FaultStatus.Resolved, null)]
    [InlineData(FaultStatus.Verified, null)]
    public void Every_open_fault_is_proposed_for_exactly_one_kind(FaultStatus status, TaskKind? kind)
        => Assert.Equal(kind is { } only ? new[] { only } : [],
            Enum.GetValues<TaskKind>().Where(k => WorkOrderRules.Proposes(k, status)));

    [Fact]
    public void Repairs_group_by_road_and_by_cabinet_apart_from_the_inspections_there()
    {
        var p = Plan(Enumerable.Range(1, 9).Select(i => Repair(Fault(i))).Append(Fault(10))
            .Append(Repair(Iot(11, "CAB-001", "Tủ chợ"))).Append(Iot(12, "CAB-001", "Tủ chợ")).Append(Repair(Iot(13, null))));
        Assert.Equal(["Sửa chữa 8 cột sự cố - S (ca 1/2)", "Sửa chữa 1 cột sự cố - S (ca 2/2)", "Sửa chữa tủ Tủ chợ - 1 sự cố IoT",
            "Kiểm tra 1 cột sự cố - S", "Kiểm tra tủ Tủ chợ - 1 sự cố IoT"], p.Proposals.Select(x => x.Title));
        Assert.Equal([TaskKind.Repair, TaskKind.Repair, TaskKind.Repair, TaskKind.Inspection, TaskKind.Inspection],
            p.Proposals.Select(x => x.TaskKind));
        Assert.Equal(Enumerable.Range(1, 8).Select(i => $"F-{i:D4}"), p.Proposals[0].FaultIds);
        Assert.Equal(("CAB-001", (string?)null), (p.Proposals[2].CabinetId, p.Proposals[2].SegmentId));
        Assert.Equal(new DispatchSkipped(TaskKind.Repair, "F-0013", null, "NO_SEGMENT"), Assert.Single(p.Skipped));
        Assert.Equal(12, p.FaultCount);
        Assert.Equal(0, p.PoleTargetCount);
        Assert.Equal(12, p.Proposals.SelectMany(x => x.FaultIds).Distinct().Count());
    }

    [Fact]
    public void Severity_outranks_the_kind_which_outranks_score_and_gps_comes_last()
    {
        var p = Plan([
                Fault(1, "S1", severity: Severity.High, score: 99), // same severity as the repair, higher score: still after it
                Repair(Fault(2, "S2", severity: Severity.High)),
                Fault(3, "S3", severity: Severity.Critical),
                Repair(Fault(4, "S4", severity: Severity.Low)),
            ], options: new() { QuotaPerDay = 10 }, poles: [Pole(1, "S5")]);
        Assert.Equal(["F-0003", "F-0002", "F-0001", "F-0004"], p.Proposals.SelectMany(x => x.FaultIds));
        Assert.Equal(TaskKind.PoleGpsUpdate, p.Proposals[^1].TaskKind);
    }

    [Fact]
    public void Every_kind_shares_one_quota_and_faults_take_the_early_nights()
    {
        // One engineer, two shifts a night, one of them already booked by an existing order.
        var p = Plan([Fault(1, "S1"), Repair(Fault(2, "S2"))], [People[0]], [new(People[0].UserId, Start)],
            poles: [Pole(1, "S3"), Pole(2, "S4")]);
        Assert.Equal([(TaskKind.Repair, 0), (TaskKind.Inspection, 1), (TaskKind.PoleGpsUpdate, 1), (TaskKind.PoleGpsUpdate, 2)],
            p.Proposals.Select(x => (x.TaskKind, x.ScheduledDate.DayNumber - Start.DayNumber)));
        Assert.All(p.Proposals, x => Assert.Equal((People[0].UserId, x.ScheduledDate), (x.AssignedTo, x.DueDate)));
    }

    [Fact]
    public void Gps_shifts_group_by_road_split_at_their_own_size_and_order_ids_by_number()
    {
        // One import: one created_at, ids on both sides of the width threshold, input reversed.
        var p = Plan([], poles: Enumerable.Range(9990, 21).Reverse().Select(i => Pole(i, day: 2)).Append(Pole(1, "OLD")));
        Assert.Equal(["Cập nhật vị trí và trạng thái đèn 1 cột - OLD", "Cập nhật vị trí và trạng thái đèn 20 cột - S (ca 1/2)", "Cập nhật vị trí và trạng thái đèn 1 cột - S (ca 2/2)"],
            p.Proposals.Select(x => x.Title));
        Assert.Equal(Enumerable.Range(9990, 20).Select(i => $"POLE-{i}"), p.Proposals[1].PoleIds);
        Assert.Equal("POLE-10010", Assert.Single(p.Proposals[2].PoleIds));
        Assert.Equal((0, 22, 3), (p.FaultCount, p.PoleTargetCount, p.OrderCount));
        Assert.All(p.Proposals, x =>
        {
            Assert.Empty(x.FaultIds);
            Assert.Equal((TaskKind.PoleGpsUpdate, (Severity?)null, (string?)null, x.PoleIds.Length),
                (x.TaskKind, x.MaxSeverity, x.CabinetId, x.PoleCount));
            Assert.NotNull(x.SegmentId);
        });
    }

    [Fact]
    public void Gps_creation_time_comes_before_the_pole_id_and_the_road_id()
    {
        var p = Plan([], options: new() { QuotaPerDay = 10 }, poles: [Pole(1, "S1", day: 3), Pole(2, "S1", day: 2), Pole(3, "S2", day: 1)]);
        Assert.Equal(["POLE-0003", "POLE-0002", "POLE-0001"], p.Proposals.SelectMany(x => x.PoleIds));
    }

    [Fact]
    public void A_name_longer_than_a_title_is_clipped_and_keeps_its_shift_number()
    {
        var name = new string('x', 256); // the longest road or cabinet name the asset endpoints take
        var p = Plan(Enumerable.Range(1, 9).Select(i => Repair(Fault(i)) with { SegmentName = name }).Append(Iot(10, "CAB-001", name)),
            options: new() { QuotaPerDay = 10 }, poles: [Pole(1) with { SegmentName = name }]);
        Assert.Equal(4, p.OrderCount);
        Assert.All(p.Proposals, x => Assert.Equal(WorkOrderRules.MaxTitleLength, x.Title.Length));
        Assert.Equal(["… (ca 1/2)", "… (ca 2/2)", "… - 1 sự cố IoT"],
            p.Proposals.Take(3).Select(x => x.Title[x.Title.IndexOf('…')..]));
        Assert.StartsWith("Cập nhật vị trí và trạng thái đèn 1 cột - xxx", p.Proposals[^1].Title);
        Assert.EndsWith("x…", p.Proposals[^1].Title);
    }

    [Fact]
    public void Each_kind_has_its_own_cap_and_blocked_poles_do_not_use_the_gps_one()
    {
        var p = Plan(Enumerable.Range(1, 2001).Select(i => Fault(i))
                .Concat(Enumerable.Range(3000, 2001).Select(i => Repair(Fault(i, severity: Severity.Low)))),
            poles: Enumerable.Range(1, 2001).Select(i => Pole(i, day: 2)).Append(Pole(5000, day: 1, blocked: "POLE_SEGMENT_REQUIRED")));
        Assert.Equal((4000, 2000), (p.FaultCount, p.PoleTargetCount));
        Assert.Equal([
            new(TaskKind.Inspection, "F-2001", null, "LIMIT_EXCEEDED"),
            new(TaskKind.Repair, "F-5000", null, "LIMIT_EXCEEDED"),
            new(TaskKind.PoleGpsUpdate, null, "POLE-5000", "POLE_SEGMENT_REQUIRED"),
            new(TaskKind.PoleGpsUpdate, null, "POLE-2001", "LIMIT_EXCEEDED"),
        ], p.Skipped);
    }
}
