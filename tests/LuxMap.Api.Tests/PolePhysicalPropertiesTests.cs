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

    private Dictionary<string, object?> PhysicalBody(string? note) => new() {
        ["commune_id"] = Commune, ["segment_id"] = null, ["data_source"] = "field",
        ["geom_wkt"] = "POINT(106.49 10.97)", ["note"] = note,
        ["external_ref"] = "PHYSICAL-NOTE", ["height_m"] = 8.5,
        ["cross_section_shape"] = "other", ["cross_section_size_mm"] = 200,
        ["cross_section_shape_other"] = "Lục giác, đo giữa hai mặt đối diện tại chân trụ",
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Other_section_with_size_requires_shape_description_even_when_location_note_and_gps_exist(string? description)
    {
        using var client = Client(); var body = PhysicalBody("Trụ cạnh cổng trường");
        body["cross_section_shape_other"] = description;
        using var response = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("cross_section_shape_other", error.GetProperty("error").GetProperty("details").GetProperty("field").GetString());
    }

    [Fact]
    public async Task Put_checks_final_description_state_while_location_note_is_independent()
    {
        using var client = Client(); var body = PhysicalBody("Trụ cạnh cổng trường");
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var url = created.Headers.Location!.ToString();
        body.Remove("cross_section_shape"); body.Remove("cross_section_size_mm"); body.Remove("cross_section_shape_other");
        body["note"] = null;
        using var preserved = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, preserved.StatusCode);
        foreach (var note in new string?[] { null, "   ", "Ghi chú hiện trường mới" })
        {
            using var changedNote = await client.PutAsJsonAsync(url + "/note", new { note });
            Assert.Equal(HttpStatusCode.OK, changedNote.StatusCode);
        }
        foreach (var description in new string?[] { null, "   " })
        {
            body["cross_section_shape_other"] = description;
            using var denied = await client.PutAsJsonAsync(url, body);
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
            var error = await denied.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("cross_section_shape_other", error.GetProperty("error").GetProperty("details").GetProperty("field").GetString());
        }
        var unchanged = await client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal("Lục giác, đo giữa hai mặt đối diện tại chân trụ", unchanged.GetProperty("pole").GetProperty("cross_section_shape_other").GetString());
        body.Remove("cross_section_shape_other"); body["cross_section_shape"] = "round";
        using var round = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, round.StatusCode);
        body["cross_section_shape"] = "other";
        using var deniedOther = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.BadRequest, deniedOther.StatusCode);
        body["cross_section_size_mm"] = null;
        using var withoutSize = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, withoutSize.StatusCode);
        // Legacy records may lack the new description; editing only their location note remains allowed.
        await Fixture.QueryAsync(async db => { await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE pole SET cross_section_size_mm = 200, cross_section_shape_other = NULL WHERE commune_id = {Commune} AND external_ref = 'PHYSICAL-NOTE'"); return true; });
        using var legacyNote = await client.PutAsJsonAsync(url + "/note", new { note = (string?)null });
        Assert.Equal(HttpStatusCode.OK, legacyNote.StatusCode);
    }

    [Theory]
    [InlineData("Chiều cao trụ (m)", "height_m")]
    [InlineData("Kích thước ngang trụ (mm)", "cross_section_size_mm")]
    public async Task Preview_rejects_text_measurements_but_numeric_precision_does_not_create_a_diff(string label, string key)
    {
        using var client = Client();
        var body = PhysicalBody("Đo ngang chân trụ");
        body["cross_section_shape"] = "round";
        body.Remove("cross_section_shape_other");
        body["data_source"] = "public_imagery";
        body[key] = 8.5;
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        AssetWorkbookFile.Sheet Sheet(object value) => new("Cột điện", ["Mã cột", label],
            [(2, Row(("Mã cột", "PHYSICAL-NOTE"), (label, value)))]);
        var text = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet("8.50")));
        Assert.Equal("invalid", text.GetProperty("status").GetString());
        Assert.Contains(text.GetProperty("errors").EnumerateArray(), e =>
            e.GetProperty("field").GetString() == key && e.GetProperty("row").GetInt32() == 2);
        var numeric = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet(8.50)));
        Assert.Equal("ready", numeric.GetProperty("status").GetString());
        Assert.Empty(numeric.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(1, numeric.GetProperty("summary").GetProperty("unchanged").GetInt32());
    }

    [Fact]
    public async Task Preview_requires_shape_description_for_new_and_existing_other_sections_with_size()
    {
        AssetWorkbookFile.Sheet Sheet(string code, string? description, string? locationNote = null) => new("Cột điện",
            ["Mã cột", "Vị trí cột", "Hình dạng tiết diện trụ", "Kích thước ngang trụ (mm)", "Hình dạng tiết diện khác", "Ghi chú"],
            [(2, Row(("Mã cột", code), ("Vị trí cột", "POINT(106.49 10.97)"),
                ("Hình dạng tiết diện trụ", "Khác"), ("Kích thước ngang trụ (mm)", 200),
                ("Hình dạng tiết diện khác", description), ("Ghi chú", locationNote)))]);
        var invalid = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet("NEW-OTHER", null, "Trụ cạnh cổng trường")));
        Assert.Equal("invalid", invalid.GetProperty("status").GetString());
        Assert.Contains(invalid.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == "cross_section_shape_other");
        var valid = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet("NEW-OTHER", "Lục giác, đo ngang giữa hai mặt đối diện")));
        Assert.Empty(valid.GetProperty("errors").EnumerateArray());
        using var client = Client();
        using var committed = await client.PostAsJsonAsync("/api/v1/assets/import/workbook/commit", new {
            import_session_id = valid.GetProperty("import_session_id").GetGuid(),
            decisions = valid.GetProperty("conflicts").EnumerateArray().Select(c => new {
                conflict_id = c.GetProperty("conflict_id").GetString(), action = "MERGE_BRANCH" }).ToArray(),
        });
        Assert.Equal(HttpStatusCode.OK, committed.StatusCode);
        var retained = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet("NEW-OTHER", null)));
        Assert.Equal("ready", retained.GetProperty("status").GetString());
        await Fixture.QueryAsync(async db => {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE pole SET cross_section_shape_other = NULL WHERE commune_id = {Commune} AND external_ref = 'NEW-OTHER'");
            return true;
        });
        var partial = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Chiều cao trụ (m)"],
            [(2, Row(("Mã cột", "NEW-OTHER"), ("Chiều cao trụ (m)", 9)))]);
        invalid = await PreviewWorkbook(AssetWorkbookFile.Create(partial));
        Assert.Equal("invalid", invalid.GetProperty("status").GetString());
        Assert.Contains(invalid.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == "cross_section_shape_other");
    }

    [Fact]
    public async Task A_new_unlocated_pole_still_requires_a_location_note_in_excel()
    {
        var sheet = new AssetWorkbookFile.Sheet("Cột điện",
            ["Mã cột", "Hình dạng tiết diện trụ", "Kích thước ngang trụ (mm)", "Hình dạng tiết diện khác", "Ghi chú"],
            [(2, Row(("Mã cột", "NO-GPS"), ("Hình dạng tiết diện trụ", "Khác"), ("Kích thước ngang trụ (mm)", 200),
                ("Hình dạng tiết diện khác", "Lục giác, đo giữa hai mặt đối diện")))]);
        var invalid = await PreviewWorkbook(AssetWorkbookFile.Create(sheet));
        Assert.Equal("invalid", invalid.GetProperty("status").GetString());
        Assert.Contains(invalid.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == "note");
        sheet.Rows[0].Cells["Ghi chú"] = "Trụ cạnh cổng trường";
        var valid = await PreviewWorkbook(AssetWorkbookFile.Create(sheet));
        Assert.Empty(valid.GetProperty("errors").EnumerateArray());
    }

    [Fact]
    public async Task Other_labels_are_trimmed_returned_preserved_cleared_and_removed_on_standard_choices()
    {
        using var client = Client();
        var body = PhysicalBody("Đo giữa hai mặt đối diện");
        body["material"] = "other"; body["material_other"] = "  Composite  "; body["cross_section_shape_other"] = "  Lục giác  ";
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var url = created.Headers.Location!.ToString();
        var detail = await client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal("Composite", detail.GetProperty("pole").GetProperty("material_other").GetString());
        Assert.Equal("Lục giác", detail.GetProperty("pole").GetProperty("cross_section_shape_other").GetString());
        var id = detail.GetProperty("pole").GetProperty("pole_id").GetString();
        var map = await client.GetFromJsonAsync<JsonElement>("/api/v1/map/poles/" + id);
        Assert.Equal("Lục giác", map.GetProperty("cross_section_shape_other").GetString());
        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/assets/poles?commune_id=" + Commune);
        Assert.Equal("Composite", Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("material_other").GetString());
        body.Remove("material_other"); body.Remove("cross_section_shape_other");
        using var kept = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, kept.StatusCode);
        detail = await client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal("Lục giác", detail.GetProperty("pole").GetProperty("cross_section_shape_other").GetString());
        body["cross_section_size_mm"] = null;
        body["material_other"] = null; body["cross_section_shape_other"] = "   ";
        using var cleared = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        detail = await client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("pole").GetProperty("material_other").ValueKind);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("pole").GetProperty("cross_section_shape_other").ValueKind);
        body["material_other"] = "Composite"; body["cross_section_shape_other"] = "Lục giác";
        using var restored = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, restored.StatusCode);
        body.Remove("material_other"); body.Remove("cross_section_shape_other");
        body["material"] = "steel"; body["cross_section_shape"] = "polygon";
        using var standard = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, standard.StatusCode);
        detail = await client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("pole").GetProperty("material_other").ValueKind);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("pole").GetProperty("cross_section_shape_other").ValueKind);
    }

    [Theory]
    [InlineData("material_other", "material", "steel")]
    [InlineData("cross_section_shape_other", "cross_section_shape", "round")]
    public async Task Other_labels_only_accept_text_up_to_128_for_other_choices(string field, string choice, string standard)
    {
        using var client = Client();
        var body = PhysicalBody("Đo cạnh chân trụ"); body["material"] = "other";
        body[field] = new string('A', 129);
        using var tooLong = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        var error = await tooLong.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(field, error.GetProperty("error").GetProperty("details").GetProperty("field").GetString());
        body[field] = 42;
        using var wrongType = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);
        body[field] = "Tên riêng"; body[choice] = standard;
        using var wrongChoice = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.BadRequest, wrongChoice.StatusCode);
        body[field] = new string('A', 128); body[choice] = "other";
        using var allowed = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
    }

    [Fact]
    public async Task A_shape_description_with_size_allows_null_note_and_missing_description_requires_null_size()
    {
        using var client = Client(); var body = PhysicalBody(null);
        body["cross_section_shape_other"] = "Lục giác, đo giữa hai mặt đối diện";
        using var allowed = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
        var url = allowed.Headers.Location!.ToString();
        body["cross_section_shape_other"] = null;
        using var denied = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        body["cross_section_size_mm"] = null;
        using var noSize = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, noSize.StatusCode);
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

    [Fact]
    public async Task Excel_other_labels_update_export_roundtrip_and_clear_with_the_parent_choice()
    {
        using var client = Client(); var body = PhysicalBody("Đo giữa hai mặt đối diện");
        body["data_source"] = "public_imagery"; body["material"] = "other";
        body["material_other"] = "Composite"; body["cross_section_shape_other"] = "Lục giác";
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode); var url = created.Headers.Location!.ToString();
        var oldFile = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột"], [(2, Row(("Mã cột", "PHYSICAL-NOTE")))]);
        var unchanged = await PreviewWorkbook(AssetWorkbookFile.Create(oldFile));
        Assert.Equal("ready", unchanged.GetProperty("status").GetString());
        var edited = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Chất liệu khác", "Hình dạng tiết diện khác"],
            [(2, Row(("Mã cột", "PHYSICAL-NOTE"), ("Chất liệu khác", "  Gang đúc  "), ("Hình dạng tiết diện khác", "Bát giác")))]);
        var preview = await PreviewWorkbook(AssetWorkbookFile.Create(edited));
        var conflict = Assert.Single(preview.GetProperty("conflicts").EnumerateArray());
        Assert.Contains(conflict.GetProperty("changed_fields").EnumerateArray(), f => f.GetProperty("field").GetString() == "material_other");
        using var committed = await client.PostAsJsonAsync("/api/v1/assets/import/workbook/commit", new {
            import_session_id = preview.GetProperty("import_session_id").GetGuid(),
            decisions = new[] { new { conflict_id = conflict.GetProperty("conflict_id").GetString(), action = "USE_IMPORTED" } },
        });
        Assert.Equal(HttpStatusCode.OK, committed.StatusCode);
        var bytes = await client.GetByteArrayAsync("/api/v1/assets/export/workbook?commune_id=" + Commune);
        var cells = PoleCells(bytes);
        Assert.Equal("Gang đúc", cells["Chất liệu khác"]); Assert.Equal("Bát giác", cells["Hình dạng tiết diện khác"]);
        var roundtrip = await PreviewWorkbook(bytes);
        Assert.Equal("ready", roundtrip.GetProperty("status").GetString());
        var standard = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Chất liệu trụ", "Hình dạng tiết diện trụ"],
            [(2, Row(("Mã cột", "PHYSICAL-NOTE"), ("Chất liệu trụ", "Thép"), ("Hình dạng tiết diện trụ", "Đa giác")))]);
        preview = await PreviewWorkbook(AssetWorkbookFile.Create(standard));
        conflict = Assert.Single(preview.GetProperty("conflicts").EnumerateArray());
        Assert.Contains(conflict.GetProperty("changed_fields").EnumerateArray(), f => f.GetProperty("field").GetString() == "material_other" && f.GetProperty("incoming").ValueKind == JsonValueKind.Null);
        using var switched = await client.PostAsJsonAsync("/api/v1/assets/import/workbook/commit", new {
            import_session_id = preview.GetProperty("import_session_id").GetGuid(),
            decisions = new[] { new { conflict_id = conflict.GetProperty("conflict_id").GetString(), action = "USE_IMPORTED" } },
        });
        Assert.Equal(HttpStatusCode.OK, switched.StatusCode);
        var detail = await client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("pole").GetProperty("material_other").ValueKind);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("pole").GetProperty("cross_section_shape_other").ValueKind);
    }

    [Theory]
    [InlineData("Chất liệu trụ", "Chất liệu khác", "material_other", "Thép")]
    [InlineData("Hình dạng tiết diện trụ", "Hình dạng tiết diện khác", "cross_section_shape_other", "Tròn")]
    public async Task Preview_validates_custom_label_length_and_effective_choice(string choice, string label, string field, string standard)
    {
        AssetWorkbookFile.Sheet Sheet(string selected, string text) => new("Cột điện", ["Mã cột", "Vị trí cột", choice, label],
            [(2, Row(("Mã cột", "NEW-OTHER-LABEL"), ("Vị trí cột", "POINT(106.49 10.97)"), (choice, selected), (label, text)))]);
        var good = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet("Khác", new string('A', 128))));
        Assert.Empty(good.GetProperty("errors").EnumerateArray());
        foreach (var sheet in new[] { Sheet("Khác", new string('A', 129)), Sheet(standard, "Nội dung khác") })
        {
            var invalid = await PreviewWorkbook(AssetWorkbookFile.Create(sheet));
            Assert.Equal("invalid", invalid.GetProperty("status").GetString());
            Assert.Contains(invalid.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == field);
        }
    }

    [Fact]
    public async Task Database_rejects_custom_labels_when_the_parent_choice_is_null_or_standard()
    {
        using var client = Client(); var body = PhysicalBody("Đo giữa hai mặt đối diện");
        body["material"] = "other"; body["material_other"] = "Composite"; body["cross_section_shape_other"] = "Lục giác";
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await Fixture.QueryAsync(async db => {
            var material = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE pole SET material = NULL WHERE commune_id = {Commune} AND external_ref = 'PHYSICAL-NOTE'"));
            Assert.Equal("23514", material.SqlState); Assert.Equal("ck_pole_material_other", material.ConstraintName);
            var shape = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE pole SET cross_section_shape = 'round' WHERE commune_id = {Commune} AND external_ref = 'PHYSICAL-NOTE'"));
            Assert.Equal("23514", shape.SqlState); Assert.Equal("ck_pole_cross_section_shape_other", shape.ConstraintName);
            return true;
        });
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
