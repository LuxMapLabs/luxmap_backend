using System.Globalization;
using System.Net;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.IOT;

public sealed partial class IotDiagnosticsController
{
    /// <summary>Xuất các node hiện có trong phạm vi người gọi ra Excel, không gọi Bridge.</summary>
    /// <remarks>Nodes dùng mẫu import; Details chứa cả node chưa cấu hình nguồn. Không có mật khẩu hoặc MQTT key.</remarks>
    [HttpGet("nodes/export")]
    [Authorize(Policy = LuxMapPolicies.ReadNetwork)]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, IotNodeExport.ContentType)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> ExportNodesAsync([FromQuery(Name = "commune_id")] string[]? communeIds,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var bytes = await diagnostics.ExportNodesAsync(communeIds, ct);
        return File(bytes, IotNodeExport.ContentType, $"iot-nodes-{DateTime.UtcNow:yyyyMMdd-HHmmss}.xlsx");
    }
}

public sealed partial class IotDiagnosticsService
{
    public async Task<byte[]> ExportNodesAsync(string[]? communeIds, CancellationToken ct)
    {
        var communes = CommuneFilter.Narrow(db.CurrentCommuneScope, communeIds);
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var query = db.Set<IotNode>().AsNoTracking().Where(n => n.CabinetId != null);
        if (communes is not null) query = query.Where(n => communes.Contains(n.CommuneId));
        var nodes = await (from n in query
            join cabinet in db.Set<ElectricalCabinet>().AsNoTracking() on n.CabinetId equals cabinet.CabinetId
            orderby n.CommuneId, n.NodeId.Length, n.NodeId
            select new { n.NodeId, n.CabinetId, n.CommuneId, n.RadiusKm, n.WarrantyExpiry, Lat = cabinet.Geom.Y, Lng = cabinet.Geom.X })
            .Take(IotNodeExport.MaxRows + 1).ToArrayAsync(ct);
        if (nodes.Length > IotNodeExport.MaxRows)
            throw new LuxMapException(ErrorCodes.ExportTooLarge, HttpStatusCode.RequestEntityTooLarge,
                "Chỉ xuất tối đa 5000 node mỗi file; hãy lọc commune_id.",
                new Dictionary<string, object?> { ["max_rows"] = IotNodeExport.MaxRows });
        var settings = await registry.ReadAsync(nodes.Select(n => n.NodeId).ToArray(), ct);
        var feederIds = settings.Nodes.Values.Select(p => p.FeederId).Distinct().ToArray();
        var feeders = await db.Set<Feeder>().AsNoTracking().Where(f => feederIds.Contains(f.FeederId))
            .Select(f => new { f.FeederId, f.CommuneId, f.CabinetId }).ToDictionaryAsync(f => f.FeederId, ct);
        var rows = nodes.Select(n => {
            settings.Nodes.TryGetValue(n.NodeId, out var profile);
            if (profile is not null && (!profile.IsValid() || !ServerMatchesCommune(settings, profile, n.CommuneId) ||
                !feeders.TryGetValue(profile.FeederId, out var feeder) || feeder.CommuneId != n.CommuneId || feeder.CabinetId != n.CabinetId))
                profile = null;
            return new IotNodeExport.Row(n.NodeId, n.CabinetId!, n.CommuneId, n.Lat, n.Lng, n.RadiusKm, profile, n.WarrantyExpiry);
        }).ToArray();
        await transaction.CommitAsync(ct);
        ct.ThrowIfCancellationRequested();
        return IotNodeExport.Write(rows, ct);
    }
}

internal static class IotNodeExport
{
    internal const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    internal const int MaxRows = 5000;
    internal sealed record Row(string NodeId, string CabinetId, string CommuneId, double Lat, double Lng, double RadiusKm, NodeProfile? Profile, DateOnly? WarrantyExpiry = null);

    internal static byte[] Write(IReadOnlyList<Row> rows, CancellationToken ct = default)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var book = document.AddWorkbookPart();
            book.Workbook = new Workbook(new Sheets());
            var styles = book.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = new Stylesheet(
                new Fonts(new Font(new FontSize { Val = 11 }, new FontName { Val = "Calibri" }),
                    new Font(new Bold(), new FontSize { Val = 11 }, new Color { Rgb = "FFFFFFFF" }, new FontName { Val = "Calibri" })),
                new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }),
                    new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                    new Fill(new PatternFill(new ForegroundColor { Rgb = "FF17365D" }) { PatternType = PatternValues.Solid })),
                new Borders(new Border()), new CellStyleFormats(new CellFormat()),
                new CellFormats(new CellFormat { FontId = 0, FillId = 0, BorderId = 0 },
                    new CellFormat { FontId = 1, FillId = 2, BorderId = 0, ApplyFont = true, ApplyFill = true }));
            styles.Stylesheet.Save();
            void Sheet(string name, object?[] header, IEnumerable<object?[]> values, bool filter = true)
            {
                var part = book.AddNewPart<WorksheetPart>();
                using var writer = OpenXmlWriter.Create(part);
                writer.WriteStartElement(new Worksheet());
                writer.WriteElement(new SheetViews(new SheetView(new Pane {
                    VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen,
                }) { WorkbookViewId = 0 }));
                var columns = new Columns();
                for (uint index = 1; index <= header.Length; index++)
                    columns.Append(new Column { Min = index, Max = index, Width = name == "Guide" && index == 2 ? 110 : 25, CustomWidth = true });
                writer.WriteElement(columns);
                writer.WriteStartElement(new SheetData());
                uint number = 0;
                foreach (var row in new[] { header }.Concat(values))
                {
                    ct.ThrowIfCancellationRequested();
                    writer.WriteStartElement(new DocumentFormat.OpenXml.Spreadsheet.Row { RowIndex = ++number });
                    for (var i = 0; i < row.Length; i++)
                    {
                        var cell = new Cell { CellReference = $"{(char)('A' + i)}{number}", StyleIndex = number == 1 ? 1U : 0U };
                        if (row[i] is double value)
                        {
                            cell.DataType = CellValues.Number;
                            cell.CellValue = new CellValue(value.ToString("R", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            // Explicit text cells prevent Excel formula injection even for legacy configured IDs.
                            cell.DataType = CellValues.InlineString;
                            cell.InlineString = new InlineString(new Text(row[i] is DateOnly day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : row[i]?.ToString() ?? "") { Space = SpaceProcessingModeValues.Preserve });
                        }
                        writer.WriteElement(cell);
                    }
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
                if (filter) writer.WriteElement(new AutoFilter { Reference = $"A1:{(char)('A' + header.Length - 1)}{number}" });
                writer.WriteEndElement();
                book.Workbook.GetFirstChild<Sheets>()!.Append(new Sheet { Id = book.GetIdOfPart(part),
                    SheetId = (uint)book.Workbook.GetFirstChild<Sheets>()!.ChildElements.Count + 1, Name = name });
            }
            Sheet("Nodes", ["server_id", "feeder_id", "device_id", "nominal_voltage", "nominal_current_ma", "nominal_power_mw", "radius_km", "warranty_expiry"],
                rows.Where(r => r.Profile is not null).Select(r => new object?[] { r.Profile!.ServerId ?? "default", r.Profile.FeederId,
                    r.Profile.DeviceId, r.Profile.NominalVoltage, r.Profile.NominalCurrentMa, r.Profile.NominalPowerMw, r.RadiusKm, r.WarrantyExpiry }));
            Sheet("Details", ["node_id", "server_id", "device_id", "feeder_id", "cabinet_id", "commune_id", "lat", "lng", "radius_km", "warranty_expiry",
                    "nominal_voltage", "nominal_current_ma", "nominal_power_mw", "source_status"],
                rows.Select(r => new object?[] { r.NodeId, r.Profile is null ? null : r.Profile.ServerId ?? "default", r.Profile?.DeviceId,
                    r.Profile?.FeederId, r.CabinetId, r.CommuneId, r.Lat, r.Lng, r.RadiusKm, r.WarrantyExpiry,
                    r.Profile?.NominalVoltage, r.Profile?.NominalCurrentMa, r.Profile?.NominalPowerMw,
                    r.Profile is null ? "unconfigured" : "configured" }));
            Sheet("Guide", ["item", "description"], [
                ["Scope", "Current mounted nodes in the caller's commune scope; commune_id only narrows that scope."],
                ["Nodes", "Import-compatible columns for configured sources. Import accepts at most 100 rows; split larger exports before import."],
                ["Details", "All exported nodes, including sources missing/invalid/detached. source_status describes saved configuration, not online/offline."],
                ["No data", "A workbook with only headers means no matching current nodes. Nodes removed from a cabinet or deleted are excluded."],
                ["Security", "No MQTT password, key, credential hash or private Bridge URL is exported."],
            ], false);
            book.Workbook.Save();
        }
        return stream.ToArray();
    }
}
