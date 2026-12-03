using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Citizen.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Api.Tests;

public sealed partial class CitizenReviewTests
{
    private readonly List<string> reviewOrders = [];

    // WSR-7: a confirmed QR fault cannot be repaired without a positive inspection, so a negative one must let it close.
    [Theory]
    [InlineData("fault_present")]
    [InlineData("fault_absent")]
    [InlineData("inconclusive")]
    public async Task A_confirmed_QR_fault_reports_needs_inspection_and_can_be_closed_only_after_a_negative_one(string outcome)
    {
        var (_, report) = await FiledAsync("lamp_out");
        using var manager = await ManagerAsync();
        using var engineer = host.CreateClient();
        var token = await (await engineer.PostLoginAsync(factory.FieldEngineerUsername, factory.AccountPassword)).ReadTokensAsync();
        engineer.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
        var engineerId = await UserIdAsync(factory.FieldEngineerUsername);
        var faultId = await AcceptFaultAsync(manager, report);
        Assert.Equal(HttpStatusCode.OK, (await manager.PatchAsJsonAsync($"/api/v1/faults/{faultId}", new { fault_status = "confirmed" })).StatusCode);
        Task<JsonElement> Item(HttpClient client) => client.GetFromJsonAsync<JsonElement>($"/api/v1/faults/{faultId}");
        static string[] Actions(JsonElement item) => item.GetProperty("allowed_actions").EnumerateArray().Select(a => a.GetString()!).ToArray();
        var before = await Item(manager);
        Assert.True(before.GetProperty("needs_inspection").GetBoolean());
        Assert.DoesNotContain("reject", Actions(before));

        var order = await ReviewRequestAsync(manager, "/api/v1/work-orders", new
        { task_kind = "inspection", title = "Inspect a confirmed QR fault", fault_ids = new[] { faultId }, assigned_to = engineerId },
            HttpStatusCode.Created);
        var orderId = order.GetProperty("work_order_id").GetString()!;
        reviewOrders.Add(orderId);
        await ReviewRequestAsync(engineer, $"/api/v1/work-orders/{orderId}/start", new { });
        await ReviewRequestAsync(engineer, $"/api/v1/work-orders/{orderId}/complete", new
        { report_note = "Checked the lamp on site", fault_outcomes = new[] { new { fault_id = faultId, outcome } } });
        Assert.DoesNotContain("reject", Actions(await Item(manager))); // an unverified report decides nothing
        await ReviewRequestAsync(manager, $"/api/v1/work-orders/{orderId}/verify", new { });

        var after = await Item(manager);
        Assert.Equal(outcome != "fault_present", after.GetProperty("needs_inspection").GetBoolean());
        Assert.Equal(outcome == "fault_absent", Actions(after).Contains("reject"));

        // The answer is about the fault, not about who may open the inspection: hand it to someone else.
        var managerId = await UserIdAsync(factory.ManagerUsername);
        await factory.QueryAsync(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            (await db.Set<WorkOrder>().IgnoreQueryFilters().SingleAsync(w => w.WorkOrderId == orderId)).AssignedTo = managerId;
            await db.SaveChangesAsync();
            return 0;
        });
        Assert.Equal(outcome != "fault_present", (await Item(engineer)).GetProperty("needs_inspection").GetBoolean());

        var rejection = await manager.PatchAsJsonAsync($"/api/v1/faults/{faultId}", new { fault_status = "rejected", note = "Nothing wrong on site" });
        if (outcome != "fault_absent")
        {
            Assert.Equal(HttpStatusCode.Conflict, rejection.StatusCode);
            return;
        }
        Assert.Equal(HttpStatusCode.OK, rejection.StatusCode);
        var closed = await Read(rejection);
        Assert.Equal("rejected", closed.GetProperty("fault_status").GetString());
        Assert.False(closed.GetProperty("needs_inspection").GetBoolean());
    }

    [Theory]
    [InlineData("fault_present", false)]
    [InlineData("fault_absent", true)]
    public async Task Accepted_QR_fault_waits_for_inspection_verification_or_manual_rejection(string outcome, bool unassignedPole)
    {
        var (pole, report) = await FiledAsync("lamp_out");
        if (unassignedPole) await factory.QueryAsync(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var row = await db.Set<Pole>().IgnoreQueryFilters().SingleAsync(p => p.PoleId == pole);
            row.SegmentId = null;
            await db.SaveChangesAsync();
            return 0;
        });
        using var manager = await ManagerAsync();
        using var engineer = host.CreateClient();
        var token = await (await engineer.PostLoginAsync(factory.FieldEngineerUsername, factory.AccountPassword)).ReadTokensAsync();
        engineer.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
        var engineerId = await UserIdAsync(factory.FieldEngineerUsername);
        var faultId = await AcceptFaultAsync(manager, report);
        var initial = await ReviewFaultAsync(faultId);
        Assert.Equal(FaultStatus.Detected, initial.FaultStatus);
        Assert.Equal(SourceChannel.FieldReport, initial.SourceChannel);
        Assert.Null(initial.ConfirmedBy);
        Assert.Null(initial.ConfirmedAt);
        Assert.Empty(await factory.QueryAsync(db => db.Set<Notification>().IgnoreQueryFilters()
            .Where(n => n.EntityType == NotificationEntityType.Fault && n.EntityId == faultId).ToArrayAsync()));

        var refused = await manager.PostAsJsonAsync("/api/v1/work-orders", new
        {
            task_kind = "repair", title = "Repair must wait for confirmation", fault_ids = new[] { faultId },
        });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("INSPECTION_REQUIRED", (await Read(refused)).GetProperty("error").GetProperty("code").GetString());

        var order = await ReviewRequestAsync(manager, "/api/v1/work-orders", new
        {
            task_kind = "inspection", title = "Inspect accepted QR report", fault_ids = new[] { faultId }, assigned_to = engineerId,
        }, HttpStatusCode.Created);
        var orderId = order.GetProperty("work_order_id").GetString()!;
        reviewOrders.Add(orderId);
        var bundle = await engineer.GetFromJsonAsync<JsonElement>("/api/v1/sync/bundle");
        var bundledFault = Assert.Single(bundle.GetProperty("open_faults").EnumerateArray(), f => f.GetProperty("fault_id").GetString() == faultId);
        Assert.Equal("detected", bundledFault.GetProperty("fault_status").GetString());
        Assert.Equal("field_report", bundledFault.GetProperty("source_channel").GetString());
        var bundledOrder = Assert.Single(bundle.GetProperty("work_orders").EnumerateArray(), w => w.GetProperty("work_order_id").GetString() == orderId);
        Assert.Equal(faultId, Assert.Single(bundledOrder.GetProperty("faults").EnumerateArray()).GetProperty("fault_id").GetString());
        Assert.Contains(bundle.GetProperty("poles").GetProperty("features").EnumerateArray(),
            p => p.GetProperty("properties").GetProperty("pole_id").GetString() == pole);

        // An engineer reports the outcome; only Manager verification confirms a present fault.
        var forbidden = await engineer.PatchAsJsonAsync($"/api/v1/faults/{faultId}", new { fault_status = "confirmed" });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await ReviewRequestAsync(engineer, $"/api/v1/work-orders/{orderId}/start", new { });
        await ReviewRequestAsync(engineer, $"/api/v1/work-orders/{orderId}/complete", new
        {
            report_note = "Checked the lamp on site", fault_outcomes = new[] { new { fault_id = faultId, outcome } },
        });
        var beforeVerify = await ReviewFaultAsync(faultId);
        Assert.Equal(FaultStatus.Detected, beforeVerify.FaultStatus);
        Assert.Null(beforeVerify.ConfirmedBy);
        Assert.Null(beforeVerify.ConfirmedAt);

        await ReviewRequestAsync(manager, "/api/v1/work-orders", new
        {
            task_kind = "repair", title = "Wait for inspection verification", fault_ids = new[] { faultId },
        }, HttpStatusCode.Conflict);
        await ReviewRequestAsync(manager, $"/api/v1/work-orders/{orderId}/verify", new { });
        var verified = await ReviewFaultAsync(faultId);
        var link = await factory.QueryAsync(db => db.Set<WorkOrderFault>().IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(l => l.WorkOrderId == orderId && l.FaultId == faultId));
        Assert.NotNull(link.ReleasedAt);
        Assert.Equal(initial.ReportedBy, verified.ReportedBy);
        if (outcome == "fault_present")
        {
            Assert.Equal(FaultStatus.Confirmed, verified.FaultStatus);
            Assert.Equal(await UserIdAsync(factory.ManagerUsername), verified.ConfirmedBy);
            Assert.NotNull(verified.ConfirmedAt);
            var repair = await ReviewRequestAsync(manager, $"/api/v1/work-orders/{orderId}/follow-up",
                new { task_kind = "repair" }, HttpStatusCode.Created);
            reviewOrders.Insert(0, repair.GetProperty("work_order_id").GetString()!);
            Assert.Equal(orderId, repair.GetProperty("case_id").GetString());
            Assert.Equal(orderId, repair.GetProperty("parent_work_order_id").GetString());
            Assert.Equal(faultId, Assert.Single(repair.GetProperty("fault_ids").EnumerateArray()).GetString());
        }
        else
        {
            Assert.Equal(FaultStatus.Detected, verified.FaultStatus);
            Assert.Null(verified.ConfirmedBy);
            Assert.Null(verified.ConfirmedAt);
            var repair = await ReviewRequestAsync(manager, "/api/v1/work-orders",
                new { task_kind = "repair", title = "Inspection found no fault", fault_ids = new[] { faultId } }, HttpStatusCode.Conflict);
            Assert.Equal("INSPECTION_REQUIRED", repair.GetProperty("error").GetProperty("code").GetString());
            var response = await manager.PatchAsJsonAsync($"/api/v1/faults/{faultId}", new
            {
                fault_status = "rejected", note = "Inspection found no fault; rejected manually",
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(FaultStatus.Rejected, (await ReviewFaultAsync(faultId)).FaultStatus);
        }
        var notices = await factory.QueryAsync(db => db.Set<Notification>().IgnoreQueryFilters().AsNoTracking()
            .Where(n => n.EntityType == NotificationEntityType.WorkOrder && n.EntityId == orderId).ToArrayAsync());
        Assert.Contains(notices, n => n.Type == NotificationType.WorkOrderAssigned && n.RecipientUserId == engineerId);
        Assert.Contains(notices, n => n.Type == NotificationType.WorkOrderCompleted && n.RecipientUserId == factory.ManagerUserId);
        Assert.Contains(notices, n => n.Type == NotificationType.WorkOrderVerified && n.RecipientUserId == engineerId);
    }

    [Fact]
    public async Task A_second_QR_report_conflicts_then_merges_into_the_accepted_detected_fault_without_changing_it()
    {
        var (pole, first, code) = await FiledWithCodeAsync("lamp_out", 0, host);
        using var manager = await ManagerAsync();
        var faultId = await AcceptFaultAsync(manager, first);
        var before = await ReviewFaultAsync(faultId);
        Assert.Equal(FaultStatus.Detected, before.FaultStatus);
        await SendAsync(host, code, "lamp_out");
        var second = await factory.QueryAsync(db => db.Set<CitizenReport>().IgnoreQueryFilters()
            .Where(r => r.PoleId == pole && r.ReportId != first).Select(r => r.ReportId).SingleAsync());
        var refused = await manager.PostAsJsonAsync($"{Queue}/{second}/accept", new { submission_count = 1, fault_type = "lamp_out" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var error = (await Read(refused)).GetProperty("error");
        Assert.Equal("OPEN_FAULT_EXISTS", error.GetProperty("code").GetString());
        Assert.Equal(faultId, Assert.Single(error.GetProperty("details").GetProperty("fault_ids").EnumerateArray()).GetString());
        var merged = await ReviewRequestAsync(manager, $"{Queue}/{second}/merge", new { submission_count = 1, fault_id = faultId });
        Assert.Equal("merged", merged.GetProperty("status").GetString());
        Assert.Equal(faultId, merged.GetProperty("fault_id").GetString());
        var after = await ReviewFaultAsync(faultId);
        Assert.Equal(FaultStatus.Detected, after.FaultStatus);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal(before.Note, after.Note);
        Assert.Null(after.ConfirmedBy);
        Assert.Null(after.ConfirmedAt);
        Assert.Equal(1, await factory.QueryAsync(db => db.Set<Fault>().IgnoreQueryFilters().CountAsync(f => f.PoleId == pole)));
    }

    [Fact]
    public async Task Accepted_detected_QR_fault_appears_in_reads_and_can_be_confirmed_by_Manager_PATCH()
    {
        var (pole, report) = await FiledAsync("lamp_out", photo: true);
        using var manager = await ManagerAsync();
        // Store the stub's hint before acceptance, for the screening statistics regression.
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"{Queue}/{report}")).StatusCode);
        var faultId = await AcceptFaultAsync(manager, report);
        var fault = await ReviewFaultAsync(faultId);
        var page = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/faults?pole_id={pole}&status=detected&source_channel=field_report");
        Assert.Equal(faultId, Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("fault_id").GetString());
        var map = await manager.GetFromJsonAsync<JsonElement>("/api/v1/map/poles?bbox=107.5,11.4,107.51,11.41");
        var properties = Assert.Single(map.GetProperty("features").EnumerateArray(),
            p => p.GetProperty("properties").GetProperty("pole_id").GetString() == pole).GetProperty("properties");
        Assert.Equal(1, properties.GetProperty("open_fault_count").GetInt32());
        Assert.Equal("unknown", properties.GetProperty("fixture_status").GetString());
        var feedback = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/statistics/citizen-feedback?segment_id={fault.SegmentId}");
        var row = Assert.Single(feedback.GetProperty("rows").EnumerateArray());
        Assert.Equal(1, row.GetProperty("accepted").GetInt32());
        Assert.Equal(1, row.GetProperty("total").GetInt32());
        var screening = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/statistics/citizen-screening?segment_id={fault.SegmentId}");
        var source = Assert.Single(screening.GetProperty("sources").EnumerateArray());
        Assert.Equal(1, source.GetProperty("by_status").GetProperty("accepted").GetInt32());
        Assert.Equal(1, source.GetProperty("agreement").GetProperty("cv_off_upheld").GetInt32());

        var confirmed = await manager.PatchAsJsonAsync($"/api/v1/faults/{faultId}", new { fault_status = "confirmed" });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var saved = await ReviewFaultAsync(faultId);
        Assert.Equal(FaultStatus.Confirmed, saved.FaultStatus);
        Assert.Equal(factory.ManagerUserId, saved.ConfirmedBy);
        Assert.NotNull(saved.ConfirmedAt);

        var repair = await ReviewRequestAsync(manager, "/api/v1/work-orders",
            new { task_kind = "repair", title = "Manual confirmation is insufficient", fault_ids = new[] { faultId } }, HttpStatusCode.Conflict);
        Assert.Equal("INSPECTION_REQUIRED", repair.GetProperty("error").GetProperty("code").GetString());

        var preview = await ReviewRequestAsync(manager, "/api/v1/work-orders/auto-dispatch/preview",
            new { commune_id = factory.CommuneId, task_kinds = new[] { "inspection", "repair" } });
        var proposed = Assert.Single(preview.GetProperty("proposals").EnumerateArray(),
            x => x.GetProperty("fault_ids").EnumerateArray().Any(id => id.GetString() == faultId));
        Assert.Equal("inspection", proposed.GetProperty("task_kind").GetString());

        var suggestions = "/api/v1/work-orders/suggestions/items";
        var inspections = await manager.GetFromJsonAsync<JsonElement>($"{suggestions}?kind=fault_inspection&segment_id={fault.SegmentId}");
        var suggested = Assert.Single(inspections.GetProperty("items").EnumerateArray(),
            x => x.GetProperty("fault_id").GetString() == faultId);
        Assert.Equal("confirmed", suggested.GetProperty("fault_status").GetString());
        var repairs = await manager.GetFromJsonAsync<JsonElement>($"{suggestions}?kind=fault_repair&segment_id={fault.SegmentId}");
        Assert.DoesNotContain(repairs.GetProperty("items").EnumerateArray(), x => x.GetProperty("fault_id").GetString() == faultId);
    }

    private async Task<string> AcceptFaultAsync(HttpClient manager, string report)
        => (await ReviewRequestAsync(manager, $"{Queue}/{report}/accept", new { submission_count = 1, fault_type = "lamp_out" }))
            .GetProperty("fault_id").GetString()!;

    private Task<Fault> ReviewFaultAsync(string id) => factory.QueryAsync(db => db.Set<Fault>().IgnoreQueryFilters().AsNoTracking()
        .SingleAsync(f => f.FaultId == id));

    private static async Task<JsonElement> ReviewRequestAsync(HttpClient client, string path, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await client.PostAsJsonAsync(path, body);
        var json = await Read(response);
        Assert.True(response.StatusCode == expected, $"POST {path}: expected {expected}, got {response.StatusCode}: {json}");
        return json;
    }
}
