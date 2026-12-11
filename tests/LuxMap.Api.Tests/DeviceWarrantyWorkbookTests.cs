using System.Net;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Import;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class DeviceWarrantyWorkbookTests(AssetImportFixture fixture) : AssetWorkbookTestContext(fixture)
{
    [Fact]
    public async Task Cabinet_dates_round_trip_blank_and_old_workbooks_keep_and_preview_does_not_write()
    {
        var expiry = new DateOnly(2028, 12, 10);
        var sheet = AssetWorkbookFile.Asset(ImportKind.Cabinets, Row(("external_ref", "DW-CAB"), ("cabinet_name", "Warranty"),
            ("geom_wkt", "POINT(106.49 10.97)"), ("warranty_expiry", expiry.ToDateTime(TimeOnly.MinValue).ToOADate())));
        Committed(await Import(sheet));
        async Task<(DateOnly? Expiry, DateTime Stamp)> Stored() => await Fixture.QueryAsync(async db =>
        {
            var row = await db.Set<ElectricalCabinet>().IgnoreQueryFilters().SingleAsync(c => c.CommuneId == Commune);
            return (row.WarrantyExpiry, row.UpdatedAt);
        });
        Assert.Equal(expiry, (await Stored()).Expiry);
        var before = await Stored();
        using var client = Client();
        using var export = await client.GetAsync("/api/v1/assets/export/workbook?commune_id=" + Commune);
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var reviewed = await PreviewWorkbook(await export.Content.ReadAsByteArrayAsync());
        Assert.Equal("ready", reviewed.GetProperty("status").GetString());
        Assert.Equal(1, reviewed.GetProperty("summary").GetProperty("unchanged").GetInt32());
        Assert.Equal(before, await Stored());
        sheet.Rows[0].Cells["warranty_expiry"] = null;
        Committed(await Import(sheet));
        Assert.Equal(before, await Stored());
        var old = sheet with { Columns = sheet.Columns.Where(c => c != "warranty_expiry").ToArray() };
        Committed(await Import(old));
        Assert.Equal(before, await Stored());
        sheet.Rows[0].Cells["warranty_expiry"] = "2029-01-01";
        using var preview = await Upload(AssetWorkbookFile.Create(sheet), commune: Commune, dryRun: true);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(before, await Stored());
        Committed(await Import(sheet));
        Assert.Equal(new DateOnly(2029, 1, 1), (await Stored()).Expiry);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData(47000.5)]
    public async Task Delete_ignores_warranty_even_when_invalid_and_old_action_column_stays_compatible(object invalid)
    {
        var sheet = AssetWorkbookFile.Asset(ImportKind.Cabinets, Row(("external_ref", "DW-DELETE"), ("cabinet_name", "Delete"),
            ("geom_wkt", "POINT(106.49 10.97)"), ("warranty_expiry", "2028-01-01")));
        Committed(await Import(sheet));
        var deletion = AssetWorkbookFile.Asset(ImportKind.Cabinets,
            Row(("external_ref", "DW-DELETE"), ("action", "delete"), ("warranty_expiry", invalid)));
        var result = await Import(deletion); Committed(result);
        Assert.Equal(1, result.GetProperty("cabinets").GetProperty("deleted").GetInt32());
    }
}
