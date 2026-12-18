using System.Net;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Contracts.Enums;
using NetTopologySuite.Geometries;

namespace LuxMap.Api.Tests;

public partial class WorkOrderTests
{
    /// <summary>CABINET-RETIRE: the case that started it — a cabinet with maintenance history, which delete refuses.</summary>
    [Fact]
    public async Task A_maintained_cabinet_is_retired_once_its_order_is_released_and_takes_no_new_order()
    {
        var cabinet = await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            var row = new ElectricalCabinet { CommuneId = home, CabinetName = "Retiring cabinet", DataSource = DataSource.Field,
                Geom = new Point(108.005, 16.005) { SRID = 4326 }, MaintenanceIntervalMonths = 1, InstallDate = new DateOnly(2025, 1, 1) };
            db.Add(row);
            await db.SaveChangesAsync();
            return row.CabinetId;
        });
        var route = $"/api/v1/assets/cabinets/{cabinet}";
        var order = await MaintenanceOrder([MaintenanceTarget("cabinet", cabinet)]);

        var held = await clients["manager"].PutAsync(route + "/retirement", null);
        Assert.Equal(HttpStatusCode.Conflict, held.StatusCode);
        Assert.Contains(order, await held.Content.ReadAsStringAsync());

        await Send("a", "POST", $"/{order}/start", new { }, 200);
        await Send("a", "POST", $"/{order}/complete", new { report_note = "Cabinet maintained before removal" }, 200);
        await Send("manager", "POST", $"/{order}/verify", new { }, 200);
        var due = $"/api/v1/assets/maintenance-due?asset_id={cabinet}&asset_kind=cabinet&status=upcoming,due,overdue";
        Assert.Contains(cabinet, await clients["manager"].GetStringAsync(due));

        Assert.Equal(HttpStatusCode.NoContent, (await clients["manager"].PutAsync(route + "/retirement", null)).StatusCode);

        Assert.DoesNotContain(cabinet, await clients["manager"].GetStringAsync(due));
        Assert.DoesNotContain(cabinet, await clients["manager"].GetStringAsync($"/api/v1/statistics/asset-warranty?commune_id={home}&page_size=200"));
        Assert.Contains(order, await clients["manager"].GetStringAsync($"/api/v1/assets/maintenance?asset_kind=cabinet&asset_id={cabinet}"));
        await Send("manager", "POST", "", new { task_kind = "maintenance", title = "Too late",
            asset_targets = new[] { MaintenanceTarget("cabinet", cabinet) } }, 409, "CABINET_RETIRED", auditExpected: 0);
        Assert.Equal(HttpStatusCode.Conflict, (await clients["manager"].DeleteAsync(route)).StatusCode);
    }
}
