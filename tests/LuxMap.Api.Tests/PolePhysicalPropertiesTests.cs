using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Modules.Assets.Entities;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class PolePhysicalPropertiesTests(AssetImportFixture fixture) : AssetWorkbookTestContext(fixture)
{
    [Fact]
    public async Task Vietnamese_import_export_and_preview_keep_physical_fields()
    {
        using var client = Client();
        var sheet = new AssetWorkbookFile.Sheet("Cột điện",
            ["Mã cột", "Ghi chú", "Thuộc đơn vị quản lý", "Chất liệu trụ", "Chiều cao trụ (m)", "Kích thước ngang trụ (mm)", "Hình dạng tiết diện trụ"],
            [(2, Row(("Mã cột", "P-PHYSICAL"), ("Ghi chú", "Vị trí chưa khảo sát"), ("Thuộc đơn vị quản lý", "Có"),
                ("Chất liệu trụ", "Bê tông cốt thép"), ("Chiều cao trụ (m)", 8.5), ("Kích thước ngang trụ (mm)", 200),
                ("Hình dạng tiết diện trụ", "Tròn")))]);
        var preview = await PreviewWorkbook(AssetWorkbookFile.Create(sheet));
        Assert.Empty(preview.GetProperty("errors").EnumerateArray());
        using var commit = await client.PostAsJsonAsync("/api/v1/assets/import/workbook/commit", new {
            import_session_id = preview.GetProperty("import_session_id").GetGuid(),
            decisions = preview.GetProperty("conflicts").EnumerateArray().Select(c => new {
                conflict_id = c.GetProperty("conflict_id").GetString(), action = "MERGE_BRANCH" }).ToArray(),
        });
        Assert.Equal(HttpStatusCode.OK, commit.StatusCode);
        var id = await Fixture.QueryAsync(async db => {
            var pole = await db.Set<Pole>().IgnoreQueryFilters().SingleAsync(p => p.CommuneId == Commune);
            Assert.True(pole.IsOwned); Assert.Equal("reinforced_concrete", pole.Material);
            Assert.Equal(8.5, pole.HeightM); Assert.Equal(200, pole.CrossSectionSizeMm); Assert.Equal("round", pole.CrossSectionShape);
            return pole.PoleId;
        });
        var detail = await client.GetFromJsonAsync<JsonElement>("/api/v1/assets/poles/" + id);
        Assert.Equal(8.5, detail.GetProperty("pole").GetProperty("height_m").GetDouble());
        var map = await client.GetFromJsonAsync<JsonElement>("/api/v1/map/poles/" + id);
        Assert.True(map.GetProperty("is_owned").GetBoolean());
        Assert.Equal("round", map.GetProperty("cross_section_shape").GetString());
        var bytes = await client.GetByteArrayAsync("/api/v1/assets/export/workbook?commune_id=" + Commune);
        var roundtrip = await PreviewWorkbook(bytes);
        Assert.Equal("ready", roundtrip.GetProperty("status").GetString());
        Assert.Empty(roundtrip.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(1, roundtrip.GetProperty("summary").GetProperty("unchanged").GetInt32());
    }

    [Fact]
    public async Task Post_put_omission_clear_and_invalid_values_obey_the_contract()
    {
        using var client = Client();
        var body = new Dictionary<string, object?> {
            ["commune_id"] = Commune, ["segment_id"] = null, ["data_source"] = "field", ["note"] = "Chân trụ",
            ["is_owned"] = true, ["material"] = "steel", ["height_m"] = 9, ["cross_section_size_mm"] = 250,
            ["cross_section_shape"] = "polygon",
        };
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var url = created.Headers.Location!.ToString();
        foreach (var key in new[] { "is_owned", "material", "height_m", "cross_section_size_mm", "cross_section_shape" }) body.Remove(key);
        using var kept = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, kept.StatusCode);
        var detail = await client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal("steel", detail.GetProperty("pole").GetProperty("material").GetString());
        Assert.Equal(9, detail.GetProperty("pole").GetProperty("height_m").GetDouble());
        body["height_m"] = -1;
        using var invalid = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        body["height_m"] = null; body["material"] = null; body["is_owned"] = false;
        using var cleared = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        detail = await client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("pole").GetProperty("height_m").ValueKind);
        Assert.False(detail.GetProperty("pole").GetProperty("is_owned").GetBoolean());
    }

    [Theory]
    [InlineData("Chiều cao trụ (m)", -1)]
    [InlineData("Kích thước ngang trụ (mm)", 0)]
    public async Task Invalid_workbook_dimensions_are_rejected_at_preview(string field, double value)
    {
        var sheet = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Ghi chú", field],
            [(2, Row(("Mã cột", "INVALID"), ("Ghi chú", "Chưa có GPS"), (field, value)))]);
        var preview = await PreviewWorkbook(AssetWorkbookFile.Create(sheet));
        Assert.Equal("invalid", preview.GetProperty("status").GetString());
        Assert.NotEmpty(preview.GetProperty("errors").EnumerateArray());
    }
}

public sealed class PolePhysicalInputTests
{
    [Theory]
    [InlineData("height_m", "0")]
    [InlineData("height_m", "-2")]
    [InlineData("material", "\"plastic\"")]
    [InlineData("cross_section_shape", "\"triangle\"")]
    [InlineData("is_owned", "null")]
    public void Invalid_input_does_not_change_any_physical_field(string field, string json)
    {
        var pole = new Pole { CommuneId = "COM-TEST", IsOwned = true, Material = "steel", HeightM = 8 };
        using var doc = JsonDocument.Parse(json);
        JsonElement Value(string key) => field == key ? doc.RootElement : default;
        Assert.Throws<LuxMap.Shared.Http.LuxMapException>(() => PolePhysicalInput.Apply(pole,
            Value("is_owned"), Value("material"), Value("height_m"), Value("cross_section_size_mm"), Value("cross_section_shape")));
        Assert.True(pole.IsOwned); Assert.Equal("steel", pole.Material); Assert.Equal(8, pole.HeightM);
    }
}
