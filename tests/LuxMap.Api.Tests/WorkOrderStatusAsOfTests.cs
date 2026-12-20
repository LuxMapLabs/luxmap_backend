using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Api.Tests;

// fixture-status?as_of rebuilds a past status from what each publisher leaves behind, so it is tested on the real flows.
public partial class WorkOrderTests
{
    /// <summary>
    /// Moves the pole on to a later, different observation, then asks for the night of <paramref name="observedAt"/> — only the
    /// audit trail can still answer. The pole is backdated alone, so it is the only one standing that night.
    /// </summary>
    private async Task AssertStatusAsOf(string pole, DateTime observedAt, string expected)
    {
        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var created = observedAt.AddDays(-10);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE pole SET created_at = {created} WHERE pole_id = {pole}");
            var row = await db.Set<PoleCurrentStatus>().IgnoreQueryFilters().SingleAsync(x => x.PoleId == pole);
            row.FixtureStatus = FixtureStatus.Dim;
            // Two days on, so it is outside the night asked for even when that night is tonight.
            row.LastEvaluatedAt = row.LastSeenAt = observedAt.AddDays(2);
            await db.SaveChangesAsync();
            return 0;
        });

        // A night runs noon to noon at UTC+7.
        var night = DateOnly.FromDateTime(observedAt.AddHours(-5));
        foreach (var (day, bucket) in new[] { (night, expected), (night.AddDays(-1), "never_surveyed") })
        {
            var body = await clients["manager"].GetFromJsonAsync<JsonElement>(
                $"/api/v1/statistics/fixture-status?commune_id={home}&data_source=simulated&as_of={day:yyyy-MM-dd}");
            Assert.Equal(day.ToString("yyyy-MM-dd"), body.GetProperty("as_of_night").GetString());
            var row = Assert.Single(body.GetProperty("rows").EnumerateArray());
            Assert.Equal(1, row.GetProperty("pole_count").GetInt32());
            Assert.Equal(1, row.GetProperty(bucket).GetInt32());
        }
    }

    [Fact]
    public async Task A_past_status_is_read_back_from_a_verified_repair()
    {
        var pole = await PlantPole(.2, status: FixtureStatus.Out, confidence: .91);
        var id = await CompletedStatusRepair(await PlantPoleFault(pole, FaultStatus.Confirmed));
        var completed = await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var wo = await db.Set<LuxMap.Modules.WorkOrders.Entities.WorkOrder>().IgnoreQueryFilters()
                .SingleAsync(x => x.WorkOrderId == id);
            wo.CompletedAt = wo.CompletedAt!.Value.AddDays(-3);
            wo.StartedAt = wo.CompletedAt.Value.AddMinutes(-1); wo.AssignedAt = wo.StartedAt;
            var status = await db.Set<PoleCurrentStatus>().IgnoreQueryFilters().SingleAsync(x => x.PoleId == pole);
            status.LastSeenAt = status.LastEvaluatedAt = wo.CompletedAt.Value.AddDays(-1);
            await db.SaveChangesAsync();
            return wo.CompletedAt.Value;
        });
        await Send("manager", "POST", $"/{id}/verify", new { }, 200);
        await AssertStatusAsOf(pole, completed, "normal");
    }

    [Fact]
    public async Task A_past_status_is_read_back_from_a_confirmed_pole_photo()
    {
        poleHints.Result = new("off", .91, "model-v1", "artifact-v1");
        var pole = await PlantPole(.2);
        var id = await Plant(LuxMap.Shared.Contracts.Enums.WorkOrderStatus.InProgress);
        await PoleDecision(id, await NewPolePhoto(id, pole));
        await AssertStatusAsOf(pole, new DateTime(2026, 10, 5, 14, 0, 0, DateTimeKind.Utc), "out");
    }

    [Fact]
    public async Task A_past_status_is_read_back_from_a_verified_gps_order()
    {
        var pole = await UnlocatedPole();
        var id = await StartedGps(pole);
        var at = Captured;
        await CompleteGps(id, Seen(pole, .2, "off", at));
        await Send("manager", "POST", $"/{id}/verify", new { }, 200, auditExpected: 3);
        await AssertStatusAsOf(pole, DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal), "out");
    }
}
