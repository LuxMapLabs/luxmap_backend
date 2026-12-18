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
            Assert.True(pole.IsOwned); Assert.Equal("Bê tông cốt thép", pole.Material);
            Assert.Equal(8.5, pole.HeightM); Assert.Equal(200, pole.CrossSectionSizeMm); Assert.Equal("Tròn", pole.CrossSectionShape);
            return pole.PoleId;
        });
        var detail = await client.GetFromJsonAsync<JsonElement>("/api/v1/assets/poles/" + id);
        Assert.Equal(8.5, detail.GetProperty("pole").GetProperty("height_m").GetDouble());
        var map = await client.GetFromJsonAsync<JsonElement>("/api/v1/map/poles/" + id);
        Assert.True(map.GetProperty("is_owned").GetBoolean());
        Assert.Equal("Tròn", map.GetProperty("cross_section_shape").GetString());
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


    private Dictionary<string, object?> Body() => new() {
        ["commune_id"] = Commune, ["segment_id"] = null, ["data_source"] = "public_imagery",
        ["geom_wkt"] = "POINT(106.49 10.97)", ["note"] = null, ["external_ref"] = "FREE-TEXT",
        ["material"] = "  Thép mạ kẽm  ", ["cross_section_shape"] = "  Lục giác  ", ["cross_section_size_mm"] = 200,
    };

    [Fact]
    public async Task Free_text_is_trimmed_read_on_all_surfaces_and_null_blank_or_omission_are_distinct()
    {
        using var client = Client(); var body = Body();
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var url = created.Headers.Location!.ToString();
        var detail = (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("pole");
        Assert.Equal("Thép mạ kẽm", detail.GetProperty("material").GetString());
        Assert.Equal("Lục giác", detail.GetProperty("cross_section_shape").GetString());
        Assert.False(detail.TryGetProperty("material_other", out _)); Assert.False(detail.TryGetProperty("cross_section_shape_other", out _));
        var id = detail.GetProperty("pole_id").GetString();
        var map = await client.GetFromJsonAsync<JsonElement>("/api/v1/map/poles/" + id);
        Assert.Equal("Lục giác", map.GetProperty("cross_section_shape").GetString());
        Assert.False(map.TryGetProperty("cross_section_shape_other", out _));
        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/assets/poles?commune_id=" + Commune);
        Assert.Equal("Thép mạ kẽm", Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("material").GetString());
        foreach (var key in new[] { "material", "cross_section_shape", "cross_section_size_mm" }) body.Remove(key);
        using var kept = await client.PutAsJsonAsync(url, body); Assert.Equal(HttpStatusCode.NoContent, kept.StatusCode);
        detail = (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("pole");
        Assert.Equal("Lục giác", detail.GetProperty("cross_section_shape").GetString());
        body["material"] = "   "; body["cross_section_shape"] = null; body["cross_section_size_mm"] = null;
        using var cleared = await client.PutAsJsonAsync(url, body); Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        detail = (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("pole");
        foreach (var key in new[] { "material", "cross_section_shape", "cross_section_size_mm" }) Assert.Equal(JsonValueKind.Null, detail.GetProperty(key).ValueKind);
    }

    [Theory]
    [InlineData("material")]
    [InlineData("cross_section_shape")]
    public async Task Text_length_and_json_type_are_validated_on_post_and_put(string field)
    {
        using var client = Client(); var body = Body(); body[field] = new string('A', 128);
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode); var url = created.Headers.Location!.ToString();
        foreach (var value in new object[] { new string('A', 129), 123, true })
        {
            body[field] = value;
            using var invalid = await client.PutAsJsonAsync(url, body); Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            var postBody = new Dictionary<string, object?>(body) { ["external_ref"] = "INVALID-" + Guid.NewGuid().ToString("N") };
            using var invalidPost = await client.PostAsJsonAsync("/api/v1/assets/poles", postBody); Assert.Equal(HttpStatusCode.BadRequest, invalidPost.StatusCode);
        }
    }

    [Fact]
    public async Task Free_text_excel_updates_roundtrips_and_blank_cells_preserve_existing_values()
    {
        using var client = Client(); var body = Body();
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body); Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var sheet = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Chất liệu trụ", "Hình dạng tiết diện trụ"],
            [(2, Row(("Mã cột", "FREE-TEXT"), ("Chất liệu trụ", "  Gang đúc  "), ("Hình dạng tiết diện trụ", "Bát giác")))]);
        var preview = await PreviewWorkbook(AssetWorkbookFile.Create(sheet));
        var conflict = Assert.Single(preview.GetProperty("conflicts").EnumerateArray());
        Assert.Contains(conflict.GetProperty("changed_fields").EnumerateArray(), f => f.GetProperty("field").GetString() == "material");
        using var commit = await client.PostAsJsonAsync("/api/v1/assets/import/workbook/commit", new {
            import_session_id = preview.GetProperty("import_session_id").GetGuid(),
            decisions = new[] { new { conflict_id = conflict.GetProperty("conflict_id").GetString(), action = "USE_IMPORTED" } },
        });
        Assert.Equal(HttpStatusCode.OK, commit.StatusCode);
        var bytes = await client.GetByteArrayAsync("/api/v1/assets/export/workbook?commune_id=" + Commune);
        var cells = PoleCells(bytes); Assert.Equal("Gang đúc", cells["Chất liệu trụ"]); Assert.Equal("Bát giác", cells["Hình dạng tiết diện trụ"]);
        Assert.False(cells.ContainsKey("Chất liệu khác")); Assert.False(cells.ContainsKey("Hình dạng tiết diện khác"));
        var roundtrip = await PreviewWorkbook(bytes); Assert.Equal("ready", roundtrip.GetProperty("status").GetString());
        var blank = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Chất liệu trụ", "Hình dạng tiết diện trụ"], [(2, Row(("Mã cột", "FREE-TEXT")))]);
        var unchanged = await PreviewWorkbook(AssetWorkbookFile.Create(blank)); Assert.Equal("ready", unchanged.GetProperty("status").GetString());
        Assert.Empty(unchanged.GetProperty("conflicts").EnumerateArray());
    }

    [Theory]
    [InlineData("Chất liệu trụ", "material")]
    [InlineData("Hình dạng tiết diện trụ", "cross_section_shape")]
    public async Task Preview_checks_free_text_length_without_requiring_measurement_description(string column, string field)
    {
        AssetWorkbookFile.Sheet Sheet(string text) => new("Cột điện", ["Mã cột", "Vị trí cột", column, "Kích thước ngang trụ (mm)"],
            [(2, Row(("Mã cột", "TEXT-PREVIEW"), ("Vị trí cột", "POINT(106.49 10.97)"), (column, text), ("Kích thước ngang trụ (mm)", 200)))]);
        var good = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet(new string('A', 128)))); Assert.Empty(good.GetProperty("errors").EnumerateArray());
        var bad = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet(new string('A', 129))));
        Assert.Contains(bad.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == field);
    }

    [Fact]
    public async Task New_unlocated_poles_still_require_location_notes()
    {
        var sheet = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Chất liệu trụ", "Hình dạng tiết diện trụ", "Ghi chú"],
            [(2, Row(("Mã cột", "NO-GPS"), ("Chất liệu trụ", "Composite"), ("Hình dạng tiết diện trụ", "Lục giác")))]);
        var bad = await PreviewWorkbook(AssetWorkbookFile.Create(sheet));
        Assert.Contains(bad.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == "note");
        sheet.Rows[0].Cells["Ghi chú"] = "Cạnh cổng trường";
        var good = await PreviewWorkbook(AssetWorkbookFile.Create(sheet)); Assert.Empty(good.GetProperty("errors").EnumerateArray());
    }

    [Theory]
    [InlineData("Chiều cao trụ (m)", -1)]
    [InlineData("Kích thước ngang trụ (mm)", 0)]
    public async Task Invalid_workbook_dimensions_are_rejected_at_preview(string field, double value)
    {
        var sheet = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Ghi chú", field], [(2, Row(("Mã cột", "INVALID"), ("Ghi chú", "Chưa có GPS"), (field, value)))]);
        var preview = await PreviewWorkbook(AssetWorkbookFile.Create(sheet)); Assert.Equal("invalid", preview.GetProperty("status").GetString());
    }

    private static Dictionary<string, string> PoleCells(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var book = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(stream, false);
        var sheet = book.WorkbookPart!.Workbook!.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().Single(s => s.Name == "Cột điện");
        var part = (DocumentFormat.OpenXml.Packaging.WorksheetPart)book.WorkbookPart!.GetPartById(sheet.Id!);
        string Column(DocumentFormat.OpenXml.Spreadsheet.Cell cell) => new(cell.CellReference!.Value!.TakeWhile(char.IsLetter).ToArray());
        string Text(DocumentFormat.OpenXml.Spreadsheet.Cell cell) => cell.DataType?.Value == DocumentFormat.OpenXml.Spreadsheet.CellValues.SharedString
            ? book.WorkbookPart.SharedStringTablePart!.SharedStringTable!.Elements<DocumentFormat.OpenXml.Spreadsheet.SharedStringItem>().ElementAt(int.Parse(cell.InnerText)).InnerText : cell.InnerText;
        var rows = part.Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Row>().ToArray();
        var headers = rows.Single(r => r.RowIndex?.Value == 1).Elements<DocumentFormat.OpenXml.Spreadsheet.Cell>().ToDictionary(Column, Text);
        return rows.Single(r => r.RowIndex?.Value == 2).Elements<DocumentFormat.OpenXml.Spreadsheet.Cell>()
            .Where(c => c.InnerText.Length > 0).ToDictionary(c => headers[Column(c)], Text);
    }

}

public sealed class PolePhysicalInputTests
{
    [Theory]
    [InlineData("height_m", "0")]
    [InlineData("height_m", "-2")]
    [InlineData("cross_section_size_mm", "0")]
    [InlineData("material", "123")]
    [InlineData("cross_section_shape", "true")]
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
