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
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Other_section_with_size_requires_measurement_note_even_with_gps(string? note)
    {
        using var client = Client();
        using var response = await client.PostAsJsonAsync("/api/v1/assets/poles", PhysicalBody(note));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("note", error.GetProperty("error").GetProperty("details").GetProperty("field").GetString());
    }

    [Fact]
    public async Task Put_checks_final_state_and_the_note_endpoint_cannot_clear_a_required_note()
    {
        using var client = Client();
        var body = PhysicalBody("Đo ngang chân thân trụ, không tính đế móng");
        using var created = await client.PostAsJsonAsync("/api/v1/assets/poles", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var url = created.Headers.Location!.ToString();
        body.Remove("note"); body.Remove("cross_section_shape"); body.Remove("cross_section_size_mm");
        using var preserved = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, preserved.StatusCode);
        foreach (var note in new string?[] { null, "   " })
        {
            body["note"] = note;
            using var denied = await client.PutAsJsonAsync(url, body);
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
            using var deniedNote = await client.PutAsJsonAsync(url + "/note", new { note });
            Assert.Equal(HttpStatusCode.BadRequest, deniedNote.StatusCode);
        }
        var unchanged = await client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal("Đo ngang chân thân trụ, không tính đế móng", unchanged.GetProperty("pole").GetProperty("note").GetString());
        body["note"] = null; body["cross_section_shape"] = "round";
        using var round = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, round.StatusCode);
        body["cross_section_shape"] = "other";
        using var deniedOther = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.BadRequest, deniedOther.StatusCode);
        body["cross_section_size_mm"] = null;
        using var withoutSize = await client.PutAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.NoContent, withoutSize.StatusCode);
    }

    [Theory]
    [InlineData("Chiều cao trụ (m)", "height_m")]
    [InlineData("Kích thước ngang trụ (mm)", "cross_section_size_mm")]
    public async Task Preview_rejects_text_measurements_but_numeric_precision_does_not_create_a_diff(string label, string key)
    {
        using var client = Client();
        var body = PhysicalBody("Đo ngang chân trụ");
        body["cross_section_shape"] = "round";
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
    public async Task Preview_requires_note_for_new_and_existing_other_sections_with_size()
    {
        AssetWorkbookFile.Sheet Sheet(string code, string? note) => new("Cột điện",
            ["Mã cột", "Vị trí cột", "Hình dạng tiết diện trụ", "Kích thước ngang trụ (mm)", "Ghi chú"],
            [(2, Row(("Mã cột", code), ("Vị trí cột", "POINT(106.49 10.97)"),
                ("Hình dạng tiết diện trụ", "Khác"), ("Kích thước ngang trụ (mm)", 200), ("Ghi chú", note)))]);
        var invalid = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet("NEW-OTHER", null)));
        Assert.Equal("invalid", invalid.GetProperty("status").GetString());
        Assert.Contains(invalid.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == "note");
        var valid = await PreviewWorkbook(AssetWorkbookFile.Create(Sheet("NEW-OTHER", "Đo ngang tại chân trụ")));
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
        // Simulate old data created before this validation, then verify effective values on a partial import.
        await Fixture.QueryAsync(async db => {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE pole SET note = NULL WHERE commune_id = {Commune} AND external_ref = 'NEW-OTHER'");
            return true;
        });
        var partial = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Chiều cao trụ (m)"],
            [(2, Row(("Mã cột", "NEW-OTHER"), ("Chiều cao trụ (m)", 9)))]);
        invalid = await PreviewWorkbook(AssetWorkbookFile.Create(partial));
        Assert.Equal("invalid", invalid.GetProperty("status").GetString());
        Assert.Contains(invalid.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == "note");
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
            Value("is_owned"), Value("material"), Value("height_m"), Value("cross_section_size_mm"), Value("cross_section_shape"), pole.Note));
        Assert.True(pole.IsOwned); Assert.Equal("steel", pole.Material); Assert.Equal(8, pole.HeightM);
    }
}
