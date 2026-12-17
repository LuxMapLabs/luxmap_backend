using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace LuxMap.Modules.Assets.Import;

public sealed partial class AssetImportService
{
    private sealed record Candidate(ImportKind Kind, int Row, string Code, Dictionary<string, string?> Cells,
        AssetSnapshot? Existing, AssetSnapshot? Occupied, IReadOnlyList<AssetKey> Parents);
    private sealed record ReviewPlan(IReadOnlyList<Candidate> Candidates, IReadOnlyList<ReviewedImportItem> Items,
        IReadOnlyList<ReviewedImportConflict> Conflicts, IReadOnlyList<ReviewedImportIssue> Errors, string InventoryHash, int Version = 0);

    private const int ReviewPlanVersion = 5;

    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(1);
    private static string TypeOf(ImportKind kind) => kind.ToString().ToLowerInvariant()[..^1];
    private static string CodeColumn(ImportKind kind) => kind == ImportKind.Fixtures ? "lamp_code" : "external_ref";
    private static string ConflictId(Candidate row) => $"{TypeOf(row.Kind)}-{row.Row}";
    private static LuxMapException InvalidReview(string message, string field) => new(ErrorCodes.ValidationFailed,
        HttpStatusCode.BadRequest, message, new Dictionary<string, object?> { ["field"] = field });
    private static LuxMapException StaleReview() => new("IMPORT_PREVIEW_STALE", HttpStatusCode.Conflict,
        "Phiên xem trước đã hết hạn hoặc dữ liệu đã thay đổi. Hãy xem trước lại.");

    private string ResolveReviewCommune(string? commune)
    {
        if (string.IsNullOrWhiteSpace(commune))
        {
            if (scopeAccessor.Scope.IsSystemWide || scopeAccessor.Scope.CommuneIds.Count != 1)
                throw InvalidReview("Chọn một xã để nhập.", "commune_id");
            commune = scopeAccessor.Scope.CommuneIds.Single();
        }
        commune = commune.Trim();
        CommuneFilter.Narrow(scopeAccessor.Scope, [commune]);
        return commune;
    }

    public async Task<ReviewedImportPreview> PreviewReviewedImportAsync(Stream stream, string fileName, string? communeId,
        string dataSource, CancellationToken ct)
    {
        var commune = ResolveReviewCommune(communeId);
        if (!Enum.GetValues<DataSource>().Any(v => WireEnum.Name(v) == dataSource))
            throw InvalidReview("Chọn nguồn dữ liệu hợp lệ.", "data_source");
        var owner = actor.UserId ?? throw InvalidReview("Không xác định được người nhập.", "user");
        var workbook = WorkbookDocument.Read(stream, reviewedImport: true);
        var outline = await CommuneBoundaryGuard.ReadAsync(dbContext, commune, ct)
            ?? throw InvalidReview("Không tìm thấy xã đã chọn.", "commune_id");
        var inventory = await ReadInventoryAsync(commune, ct);
        var plan = BuildReviewPlan(workbook, inventory, outline, dataSource);
        ReviewedImportSession? session = null;
        if (plan.Errors.Count == 0)
        {
            session = new ReviewedImportSession {
                Id = Guid.NewGuid(), OwnerId = owner, CommuneId = commune, FileName = Path.GetFileName(fileName),
                DataSource = dataSource, CreatedAt = DateTime.UtcNow,
                Plan = JsonSerializer.Serialize(plan, LuxMapJsonOptions.Default),
            };
            dbContext.Set<ReviewedImportSession>().Add(session);
            await dbContext.SaveChangesAsync(ct);
        }
        return new(session?.Id, session is null ? "invalid" : plan.Conflicts.Count == 0 ? "ready" : "awaiting_decisions",
            new(plan.Items.Count, plan.Items.Count(x => x.Status is "NEW" or "NEW_CHILD"),
                plan.Items.Count(x => x.Status == "UNCHANGED"),
                plan.Items.Count(x => x.Status is "MODIFIED" or "RELATION_CHANGED"), plan.Conflicts.Count, plan.Errors.Count),
            plan.Items, plan.Conflicts, plan.Errors);
    }

    private static ReviewPlan BuildReviewPlan(WorkbookDocument workbook, Inventory inventory, CommuneBoundaryGuard.Outline outline, string dataSource)
    {
        var issues = workbook.Errors.Select(e => new ReviewedImportIssue(e.Sheet, e.Row, null, e.Column, e.Message)).ToList();
        var keys = new HashSet<AssetKey>();
        var rows = new List<Candidate>();
        var occupiedIncoming = new HashSet<string>();
        foreach (var kind in ImportKindExtensions.LoadOrder)
        foreach (var row in workbook.Sheets.GetValueOrDefault(kind) ?? [])
        {
            var cells = row.Cells.Where(pair => pair.Value is not null).ToDictionary();
            var code = cells.GetValueOrDefault(CodeColumn(kind)) ?? "";
            var key = new AssetKey(kind, code);
            if (code.Length != 0 && !keys.Add(key))
                issues.Add(new(WorkbookSheets.Name(kind), row.Number, code, CodeColumn(kind), "Mã bị trùng trong file.", "DUPLICATE_CODE"));
            if (kind != ImportKind.Feeders) cells["data_source"] = dataSource;
            inventory.ByCode.TryGetValue(key, out var existing);
            var parents = Parents(kind, cells);
            var pole = kind == ImportKind.Fixtures ? parents.FirstOrDefault() : null;
            var targetPole = pole is not null ? inventory.ByCode.GetValueOrDefault(pole) : null;
            AssetSnapshot? occupant = null;
            if (pole is not null && cells.GetValueOrDefault("removed_date") is null && existing?.Fields.GetValueOrDefault("removed_date") is null)
            {
                if (!occupiedIncoming.Add(pole.Code))
                    issues.Add(new(WorkbookSheets.Name(kind), row.Number, code, "pole_external_ref", "File có nhiều bộ đèn đang dùng trên cùng cột."));
                if (targetPole is not null && inventory.ActiveFixtures.TryGetValue(targetPole.Id, out var current) && current.Id != existing?.Id)
                    occupant = current;
            }
            var candidate = new Candidate(kind, row.Number, code, cells, existing, occupant, parents);
            ValidateReviewRow(candidate, outline, dataSource, issues);
            rows.Add(candidate);
        }

        foreach (var row in rows)
        foreach (var parent in row.Parents)
        {
            if (!keys.Contains(parent) && !inventory.ByCode.ContainsKey(parent))
                issues.Add(new(WorkbookSheets.Name(row.Kind), row.Row, row.Code,
                    ParentColumn(parent.Kind), $"Không tìm thấy mã {parent.Code}.", "MISSING_PARENT"));
        }
        if (rows.Count == 0 && issues.Count == 0) issues.Add(new(null, 0, null, null, "Tệp không có dòng tài sản."));
        var invalid = issues.Select(issue => (issue.Sheet, issue.Row)).ToHashSet();
        var conflicts = new List<ReviewedImportConflict>();
        var newPoleConflicts = new Dictionary<AssetKey, string>();
        var items = new List<ReviewedImportItem>();
        var children = rows.SelectMany(row => row.Parents.Select(parent => (Parent: parent, Child: row)))
            .ToLookup(link => link.Parent, link => new ReviewedImportRelated(TypeOf(link.Child.Kind), link.Child.Code));

        foreach (var row in rows)
        {
            var key = new AssetKey(row.Kind, row.Code);
            var sheet = WorkbookSheets.Name(row.Kind);
            var type = TypeOf(row.Kind);
            var diffs = row.Existing is null ? [] : Changes(row);
            var relation = diffs.Any(f => f.Field.EndsWith("_external_ref", StringComparison.Ordinal));
            var related = row.Parents.Select(p => new ReviewedImportRelated(TypeOf(p.Kind), p.Code)).ToArray();

            var parentExists = row.Parents.Any(inventory.ByCode.ContainsKey);
            var conflictType = "";
            string[] actions = [];
            var status = row.Existing is null ? (parentExists ? "NEW_CHILD" : "NEW") :
                relation ? "RELATION_CHANGED" : diffs.Count > 0 ? "MODIFIED" : "UNCHANGED";

            if (invalid.Contains((sheet, row.Row))) status = "INVALID";
            else if (row.Occupied is not null)
            {
                conflictType = "LAMP_OCCUPANCY_CONFLICT";
                actions = row.Existing is not null ? ["KEEP_EXISTING"] :
                    row.Occupied.Code is null ? ["KEEP_EXISTING", "ASSIGN_CODE_TO_EXISTING", "REPLACE_LAMP"] :
                    ["KEEP_EXISTING", "REPLACE_LAMP"];
            }
            else if (row.Existing is not null && diffs.Count > 0)
            {
                conflictType = relation ? "RELATION_CONFLICT" : "ATTRIBUTE_CONFLICT";
                actions = ["KEEP_EXISTING", "USE_IMPORTED"];
            }
            else if (row.Existing is null && row.Kind != ImportKind.Fixtures)
            {
                conflictType = row.Kind switch
                {
                    ImportKind.Segments => "NEW_SEGMENT_CONFIRMATION",
                    ImportKind.Cabinets => "NEW_CABINET_CONFIRMATION",
                    ImportKind.Feeders => "NEW_CIRCUIT_CONFIRMATION",
                    ImportKind.Poles => "NEW_POLE_CONFIRMATION",
                    _ => throw new InvalidOperationException($"Unexpected import kind {row.Kind}."),
                };
                actions = ["SKIP_BRANCH", "MERGE_BRANCH"];
            }

            var conflictId = conflictType.Length == 0 ? null : ConflictId(row);
            if (conflictId is not null)
            {
                if (row.Existing is null && row.Kind != ImportKind.Fixtures) related = [.. related, .. children[key]];
                var existingData = row.Occupied ?? row.Existing;
                var prior = existingData is null ? null : new Dictionary<string, string?>(existingData.Fields) {
                    [row.Kind == ImportKind.Fixtures ? "fixture_id" : "id"] = existingData.Id,
                };
                if (conflictType == "NEW_POLE_CONFIRMATION") newPoleConflicts[key] = conflictId;
                string[] dependencies = row.Kind == ImportKind.Fixtures
                    ? row.Parents.Where(newPoleConflicts.ContainsKey).Select(parent => newPoleConflicts[parent]).ToArray()
                    : [];
                conflicts.Add(new(conflictId, conflictType, type, row.Code, prior, row.Cells,
                    diffs, related, actions, actions[0], dependencies));
            }


            items.Add(new(sheet, row.Row, type, row.Code, status, conflictId));
        }
        return new(rows, items, conflicts, issues, InventoryHash(rows, inventory), ReviewPlanVersion);
    }


    private static List<ReviewedImportField> Changes(Candidate row)
    {
        var current = row.Existing!.Fields;
        return row.Cells.Where(x => current.ContainsKey(x.Key) &&
                !string.Equals(current[x.Key], x.Value, StringComparison.Ordinal))
            .Select(x => new ReviewedImportField(x.Key, current[x.Key], x.Value)).ToList();
    }

    private static IReadOnlyList<AssetKey> Parents(ImportKind kind, Dictionary<string, string?> cells)
    {
        var related = kind switch
        {
            ImportKind.Feeders => new[] { ImportKind.Cabinets },
            ImportKind.Poles => [ImportKind.Segments, ImportKind.Feeders],
            ImportKind.Fixtures => [ImportKind.Poles],
            _ => [],
        };
        return related.Where(p => cells.GetValueOrDefault(ParentColumn(p)) is not null)
            .Select(p => new AssetKey(p, cells[ParentColumn(p)]!)).ToArray();
    }

    private static string ParentColumn(ImportKind kind) => kind switch {
        ImportKind.Cabinets => "cabinet_external_ref", ImportKind.Segments => "segment_external_ref",
        ImportKind.Feeders => "feeder_external_ref", _ => "pole_external_ref",
    };

    private static string InventoryHash(IReadOnlyList<Candidate> rows, Inventory inventory)
    {
        var keys = rows.SelectMany(row => row.Parents.Append(new AssetKey(row.Kind, row.Code))).Distinct();
        var facts = keys.Select(key => {
            inventory.ByCode.TryGetValue(key, out var asset);
            var current = key.Kind == ImportKind.Poles && asset is not null ? inventory.ActiveFixtures.GetValueOrDefault(asset.Id) : null;
            return new { key.Kind, key.Code, Asset = asset, Occupant = current };
        }).OrderBy(x => x.Kind).ThenBy(x => x.Code, StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(facts, LuxMapJsonOptions.Default)));
    }

    private static string? RouteBoundaryError(CommuneBoundaryGuard.Outline outline, LineString route)
    {
        return CommuneBoundary.Verdict(outline.Boundary, route) switch
        {
            BoundaryVerdict.Inside => null,
            BoundaryVerdict.Missing => $"Xã/phường {outline.Name} ({outline.CommuneId}) chưa có ranh giới để kiểm tra tuyến.",
            _ => $"Toàn bộ tuyến phải nằm trong ranh giới xã/phường {outline.Name} ({outline.CommuneId}).",
        };
    }

    private static bool MissingPoleMeasurementDescription(Candidate row)
    {
        string? Final(string key) => row.Cells.GetValueOrDefault(key) ?? row.Existing?.Fields.GetValueOrDefault(key);
        return LuxMap.Modules.Assets.Crud.PolePhysicalInput.MissingMeasurementDescription(
            Final("cross_section_shape"), Final("cross_section_size_mm") is not null, Final("cross_section_shape_other"));
    }

    private static void ValidateReviewRow(Candidate row, CommuneBoundaryGuard.Outline outline, string dataSource, List<ReviewedImportIssue> output)
    {
        var sheet = WorkbookSheets.Name(row.Kind);
        var issues = new List<ImportRowError>();
        var reader = new ImportRowReader(new WorkbookSheetRow(new(row.Row, row.Cells), outline.CommuneId, dataSource, []), issues);
        var layout = ReviewedImportHeaders.Layout(WorkbookSheets.All.Single(s => s.Kind == row.Kind));
        foreach (var column in layout.Required) reader.Required(column);

        if (row.Kind == ImportKind.Fixtures && row.Code.Length > 64) reader.Fail(CodeColumn(row.Kind), "Mã tối đa 64 ký tự.");
        foreach (var column in new[] { "segment_name", "cabinet_name", "feeder_name", "managing_unit" })
            if (reader.Optional(column)?.Length > 256) reader.Fail(column, "Tối đa 256 ký tự.");
        if (reader.Optional("manufacturer")?.Length > 128) reader.Fail("manufacturer", "Nhà sản xuất tối đa 128 ký tự.");
        if (reader.Optional("lamp_model")?.Length > 128) reader.Fail("lamp_model", "Model tối đa 128 ký tự.");
        if (reader.Optional("note")?.Length > 1000) reader.Fail("note", "Ghi chú tối đa 1000 ký tự.");
        foreach (var key in new[] { "cabinet_source", "feeder_source" })
            if (reader.Optional(key) is { } source && source is not ("verified" or "inferred"))
                reader.Fail(key, "Chọn verified hoặc inferred.");
        reader.Date("install_date", required: false);
        if (reader.Optional("rated_capacity_kva") is not null) Positive("rated_capacity_kva", double.MaxValue);
        reader.OptionalInt("maintenance_interval_months", 0, 1, 120);
        if (row.Kind == ImportKind.Cabinets) reader.Date("warranty_expiry", false);
        if (reader.Optional("geom_wkt") is not null)
        {
            if (row.Kind == ImportKind.Segments && reader.OptionalGeometry<LineString>("geom_wkt") is { } route)
            {
                row.Cells["geom_wkt"] = route.AsText();
                if (RouteBoundaryError(outline, route) is { } error) reader.Fail("geom_wkt", error);
            }
            if (row.Kind is ImportKind.Cabinets or ImportKind.Poles && reader.OptionalGeometry<Point>("geom_wkt") is { } point)
            {
                row.Cells["geom_wkt"] = point.AsText();
                if (row.Cells["geom_wkt"] != row.Existing?.Fields.GetValueOrDefault("geom_wkt"))
                {
                    var verdict = CommuneBoundary.Verdict(outline.Boundary, point);
                    if (verdict != BoundaryVerdict.Inside)
                        reader.Fail("geom_wkt", CommuneBoundaryGuard.Explain(outline, verdict));
                }
            }
        }
        switch (row.Kind)
        {
            case ImportKind.Segments:
                reader.RequiredEnum<RoadClass>("road_class");
                var length = reader.OptionalInt("length_m", 1);
                if (length is null && reader.Optional("geom_wkt") is not null && row.Existing?.Fields.GetValueOrDefault("length_m") is null)
                    reader.Fail("length_m", "Tuyến có hình tuyến cần chiều dài.");
                break;
            case ImportKind.Poles:
                if (MissingPoleMeasurementDescription(row))
                    reader.Fail("cross_section_shape_other", "Tiết diện Khác có kích thước ngang cần nhập tên hình dạng và cách đo vào Hình dạng tiết diện khác.");
                foreach (var (field, choiceKey) in new[] { ("material_other", "material"), ("cross_section_shape_other", "cross_section_shape") })
                {
                    var choice = reader.Optional(choiceKey) ?? row.Existing?.Fields.GetValueOrDefault(choiceKey);
                    var text = reader.Optional(field)?.Trim();
                    if (text?.Length > 128) reader.Fail(field, "Tối đa 128 ký tự.");
                    if (choice != "other")
                    {
                        if (!string.IsNullOrWhiteSpace(text)) reader.Fail(field, "Chỉ nhập nội dung này khi chọn Khác.");
                        else if (row.Existing?.Fields.GetValueOrDefault(field) is not null) row.Cells[field] = null;
                    }
                }
                reader.Flag("is_owned", false);
                foreach (var key in new[] { "height_m", "cross_section_size_mm" })
                    if (reader.Optional(key) is not null) Positive(key, double.MaxValue);
                if (reader.Optional("material") is { } material && !LuxMap.Modules.Assets.Crud.PolePhysicalInput.Materials.Contains(material))
                    reader.Fail("material", "Chọn Bê tông cốt thép, Gỗ, Thép hoặc Khác.");
                if (reader.Optional("cross_section_shape") is { } shape && !LuxMap.Modules.Assets.Crud.PolePhysicalInput.Shapes.Contains(shape))
                    reader.Fail("cross_section_shape", "Chọn Tròn, Vuông, Đa giác hoặc Khác.");
                reader.Flag("near_sensitive_poi", false);
                if (row.Existing is null && reader.Optional("geom_wkt") is null && reader.Optional("note") is null)
                    reader.Fail("note", "Cột mới chưa có GPS cần ghi chú vị trí.");
                if (reader.Optional("initial_status") is not null) InitialStatus(reader, reader.RequiredEnum<DataSource>("data_source"));
                break;
            case ImportKind.Fixtures:
                reader.RequiredEnum<FixtureType>("fixture_type");
                reader.RequiredEnum<PowerSource>("power_source");
                var watt = reader.RequiredInt("lamp_watt");
                if (watt is < 1 or > 10000) reader.Fail("lamp_watt", "Công suất phải từ 1 tới 10000 W.");
                var removed = reader.Date("removed_date", false);
                var installed = reader.Date("install_date", true);
                if (removed < installed) reader.Fail("removed_date", "Ngày tháo phải từ ngày lắp trở đi.");
                reader.Date("warranty_expiry", false);
                if (reader.Optional("rated_lifetime_hours") is not null) Positive("rated_lifetime_hours", 10000000);
                break;
        }
        output.AddRange(issues.Distinct().Select(x => new ReviewedImportIssue(sheet, row.Row, row.Code, x.Column, x.Message)));

        void Positive(string key, double max)
        {
            if (!double.TryParse(reader.Optional(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                !double.IsFinite(number) || number <= 0 || number > max)
                reader.Fail(key, $"Nhập số dương không vượt quá {max.ToString(CultureInfo.InvariantCulture)}.");
        }
    }
}
