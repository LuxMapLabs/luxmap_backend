using System.Net;
using System.Net.Http.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using LuxMap.Modules.IOT;

namespace LuxMap.Api.Tests;

public sealed class IotNodeExportTests
{
    [Fact]
    public void Workbook_is_valid_import_compatible_numeric_and_has_no_formula_cells()
    {
        var bytes = IotNodeExport.Write([new("NODE-test", "CAB-test", "COM-test", 10.1, 106.2, .75,
            new() { ServerId = "server-test", DeviceId = "=1+1", FeederId = "FDR-test",
                NominalVoltage = 5.125, NominalCurrentMa = 93.55, NominalPowerMw = 500 }, new DateOnly(2028, 12, 10))]);
        using var stream = new MemoryStream(bytes);
        using (var book = SpreadsheetDocument.Open(stream, false))
        {
            Assert.Empty(new OpenXmlValidator().Validate(book));
            Assert.Equal(new[] { "Nodes", "Details", "Guide" }, book.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value));
            Assert.All(book.WorkbookPart!.WorksheetParts.SelectMany(p => p.Worksheet!.Descendants<Cell>()), c => Assert.Null(c.CellFormula));
            var nodePart = (WorksheetPart)book.WorkbookPart.GetPartById(book.WorkbookPart.Workbook!.Sheets!.Elements<Sheet>().First().Id!);
            var row = nodePart.Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Row>().Skip(1).Single();
            Assert.Equal(CellValues.Number, row.Elements<Cell>().ElementAt(3).DataType!.Value);
        }
        stream.Position = 0;
        var (sheet, rows) = IotNodeImportReader.Read(stream);
        Assert.Equal("Nodes", sheet);
        var request = Assert.Single(rows).Request;
        Assert.Equal("=1+1", request.DeviceId);
        Assert.Equal(93.55, request.NominalCurrentMa);
        Assert.Equal(.75, request.RadiusKm);
        Assert.Equal(new DateOnly(2028, 12, 10), request.WarrantyExpiry);
    }

    [Fact]
    public void Empty_export_is_a_valid_workbook_with_headers()
    {
        using var stream = new MemoryStream(IotNodeExport.Write([]));
        using var book = SpreadsheetDocument.Open(stream, false);
        Assert.Empty(new OpenXmlValidator().Validate(book));
        var sheet = book.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().First();
        var part = (WorksheetPart)book.WorkbookPart.GetPartById(sheet.Id!);
        Assert.Single(part.Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Row>());
    }
}

public sealed partial class IotDiagnosticsTests
{
    [Fact]
    public Task Export_contains_all_current_scoped_nodes_and_reusable_sources_without_reading_bridge()
    {
        var bridge = new ReportedPowerBridge();
        return WithSharedCabinetAsync(async (client, rig, services, sourceAdmin) =>
        {
            using var source = await sourceAdmin.PutAsJsonAsync($"/api/v1/iot/nodes/{rig.First}", SourceBody(rig));
            source.EnsureSuccessStatusCode();
            // The export must work even when the Bridge no longer serves a valid device response.
            bridge.DiagnosticDevice = new { broken = true };
            var requests = bridge.Requests;
            using var response = await client.GetAsync("/api/v1/iot/nodes/export");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(requests, bridge.Requests);
            Assert.Equal(IotNodeExport.ContentType, response.Content.Headers.ContentType!.MediaType);
            Assert.Contains("iot-nodes-", response.Content.Headers.ContentDisposition!.FileNameStar!);
            Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
            using var stream = new MemoryStream(await response.Content.ReadAsByteArrayAsync());
            using (var book = SpreadsheetDocument.Open(stream, false))
            {
                Assert.Empty(new OpenXmlValidator().Validate(book));
                var detail = book.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Single(s => s.Name == "Details");
                var part = (WorksheetPart)book.WorkbookPart.GetPartById(detail.Id!);
                var rows = part.Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Row>().Skip(1).ToArray();
                Assert.Contains(rows, row => row.Elements<Cell>().First().InnerText == rig.First);
                Assert.Contains(rows, row => row.Elements<Cell>().First().InnerText == rig.Second);
                Assert.Equal("unconfigured", rows.Single(row => row.Elements<Cell>().First().InnerText == rig.Second).Elements<Cell>().Last().InnerText);
            }
            stream.Position = 0;
            var (_, exported) = IotNodeImportReader.Read(stream);
            Assert.Contains(exported, row => row.Request.FeederId == rig.Feeder && row.Request.DeviceId == "probe");
            using var foreign = await fixture.ForeignCommuneClientAsync();
            using var forbidden = await foreign.GetAsync($"/api/v1/iot/nodes/export?commune_id={fixture.CommuneId}");
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            using var empty = await sourceAdmin.GetAsync("/api/v1/iot/nodes/export?commune_id=COM-EXPORT-NONE");
            Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
            using var emptyStream = new MemoryStream(await empty.Content.ReadAsByteArrayAsync());
            using var emptyBook = SpreadsheetDocument.Open(emptyStream, false);
            var details = emptyBook.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Single(s => s.Name == "Details");
            var worksheet = ((WorksheetPart)emptyBook.WorkbookPart.GetPartById(details.Id!)).Worksheet;
            Assert.Single(worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Row>());
            using var anonymous = fixture.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/iot/nodes/export")).StatusCode);
        }, bridge);
    }
}
