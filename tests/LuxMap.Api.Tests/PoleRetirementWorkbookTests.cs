using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Import;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class PoleRetirementWorkbookTests(AssetImportFixture fixture) : AssetWorkbookTestContext(fixture)
{
    private static AssetWorkbookFile.Sheet Poles() => AssetWorkbookFile.Asset(ImportKind.Poles,
        Row(("external_ref", "REUSE-POLE"), ("geom_wkt", "POINT(106.49 10.97)")));
    private static AssetWorkbookFile.Sheet Lamps()
    {
        string[] columns = ["Gắn trên cột", "Mã đèn thực tế", "Nguồn điện", "Công suất (W)", "Ngày lắp"];
        return new("Bóng đèn", columns, [(2, Row((columns[0], "REUSE-POLE"), (columns[1], "REUSE-LAMP"),
            (columns[2], "grid"), (columns[3], 60), (columns[4], "2025-01-01")))]);
    }

    private async Task<JsonElement> ReviewAndCommit(params AssetWorkbookFile.Sheet[] sheets)
    {
        var preview = await PreviewWorkbook(AssetWorkbookFile.Create(sheets));
        using var client = Client();
        var response = await client.PostAsJsonAsync("/api/v1/assets/import/workbook/commit", new
        {
            import_session_id = preview.GetProperty("import_session_id").GetGuid(),
            decisions = preview.GetProperty("conflicts").EnumerateArray().Select(c => new
            {
                conflict_id = c.GetProperty("conflict_id").GetString(), action = "MERGE_BRANCH",
            }).ToArray(),
        });
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Workbook_reuses_retired_pole_and_lamp_codes_without_rewriting_the_old_installation()
    {
        Assert.Equal(2, (await ReviewAndCommit(Poles(), Lamps())).GetProperty("summary").GetProperty("inserted").GetInt32());
        var old = await PoleId();
        using var client = Client();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync($"/api/v1/assets/poles/{old}/retirement", null)).StatusCode);
        var again = await ReviewAndCommit(Poles(), Lamps());
        Assert.Equal(2, again.GetProperty("summary").GetProperty("inserted").GetInt32());
        var replacement = await PoleId();
        Assert.NotEqual(old, replacement);
        var rows = await Fixture.QueryAsync(db => db.Set<Fixture>().IgnoreQueryFilters().Where(f => f.CommuneId == Commune).ToListAsync());
        Assert.Contains(rows, f => f.PoleId == old && f.RemovedDate != null && f.LampCode == "REUSE-LAMP");
        Assert.Contains(rows, f => f.PoleId == replacement && f.RemovedDate == null && f.LampCode == "REUSE-LAMP");
        var replay = await ReviewAndCommit(Poles(), Lamps());
        Assert.Equal(2, replay.GetProperty("summary").GetProperty("unchanged").GetInt32());
        // Reviewed matching sees only current records, so duplicate historical lamp codes cannot break its dictionary.
        var review = await PreviewWorkbook(AssetWorkbookFile.Create(Poles(), Lamps()));
        Assert.Equal("ready", review.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Both_create_and_csv_can_reuse_a_retired_poles_external_reference()
    {
        Assert.True((await Import(Poles())).GetProperty("committed").GetBoolean());
        var old = await PoleId();
        using var client = Client();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync($"/api/v1/assets/poles/{old}/retirement", null)).StatusCode);
        var created = await client.PostAsJsonAsync("/api/v1/assets/poles", new
        {
            external_ref = "REUSE-POLE", commune_id = Commune, geom_wkt = "POINT(106.49 10.97)", data_source = "public_imagery",
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var replacement = await PoleId();
        Assert.NotEqual(old, replacement);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync($"/api/v1/assets/poles/{replacement}/retirement", null)).StatusCode);
        var csv = await AssetImportTests.ImportAsync(client, "poles", "poles.csv",
            $"external_ref,commune_id,geom_wkt,data_source\nREUSE-POLE,{Commune},POINT(106.49 10.97),public_imagery");
        Assert.Equal(1, csv.GetProperty("inserted").GetInt32());
        Assert.NotEqual(replacement, await PoleId());
    }

    [Fact]
    public async Task A_retired_reference_without_a_replacement_is_a_row_error_not_a_failed_batch_write()
    {
        Assert.True((await Import(Poles())).GetProperty("committed").GetBoolean());
        using var client = Client();
        var old = await PoleId();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync($"/api/v1/assets/poles/{old}/retirement", null)).StatusCode);
        var result = await Import(AssetWorkbookFile.Asset(ImportKind.Fixtures,
            Row(("pole_external_ref", "REUSE-POLE"), ("fixture_type", "led_road_lamp"), ("power_source", "grid"),
                ("lamp_watt", 60), ("install_date", "2025-01-01"))));
        Assert.False(result.GetProperty("committed").GetBoolean());
        Assert.Contains("pole_retired", Assert.Single(result.GetProperty("rows").EnumerateArray()).GetProperty("message").GetString());
        Assert.Equal(0, await Fixture.QueryAsync(db => db.Set<Fixture>().IgnoreQueryFilters().CountAsync(f => f.CommuneId == Commune)));
    }

    private Task<string> PoleId() => Fixture.QueryAsync(db => db.Set<Pole>().IgnoreQueryFilters()
        .Where(p => p.CommuneId == Commune && p.RetiredAt == null).Select(p => p.PoleId).SingleAsync());
}
