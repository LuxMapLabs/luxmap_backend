using System.Globalization;
using System.Net;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Import;
using LuxMap.Persistence;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;
using Drawing = DocumentFormat.OpenXml.Drawing;
using SheetDrawing = DocumentFormat.OpenXml.Drawing.Spreadsheet;

namespace LuxMap.Modules.Assets.Export;

/// <summary>WB-19: complete scoped inventory using the reviewed import template.</summary>
public sealed class AssetExportWorkbook(LuxMapDbContext db)
{
    private const string TemplateResource = "LuxMap.Assets.ReviewedWorkbookTemplate";

    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public async Task<byte[]> WriteAsync(IReadOnlyList<string>? communes, CancellationToken ct)
    {
        async Task<List<T>> Load<T>(string id, bool activeCodesOnly = false) where T : class, ICommuneScoped
        {
            var query = db.Set<T>().AsNoTracking();
            if (activeCodesOnly) query = query.HoldingTheirCode();
            if (communes is not null) query = query.Where(x => communes.Contains(x.CommuneId));
            var rows = await query.OrderBy(x => x.CommuneId).ThenBy(x => EF.Property<DateTime>(x, "CreatedAt"))
                .ThenBy(x => EF.Property<string>(x, id).Length).ThenBy(x => EF.Property<string>(x, id))
                .Take(WorkbookDocument.MaxRows + 1).ToListAsync(ct);
            if (rows.Count > WorkbookDocument.MaxRows)
                throw new LuxMapException(ErrorCodes.ExportTooLarge, HttpStatusCode.RequestEntityTooLarge,
                    $"At most {WorkbookDocument.MaxRows} assets per kind can be exported. Filter by commune_id.",
                    new Dictionary<string, object?> { ["kind"] = typeof(T).Name, ["max_rows"] = WorkbookDocument.MaxRows });
            return rows;
        }
        var segments = await Load<RoadSegment>("SegmentId");
        var cabinets = (await Load<ElectricalCabinet>("CabinetId")).Where(c => c.RetiredAt == null).ToList();
        var feeders = await Load<Feeder>("FeederId");
        var poles = await Load<Pole>("PoleId", activeCodesOnly: true);
        var fixtures = await Load<Fixture>("FixtureId", activeCodesOnly: true);
        // Parent lookups stay scoped. A missing parent code is never obtained through a filter bypass.
        // Keyed by the road's own id: a pole or cabinet may sit on another commune's road loaded by the same export.
        var segmentRefs = segments.ToDictionary(segment => segment.SegmentId, segment => segment.ExternalRef);
        var cabinetIds = feeders.Where(f => f.CabinetId != null).Select(f => f.CabinetId!).ToArray();
        var cabinetRefs = await db.Set<ElectricalCabinet>().AsNoTracking().Where(c => cabinetIds.Contains(c.CabinetId))
            .ToDictionaryAsync(c => c.CabinetId, c => c.ExternalRef, ct);
        var feederIds = poles.Where(p => p.FeederId != null).Select(p => p.FeederId!).ToArray();
        var feederRefs = await db.Set<Feeder>().AsNoTracking().Where(f => feederIds.Contains(f.FeederId))
            .ToDictionaryAsync(f => f.FeederId, f => f.ExternalRef, ct);
        var poleIds = fixtures.Select(f => f.PoleId).ToArray();
        var poleRefs = await db.Set<Pole>().AsNoTracking().Where(p => poleIds.Contains(p.PoleId))
            .ToDictionaryAsync(p => p.PoleId, p => p.ExternalRef, ct);
        var excluded = new List<object?[]>();
        bool Include(string kind, string id, string commune, string? reference, string? reason = null)
        {
            if (reference is not null && reason is null) return true;
            excluded.Add([kind, id, commune, reason ?? "Thiếu external_ref; gán mã kiểm kê qua form tài sản."]);
            return false;
        }
        var rows = new Dictionary<ImportKind, List<Dictionary<string, object?>>>
        {
            [ImportKind.Segments] = segments.Where(x => Include("segments", x.SegmentId, x.CommuneId, x.ExternalRef))
                .Select(x => Values(("external_ref", x.ExternalRef), ("segment_name", x.SegmentName),
                    ("road_class", Choice("road_class", WireEnum.Name(x.RoadClass))), ("length_m", x.LengthM), ("geom_wkt", x.Geom?.AsText()))).ToList(),
            [ImportKind.Cabinets] = cabinets.Where(x => Include("cabinets", x.CabinetId, x.CommuneId, x.ExternalRef))
                .Select(x => Values(("external_ref", x.ExternalRef), ("cabinet_name", x.CabinetName), ("geom_wkt", x.Geom.AsText()),
                    ("install_date", x.InstallDate), ("managing_unit", x.ManagingUnit), ("rated_capacity_kva", x.RatedCapacityKva),
                    ("maintenance_interval_months", x.MaintenanceIntervalMonths),
                    ("segment_external_ref", x.SegmentId is null ? null : segmentRefs.GetValueOrDefault(x.SegmentId)))).ToList(),
            [ImportKind.Feeders] = feeders.Where(x => Include("feeders", x.FeederId, x.CommuneId, x.ExternalRef))
                .Select(x => Values(("external_ref", x.ExternalRef), ("feeder_name", x.FeederName),
                    ("cabinet_external_ref", x.CabinetId is null ? null : cabinetRefs.GetValueOrDefault(x.CabinetId)),
                    ("cabinet_source", Choice("cabinet_source", x.CabinetSource is { } cs ? WireEnum.Name(cs) : null)))).ToList(),
            [ImportKind.Poles] = poles.Where(x => Include("poles", x.PoleId, x.CommuneId, x.ExternalRef,
                    x.FeederId is not null && feederRefs.GetValueOrDefault(x.FeederId) is null ? "Mạch của cột thiếu mã kiểm kê hoặc ngoài phạm vi." : null))
                .Select(x => Values(("external_ref", x.ExternalRef),
                    ("segment_external_ref", x.SegmentId is null ? null : segmentRefs.GetValueOrDefault(x.SegmentId)),
                    ("feeder_external_ref", x.FeederId is null ? null : feederRefs.GetValueOrDefault(x.FeederId)),
                    ("feeder_source", Choice("feeder_source", x.FeederSource is { } fs ? WireEnum.Name(fs) : null)), ("geom_wkt", x.Geom?.AsText()),
                    ("near_sensitive_poi", Choice("near_sensitive_poi", x.NearSensitivePoi ? "true" : "false")), ("note", x.Note), ("install_date", x.InstallDate),
                    ("managing_unit", x.ManagingUnit), ("is_owned", Choice("is_owned", x.IsOwned ? "true" : "false")),
                    ("material", x.Material), ("height_m", x.HeightM),
                    ("cross_section_size_mm", x.CrossSectionSizeMm),
                    ("cross_section_shape", x.CrossSectionShape))).ToList(),
            [ImportKind.Fixtures] = fixtures.Where(x => Include("fixtures", x.FixtureId, x.CommuneId, x.LampCode,
                    string.IsNullOrWhiteSpace(x.LampCode) ? "Bộ đèn thiếu mã đèn thực tế." :
                    poleRefs.GetValueOrDefault(x.PoleId) is null ? "Cột của bộ đèn thiếu mã kiểm kê hoặc ngoài phạm vi." : null))
                .Select(x => Values(("pole_external_ref", poleRefs[x.PoleId]), ("lamp_code", x.LampCode), ("lamp_model", x.LampModel), ("manufacturer", x.Manufacturer),
                    ("fixture_type", WireEnum.Name(x.FixtureType)), ("power_source", Choice("power_source", WireEnum.Name(x.PowerSource))), ("lamp_watt", x.LampWatt),
                    ("install_date", x.InstallDate), ("removed_date", x.RemovedDate), ("warranty_expiry", x.WarrantyExpiry),
                    ("note", x.Note), ("rated_lifetime_hours", x.RatedLifetimeHours))).ToList(),
        };
        static string? Choice(string column, string? wire) => PolePhysicalWorkbook.Label(column, wire);
        static Dictionary<string, object?> Values(params (string Key, object? Value)[] fields)
            => fields.ToDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal);

        using var stream = new MemoryStream();
        await using var template = typeof(AssetExportWorkbook).Assembly.GetManifestResourceStream(TemplateResource)
            ?? throw new InvalidOperationException("Missing asset workbook export template.");
        await template.CopyToAsync(stream, ct);
        stream.Position = 0;
        using (var package = SpreadsheetDocument.Open(stream, true))
        {
            var book = package.WorkbookPart!;
            var sharedStrings = book.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>()
                .Select(item => item.InnerText).ToArray() ?? [];
            // Optional decimal placeholders can leave a trailing separator on whole numbers.
            // General retains fractional values and lets Excel apply the user's decimal separator.
            var stylesheet = book.WorkbookStylesPart!.Stylesheet!;
            foreach (var format in stylesheet.NumberingFormats!.Elements<NumberingFormat>())
                if (format.FormatCode?.Value is "0.######" or "0.##")
                    format.FormatCode = "General";
            stylesheet.Save();
            var dateStyle = DateStyle(book);
            foreach (var layout in WorkbookSheets.All)
            {
                var sheet = book.Workbook!.Sheets!.Elements<Sheet>().Single(s => s.Name?.Value == layout.Name);
                var part = (WorksheetPart)book.GetPartById(sheet.Id!);
                RemoveBlankTextBoxes(part);
                var worksheet = part.Worksheet!;
                FillSheet(worksheet, ReviewedImportHeaders.Layout(layout), rows[layout.Kind], sharedStrings, dateStyle, ct);
            }
            if (excluded.Count > 0)
                WriteExcluded(book, excluded, ct);
            book.Workbook!.Save();
        }
        return stream.ToArray();
    }

    private static void RemoveBlankTextBoxes(WorksheetPart part)
    {
        if (part.DrawingsPart is not { WorksheetDrawing: { } drawing } drawingPart) return;
        var overlays = drawing.Elements<SheetDrawing.TwoCellAnchor>().Where(anchor =>
        {
            var shape = anchor.GetFirstChild<SheetDrawing.Shape>();
            return shape?.NonVisualShapeProperties?.NonVisualDrawingProperties?.Name?.Value
                       ?.StartsWith("Text Box ", StringComparison.Ordinal) == true &&
                   string.IsNullOrWhiteSpace(shape.TextBody?.InnerText) &&
                   shape.ShapeProperties?.GetFirstChild<Drawing.SolidFill>()?.RgbColorModelHex?.Val?.Value == "FFFFFF";
        }).ToArray();
        if (overlays.Length == 0 && drawing.HasChildren) return;

        foreach (var overlay in overlays) overlay.Remove();
        if (drawing.HasChildren)
        {
            drawing.Save();
            return;
        }

        // Cell notes have their own legacy drawing and comments parts.
        part.Worksheet!.GetFirstChild<DocumentFormat.OpenXml.Spreadsheet.Drawing>()?.Remove();
        part.DeletePart(drawingPart);
    }

    private static void FillSheet(Worksheet worksheet, WorkbookSheets.Layout layout, List<Dictionary<string, object?>> data,
        string[] sharedStrings, uint dateStyle, CancellationToken ct)
    {
        var sheetData = worksheet.GetFirstChild<SheetData>()!;
        var header = sheetData.Elements<Row>().Single(row => row.RowIndex?.Value == 1);
        var columns = header.Elements<Cell>().Select(cell =>
        {
            var text = cell.DataType?.Value == CellValues.SharedString
                ? sharedStrings[int.Parse(cell.InnerText, CultureInfo.InvariantCulture)] : cell.InnerText;
            return (Key: ReviewedImportHeaders.Normalize(layout, text), Column: cell.CellReference!.Value![..^1]);
        }).ToArray();
        var existingRows = sheetData.Elements<Row>().Where(row => row.RowIndex?.Value > 1)
            .ToDictionary(row => row.RowIndex!.Value);
        uint number = 2;
        foreach (var values in data)
        {
            ct.ThrowIfCancellationRequested();
            if (!existingRows.TryGetValue(number, out var row))
            {
                row = new Row { RowIndex = number };
                existingRows.Add(number, row);
            }
            var rowText = number.ToString(CultureInfo.InvariantCulture);
            var cells = row.Elements<Cell>().ToDictionary(cell => cell.CellReference!.Value!, StringComparer.Ordinal);
            foreach (var (key, column) in columns)
            {
                if (!values.TryGetValue(key, out var value) || value is null or "") continue;
                var reference = column + rowText;
                if (!cells.TryGetValue(reference, out var cell))
                {
                    cell = new Cell { CellReference = reference };
                    var following = row.Elements<Cell>().FirstOrDefault(next =>
                        CompareColumns(column, next.CellReference!.Value![..^rowText.Length]) < 0);
                    if (following is null) row.Append(cell);
                    else row.InsertBefore(cell, following);
                }
                WriteValue(cell, value, dateStyle);
            }
            number++;
        }
        if (data.Count > 0)
        {
            sheetData.RemoveAllChildren<Row>();
            sheetData.Append(header);
            sheetData.Append(existingRows.OrderBy(pair => pair.Key).Select(pair => pair.Value));
        }
        if (worksheet.GetFirstChild<AutoFilter>() is { } filter)
            filter.Reference = $"A1:{columns[^1].Column}{number - 1}";
        if (worksheet.GetFirstChild<SheetDimension>() is { } dimension && existingRows.Count > 0)
            dimension.Reference = $"A1:{columns[^1].Column}{existingRows.Keys.Max()}";
        worksheet.Save();
    }

    private static int CompareColumns(string left, string right)
        => left.Length == right.Length ? string.CompareOrdinal(left, right) : left.Length.CompareTo(right.Length);

    private static uint DateStyle(WorkbookPart book)
    {
        var styles = book.WorkbookStylesPart!.Stylesheet!;
        var dateFormats = styles.NumberingFormats!.Elements<NumberingFormat>()
            .Where(format => format.FormatCode?.Value?.Replace("\\", "", StringComparison.Ordinal) == "yyyy-mm-dd")
            .Select(format => format.NumberFormatId!.Value).ToHashSet();
        return (uint)styles.CellFormats!.Elements<CellFormat>().Select((format, index) => (format, index))
            .First(x => x.format.NumberFormatId?.Value is { } id && dateFormats.Contains(id)).index;
    }

    private static void WriteValue(Cell cell, object value, uint dateStyle)
    {
        cell.RemoveAllChildren();
        switch (value)
        {
            case DateOnly day:
                cell.StyleIndex = dateStyle;
                cell.DataType = CellValues.Number;
                cell.CellValue = new CellValue(day.ToDateTime(TimeOnly.MinValue).ToOADate().ToString("R", CultureInfo.InvariantCulture));
                break;
            case int or double:
                cell.DataType = CellValues.Number;
                cell.CellValue = new CellValue(Convert.ToString(value, CultureInfo.InvariantCulture)!);
                break;
            default:
                cell.DataType = CellValues.InlineString;
                cell.InlineString = new InlineString(new Text((string)value) { Space = SpaceProcessingModeValues.Preserve });
                break;
        }
    }

    private static void WriteExcluded(WorkbookPart book, List<object?[]> excluded, CancellationToken ct)
    {
        var part = book.AddNewPart<WorksheetPart>();
        using (var writer = OpenXmlWriter.Create(part))
        {
            writer.WriteStartElement(new Worksheet());
            writer.WriteStartElement(new SheetData());
            uint number = 1;
            foreach (var values in new[] { new object?[] { "kind", "id", "commune_id", "reason" } }.Concat(excluded))
            {
                ct.ThrowIfCancellationRequested();
                var row = new Row { RowIndex = number };
                for (var index = 0; index < values.Length; index++)
                {
                    var cell = new Cell { CellReference = $"{(char)('A' + index)}{number}" };
                    WriteValue(cell, values[index]!, 0);
                    row.Append(cell);
                }
                writer.WriteElement(row);
                number++;
            }
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
        var sheets = book.Workbook!.Sheets!;
        sheets.Append(new Sheet { Name = "Không xuất",
            SheetId = sheets.Elements<Sheet>().Max(sheet => sheet.SheetId!.Value) + 1, Id = book.GetIdOfPart(part) });
    }
}
