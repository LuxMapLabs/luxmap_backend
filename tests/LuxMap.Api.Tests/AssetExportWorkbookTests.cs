using System.Globalization;
using System.Net;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Export;
using LuxMap.Modules.Assets.Import;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class AssetExportWorkbookTests(AssetImportFixture fixture) : AssetWorkbookTestContext(fixture)
{
    private const string Url = "/api/v1/assets/export/workbook";
    private async Task<byte[]> Export()
    {
        using var client = Client(); using var response = await client.GetAsync(Url + "?commune_id=" + Commune);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AssetExportWorkbook.ContentType, response.Content.Headers.ContentType!.MediaType);
        Assert.Contains($"assets-{DateTime.UtcNow:yyyy-MM-dd}.xlsx", response.Content.Headers.ContentDisposition!.FileNameStar);
        return await response.Content.ReadAsByteArrayAsync();
    }
    private static WorksheetPart SheetPart(SpreadsheetDocument book, string name)
        => (WorksheetPart)book.WorkbookPart!.GetPartById(book.WorkbookPart.Workbook!.Sheets!.Elements<Sheet>()
            .Single(s => s.Name == name).Id!);

    private static Worksheet Sheet(SpreadsheetDocument book, string name) => SheetPart(book, name).Worksheet!;
    private static string Value(SpreadsheetDocument book, Cell cell) =>
        cell.DataType?.Value == CellValues.SharedString
            ? book.WorkbookPart!.SharedStringTablePart!.SharedStringTable!.Elements<SharedStringItem>()
                .ElementAt(int.Parse(cell.InnerText, CultureInfo.InvariantCulture)).InnerText
            : cell.InnerText;

    private static string[] Headers(SpreadsheetDocument book, Worksheet sheet) =>
        sheet.Descendants<Row>().First().Elements<Cell>().Select(cell => Value(book, cell)).ToArray();

    private static List<Dictionary<string, Cell>> Rows(SpreadsheetDocument book, Worksheet sheet)
    {
        var headers = Headers(book, sheet);
        return sheet.Descendants<Row>().Skip(1)
            .Select(row => row.Elements<Cell>().Where(cell => cell.InnerText.Length > 0)
                .ToDictionary(cell => headers[cell.CellReference!.Value![0] - 'A'], cell => cell))
            .Where(row => row.Count > 0).ToList();
    }

    private Task<int> SeedLampCodes()
        => Fixture.QueryAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE fixture SET lamp_code = CASE WHEN removed_date IS NULL THEN '0008' ELSE '0007' END, lamp_model = 'LED A', manufacturer = 'Rạng Đông' WHERE commune_id = {Commune}"));

    [Fact]
    public async Task Exported_workbook_previews_unchanged_and_marks_only_the_edited_row()
    {
        var sheets = Full();
        sheets[0].Rows.Add((3, Row(("external_ref", "EMPTY-ROUTE"), ("segment_name", "No poles"), ("road_class", "inter_village"))));
        sheets[1].Rows.Add((3, Row(("external_ref", "EMPTY-CAB"), ("cabinet_name", "No circuits"), ("geom_wkt", "POINT(106.50 10.98)"))));
        sheets[2].Rows.Add((3, Row(("external_ref", "EMPTY-FEEDER"), ("feeder_name", "No poles"))));
        sheets[1].Rows[0].Cells["segment_external_ref"] = "TUYEN-A";
        Committed(await Import(sheets));
        await SeedLampCodes();
        await SetFeederRoute("MACH-A", "LINESTRING(106.49 10.97, 106.50 10.98)");
        var before = await Snapshot();

        var bytes = await Export();
        var result = await PreviewWorkbook(bytes);
        Assert.True(result.GetProperty("status").GetString() == "ready", result.GetRawText());
        Assert.Equal("ready", result.GetProperty("status").GetString());
        Assert.Equal(9, result.GetProperty("summary").GetProperty("unchanged").GetInt32());
        Assert.Empty(result.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(before, await Snapshot());

        using var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        using (var book = SpreadsheetDocument.Open(stream, true))
        {
            var sheet = Sheet(book, "Tủ điện");
            var exported = Rows(book, sheet).Single(row => row["Mã tủ"].InnerText == "TU-A");
            // A blank cell would also preview as unchanged, so the export must be checked for the value itself.
            Assert.Equal("TUYEN-A", exported["Đặt trên tuyến"].InnerText);
            var cell = exported["Tên tủ"];
            cell.RemoveAllChildren();
            cell.DataType = CellValues.InlineString;
            cell.InlineString = new InlineString(new Text("Tủ đã sửa"));
            sheet.Save();
        }

        var edited = await PreviewWorkbook(stream.ToArray());
        Assert.Equal("awaiting_decisions", edited.GetProperty("status").GetString());
        Assert.Equal(8, edited.GetProperty("summary").GetProperty("unchanged").GetInt32());
        var conflict = Assert.Single(edited.GetProperty("conflicts").EnumerateArray());
        Assert.Equal("TU-A", conflict.GetProperty("asset_code").GetString());
        Assert.Equal("ATTRIBUTE_CONFLICT", conflict.GetProperty("conflict_type").GetString());
        Assert.Equal(before, await Snapshot());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Exported_choices_are_Vietnamese_and_still_read_back_in_any_accepted_spelling(bool wireValues)
    {
        Committed(await Import(Full()));
        await SeedLampCodes();
        using var stream = new MemoryStream();
        stream.Write(await Export());
        stream.Position = 0;
        var columns = new Dictionary<string, (string Sheet, string Wire)>
        {
            ["Cấp đường"] = ("Tuyến đường", "road_class"), ["Gần điểm nhạy cảm"] = ("Cột điện", "near_sensitive_poi"),
            ["Nguồn điện"] = ("Bóng đèn", "power_source"),
        };
        var written = new HashSet<string>();
        using (var book = SpreadsheetDocument.Open(stream, true))
        {
            foreach (var (header, (name, column)) in columns)
                foreach (var row in Rows(book, Sheet(book, name)))
                {
                    var cell = row[header];
                    var label = cell.InnerText;
                    written.Add(label);
                    // Either the wire value of an older file, or a typed label in another case and Unicode form.
                    var text = wireValues ? Wire(column, label) : label.ToUpperInvariant().Normalize(NormalizationForm.FormD);
                    cell.RemoveAllChildren();
                    cell.DataType = CellValues.InlineString;
                    cell.InlineString = new InlineString(new Text(text));
                    Sheet(book, name).Save();
                }
        }
        Assert.Contains("Điện lưới", written);
        Assert.Subset(new HashSet<string> { "Điện lưới", "Đường liên xã", "Đường liên thôn", "Có", "Không" }, written);
        var result = await PreviewWorkbook(stream.ToArray());
        Assert.True(result.GetProperty("status").GetString() == "ready", result.GetRawText());
        Assert.Empty(result.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(0, result.GetProperty("summary").GetProperty("modified").GetInt32());

        static string Wire(string column, string label) => (column, label) switch
        {
            ("road_class", "Đường liên xã") => "inter_commune",
            ("road_class", "Đường liên thôn") => "inter_village",
            ("near_sensitive_poi", "Có") => "true",
            ("near_sensitive_poi", "Không") => "false",
            ("power_source", "Điện lưới") => "grid",
            _ => throw new InvalidOperationException($"Unexpected {column} label '{label}'."),
        };
    }

    [Fact]
    public async Task Export_copies_the_review_template_layout_and_writes_typed_cells()
    {
        Committed(await Import(Full()));
        await SeedLampCodes();
        using var stream = new MemoryStream(await Export());
        using var book = SpreadsheetDocument.Open(stream, false);
        using var template = SpreadsheetDocument.Open(Path.Combine(AssetImportMockSetTests.RepositoryRoot(),
            "src/LuxMap.Modules.Assets/Export/Templates/assets-workbook.review.xlsx"), false);
        string[] Names(SpreadsheetDocument b) => b.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value!).ToArray();
        Assert.Equal(Names(template), Names(book));
        Assert.Equal(template.WorkbookPart!.Workbook!.DefinedNames?.OuterXml, book.WorkbookPart!.Workbook!.DefinedNames?.OuterXml);
        foreach (var layout in WorkbookSheets.All)
        {
            var exportedPart = SheetPart(book, layout.Name);
            var templatePart = SheetPart(template, layout.Name);
            var sheet = exportedPart.Worksheet!;
            var original = templatePart.Worksheet!;
            Assert.Null(templatePart.DrawingsPart);
            Assert.Null(exportedPart.DrawingsPart);
            Assert.Null(sheet.GetFirstChild<Drawing>());
            Assert.NotNull(templatePart.WorksheetCommentsPart);
            Assert.Equal(templatePart.WorksheetCommentsPart!.Comments!.OuterXml,
                exportedPart.WorksheetCommentsPart!.Comments!.OuterXml);
            Assert.Equal(original.GetFirstChild<LegacyDrawing>()!.OuterXml, sheet.GetFirstChild<LegacyDrawing>()!.OuterXml);
            using var originalNotes = new StreamReader(Assert.Single(templatePart.VmlDrawingParts).GetStream());
            using var exportedNotes = new StreamReader(Assert.Single(exportedPart.VmlDrawingParts).GetStream());
            Assert.Equal(await originalNotes.ReadToEndAsync(), await exportedNotes.ReadToEndAsync());
            Assert.Equal(Headers(template, original), Headers(book, sheet));
            Assert.Equal(original.GetFirstChild<SheetViews>()!.OuterXml, sheet.GetFirstChild<SheetViews>()!.OuterXml);
            Assert.Equal(original.GetFirstChild<Columns>()!.OuterXml, sheet.GetFirstChild<Columns>()!.OuterXml);
            Assert.Equal(original.GetFirstChild<DataValidations>()?.OuterXml, sheet.GetFirstChild<DataValidations>()?.OuterXml);
        }
        foreach (var name in new[] { "Cách điền", "Danh mục" })
            Assert.Equal(Sheet(template, name).OuterXml, Sheet(book, name).OuterXml);
        var pole = Rows(book, Sheet(book, "Cột điện")).Single();
        Assert.Equal(CellValues.InlineString, pole["Mã cột"].DataType!.Value);
        Assert.Equal("007", pole["Mã cột"].InnerText);
        Assert.Equal("POINT (106.4900123456789 10.9700123456789)", pole["Vị trí cột"].InnerText);
        var lamp = Rows(book, Sheet(book, "Bóng đèn")).Single(r => !r.ContainsKey("Ngày tháo"));
        Assert.Equal("0008", lamp["Mã đèn thực tế"].InnerText);
        Assert.Equal("LED A", lamp["Model đèn"].InnerText);
        Assert.Equal("Rạng Đông", lamp["Nhà sản xuất"].InnerText);
        Assert.Equal(CellValues.InlineString, lamp["Nhà sản xuất"].DataType!.Value);
        Assert.Equal("Điện lưới", lamp["Nguồn điện"].InnerText);
        Assert.Equal(CellValues.Number, lamp["Công suất (W)"].DataType!.Value);
        Assert.Equal(CellValues.Number, lamp["Ngày lắp"].DataType!.Value);
        Assert.Equal(new DateTime(2022, 3, 24).ToOADate(), double.Parse(lamp["Ngày lắp"].InnerText, CultureInfo.InvariantCulture));
        var style = book.WorkbookPart!.WorkbookStylesPart!.Stylesheet!.CellFormats!.Elements<CellFormat>()
            .ElementAt((int)lamp["Ngày lắp"].StyleIndex!.Value);
        var format = book.WorkbookPart.WorkbookStylesPart.Stylesheet.NumberingFormats!.Elements<NumberingFormat>()
            .Single(x => x.NumberFormatId == style.NumberFormatId);
        Assert.Equal("yyyy-mm-dd", format.FormatCode!.Value!.Replace("\\", "", StringComparison.Ordinal));
    }


    [Fact]
    public async Task Unexportable_assets_of_every_kind_are_listed_with_reasons_and_never_detached()
    {
        Committed(await Import(Full()));
        await Fixture.QueryAsync(async db =>
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE road_segment SET external_ref = NULL WHERE commune_id = {Commune}");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE electrical_cabinet SET external_ref = NULL WHERE commune_id = {Commune}");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE feeder SET external_ref = NULL WHERE commune_id = {Commune}");
            return 0;
        });
        var before = await Snapshot();
        using (var stream = new MemoryStream(await Export()))
        using (var book = SpreadsheetDocument.Open(stream, false))
        {
            var excluded = Rows(book, Sheet(book, "Không xuất"));
            Assert.Equal(new[] { "kind", "id", "commune_id", "reason" }, Headers(book, Sheet(book, "Không xuất")));
            Assert.Equal(new[] { "segments", "cabinets", "feeders", "poles", "fixtures", "fixtures" }, excluded.Select(x => x["kind"].InnerText));
            Assert.All(excluded, r => { Assert.Equal(Commune, r["commune_id"].InnerText); Assert.NotEmpty(r["reason"].InnerText); });
            Assert.Empty(Rows(book, Sheet(book, "Cột điện")));
        }
        Assert.Equal(before, await Snapshot());
        await Fixture.QueryAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE pole SET external_ref = NULL WHERE commune_id = {Commune}"));
        using var secondStream = new MemoryStream(await Export()); using var second = SpreadsheetDocument.Open(secondStream, false);
        Assert.Equal(2, Rows(second, Sheet(second, "Không xuất")).Count(x => x["kind"].InnerText == "fixtures"));
        Assert.Empty(Rows(second, Sheet(second, "Bóng đèn")));
    }

    [Theory]
    [InlineData("pole", "pole_id", "POLE")]
    [InlineData("road_segment", "segment_id", "SEG")]
    [InlineData("electrical_cabinet", "cabinet_id", "CAB")]
    [InlineData("feeder", "feeder_id", "FDR")]
    [InlineData("fixture", "fixture_id", "FIX")]
    public async Task Every_kind_is_capped_before_exclusions(string table, string id, string prefix)
    {
        if (table == "fixture") Committed(await Import(Full().Take(4).ToArray()));
        await Fixture.QueryAsync(async db =>
        {
            var start = Random.Shared.NextInt64(1_000_000_000, 9_000_000_000);
            var ids = Enumerable.Range(1, 5001).Select(i => prefix + "-" + (start + i).ToString(CultureInfo.InvariantCulture)).ToArray();
            var collision = table switch
            {
                "pole" => await db.Set<Pole>().IgnoreQueryFilters().AnyAsync(x => ids.Contains(x.PoleId)),
                "road_segment" => await db.Set<RoadSegment>().IgnoreQueryFilters().AnyAsync(x => ids.Contains(x.SegmentId)),
                "electrical_cabinet" => await db.Set<ElectricalCabinet>().IgnoreQueryFilters().AnyAsync(x => ids.Contains(x.CabinetId)),
                "feeder" => await db.Set<Feeder>().IgnoreQueryFilters().AnyAsync(x => ids.Contains(x.FeederId)),
                _ => await db.Set<Fixture>().IgnoreQueryFilters().AnyAsync(x => ids.Contains(x.FixtureId)),
            };
            Assert.False(collision);
            var extra = table switch
            {
                "road_segment" => ", segment_name, road_class, data_source",
                "electrical_cabinet" => ", cabinet_name, geom, data_source",
                "feeder" => ", feeder_name", "fixture" => ", pole_id, fixture_type, power_source, lamp_watt, lamp_count, slot, install_date, removed_date, data_source",
                _ => ", data_source",
            };
            var values = table switch
            {
                "road_segment" => ", 'No poles', 'inter_village', 'public_imagery'",
                "electrical_cabinet" => ", 'No feeders', ST_GeomFromText('POINT(106.49 10.97)',4326), 'public_imagery'",
                "feeder" => ", 'No poles'",
                "fixture" => ", (SELECT pole_id FROM pole WHERE commune_id = {1}), 'led_road_lamp', 'grid', 100, 1, 1, DATE '2020-01-01', DATE '2021-01-01', 'public_imagery'",
                _ => ", 'public_imagery'",
            };
            // Closed InlineData controls SQL identifiers; actual values are bound parameters. Avoid changing shared sequences.
            var sql = $"INSERT INTO {table} ({id}, commune_id{extra}) SELECT '{prefix}-' || ({{0}} + i)::text, {{1}}{values} FROM generate_series(1, 5001) AS i";
            await db.Database.ExecuteSqlRawAsync(sql, start, Commune);
            return 0;
        });
        using var client = Client(); using var response = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode); Assert.Contains("EXPORT_TOO_LARGE", await response.Content.ReadAsStringAsync());
        using var other = Client(communes: [OtherCommune]); using var empty = await other.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
    }

    [Fact]
    public async Task All_roles_authentication_scope_and_repeated_filters_are_preserved()
    {
        using (var anonymous = Fixture.CreateClient())
        using (var response = await anonymous.GetAsync(Url)) Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Committed(await Import(Full()));
        foreach (var role in Enum.GetValues<UserRole>())
        {
            using var client = Client(role); using var response = await client.GetAsync(Url + "?commune_id=" + Commune);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using (var client = Client())
        using (var response = await client.GetAsync(Url + "?commune_id=" + OtherCommune)) Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var wide = Client(communes: [Commune, OtherCommune]);
        using var both = await wide.GetAsync(Url + "?commune_id=" + Commune + "&commune_id=" + OtherCommune);
        Assert.Equal(HttpStatusCode.OK, both.StatusCode);
        using var stream = new MemoryStream(await both.Content.ReadAsByteArrayAsync()); using var book = SpreadsheetDocument.Open(stream, false);
        Assert.Single(Rows(book, Sheet(book, "Cột điện")));
    }

    [Fact]
    public async Task A_road_of_another_exported_commune_still_writes_its_code()
    {
        Committed(await Import(Full()));
        var road = "SEG-X" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            await Fixture.QueryAsync(async db =>
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO road_segment (segment_id, commune_id, external_ref, segment_name, road_class, data_source) VALUES ({road}, {OtherCommune}, 'LIEN-XA', 'Lien xa', 'inter_commune', 'public_imagery')");
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE electrical_cabinet SET segment_id = {road} WHERE commune_id = {Commune}");
                return await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE pole SET segment_id = {road} WHERE commune_id = {Commune}");
            });
            using var wide = Client(communes: [Commune, OtherCommune]);
            using var response = await wide.GetAsync(Url + "?commune_id=" + Commune + "&commune_id=" + OtherCommune);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var stream = new MemoryStream(await response.Content.ReadAsByteArrayAsync());
            using var book = SpreadsheetDocument.Open(stream, false);
            Assert.Equal("LIEN-XA", Assert.Single(Rows(book, Sheet(book, "Tủ điện")))["Đặt trên tuyến"].InnerText);
            Assert.Equal("LIEN-XA", Assert.Single(Rows(book, Sheet(book, "Cột điện")))["Thuộc tuyến"].InnerText);
        }
        finally
        {
            await Fixture.QueryAsync(async db =>
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE electrical_cabinet SET segment_id = NULL WHERE segment_id = {road}");
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE pole SET segment_id = NULL WHERE segment_id = {road}");
                return await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM road_segment WHERE segment_id = {road}");
            });
        }
    }
}
