using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using Npgsql;

namespace LuxMap.Modules.Assets.Import;

public sealed partial class AssetImportService
{
    public async Task<ReviewedImportResult> CommitReviewedImportAsync(CommitReviewedImport request, CancellationToken ct)
    {
        var owner = actor.UserId;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var session = await dbContext.Set<ReviewedImportSession>()
                .SingleOrDefaultAsync(x => x.Id == request.ImportSessionId && x.OwnerId == owner, ct)
                ?? throw new LuxMapException("IMPORT_SESSION_NOT_FOUND", HttpStatusCode.NotFound, "Không tìm thấy phiên nhập.");
            ResolveReviewCommune(session.CommuneId);
            if (session.Result is { } saved)
                return JsonSerializer.Deserialize<ReviewedImportResult>(saved, LuxMapJsonOptions.Default)!;
            if (session.CreatedAt + SessionLifetime <= DateTime.UtcNow) throw StaleReview();

            var plan = JsonSerializer.Deserialize<ReviewPlan>(session.Plan, LuxMapJsonOptions.Default)!;
            if (plan.Version != ReviewPlanVersion) throw StaleReview();
            foreach (var kind in ImportKindExtensions.LoadOrder) await LockKindAsync(kind, ct);
            var inventory = await ReadInventoryAsync(session.CommuneId, ct);
            if (plan.InventoryHash != InventoryHash(plan.Candidates, inventory)) throw StaleReview();

            var choices = ValidateChoices(plan, request.Decisions ?? []);
            var included = new List<(Candidate Row, string? Action)>();
            var skipped = new HashSet<AssetKey>();
            var results = new List<ReviewedImportCommitItem>();
            foreach (var row in plan.Candidates)
            {
                choices.TryGetValue(ConflictId(row), out var action);
                if (action == "SKIP_BRANCH") skipped.Add(new(row.Kind, row.Code));
                if (action is "SKIP_BRANCH" or "KEEP_EXISTING" ||
                    (row.Kind == ImportKind.Fixtures && row.Parents.Any(skipped.Contains)))
                    results.Add(ResultItem(row, "SKIPPED"));
                else if (row.Existing is not null && action is null)
                    results.Add(ResultItem(row, "UNCHANGED"));
                else
                    included.Add((row, action));
            }

            foreach (var row in included.Select(x => x.Row).Where(x => x.Kind == ImportKind.Poles))
                if (MissingPoleMeasurementDescription(row))
                    throw InvalidReview($"Dòng {row.Row}: Tiết diện Khác có kích thước ngang cần nhập tên hình dạng và cách đo vào Hình dạng tiết diện khác.", "cross_section_shape_other");
            await ValidateReviewedRoutesAsync(included.Select(x => x.Row), session.CommuneId, ct);
            foreach (var group in included.GroupBy(x => x.Row.Kind))
            {
                if (group.Key == ImportKind.Fixtures)
                {
                    results.AddRange(await WriteReviewedFixturesAsync(group.ToArray(), session.CommuneId, session.DataSource, ct));
                    continue;
                }
                var errors = new List<ImportRowError>();
                var readers = group.Select(x =>
                {
                    var cells = new Dictionary<string, string?>(x.Row.Cells);
                    foreach (var parent in x.Row.Parents.Where(skipped.Contains))
                    {
                        cells.Remove(ParentColumn(parent.Kind));
                        if (parent.Kind == ImportKind.Cabinets) cells.Remove("cabinet_source");
                        if (parent.Kind == ImportKind.Feeders) cells.Remove("feeder_source");
                    }
                    if (x.Row.Existing is { } existing)
                        foreach (var field in existing.Fields)
                            if (!field.Key.EndsWith("_external_ref", StringComparison.Ordinal) &&
                                !field.Key.EndsWith("_source", StringComparison.Ordinal))
                                cells.TryAdd(field.Key, field.Value);
                    return new ImportRowReader(new WorkbookSheetRow(new(x.Row.Row, cells), session.CommuneId,
                        session.DataSource, []) { PreserveMissingLinks = true }, errors);
                }).ToList();
                await PlanAsync(group.Key, readers, [], ct);
                if (errors.Count != 0)
                    throw InvalidReview(string.Join(" ", errors.Take(5).Select(x => $"Dòng {x.Row}, {x.Column}: {x.Message}")), "workbook");
                await dbContext.SaveChangesAsync(ct);
                results.AddRange(group.Select(x => ResultItem(x.Row, x.Row.Existing is null ? "INSERTED" : "UPDATED")));
            }

            var counts = new ReviewedImportCommitSummary(results.Count(r => r.Status == "INSERTED"),
                results.Count(r => r.Status == "UPDATED"), results.Count(r => r.Status == "UNCHANGED"),
                results.Count(r => r.Status == "SKIPPED"), results.Count(r => r.RetiredFixtureId is not null));
            var ordered = results.OrderBy(r => Array.IndexOf(ImportKindExtensions.LoadOrder.Select(WorkbookSheets.Name).ToArray(), r.Sheet))
                .ThenBy(r => r.Row).ToArray();
            var result = new ReviewedImportResult(session.Id, "committed", counts, ordered);
            session.Decisions = JsonSerializer.Serialize(choices, LuxMapJsonOptions.Default);
            session.Result = JsonSerializer.Serialize(result, LuxMapJsonOptions.Default);
            session.CommittedAt = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState
            is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation)
        {
            await transaction.RollbackAsync(ct);
            throw StaleReview();
        }
    }

    private async Task ValidateReviewedRoutesAsync(IEnumerable<Candidate> included, string commune, CancellationToken ct)
    {
        var routes = included.Where(row => row.Kind == ImportKind.Segments && row.Cells.ContainsKey("geom_wkt")).ToArray();
        if (routes.Length == 0) return;

        var outlines = await CommuneBoundaryGuard.LockAndReadAsync(dbContext, [commune], ct);
        if (!outlines.TryGetValue(commune, out var outline)) throw StaleReview();
        foreach (var row in routes)
        {
            if (!AssetGeometry.TryReadWkt(row.Cells["geom_wkt"], out var geometry, out _) || geometry is not LineString route)
                throw InvalidReview($"Dòng {row.Row} có hình tuyến không hợp lệ.", "geom_wkt");
            if (RouteBoundaryError(outline, route) is { } error)
                throw InvalidReview($"Dòng {row.Row}, {row.Code}: {error}", "geom_wkt");
        }
    }

    private static Dictionary<string, string> ValidateChoices(ReviewPlan plan, IReadOnlyList<ImportDecision> decisions)
    {
        var choices = new Dictionary<string, string>(StringComparer.Ordinal);
        var conflicts = plan.Conflicts.ToDictionary(c => c.ConflictId, StringComparer.Ordinal);
        foreach (var decision in decisions)
        {
            if (decision?.ConflictId is not { } id || !conflicts.TryGetValue(id, out var conflict) ||
                !conflict.AvailableActions.Contains(decision.Action) || !choices.TryAdd(id, decision.Action))
                throw InvalidReview("Lựa chọn bị trùng hoặc không hợp lệ.", "decisions");
        }

        foreach (var conflict in plan.Conflicts)
            if (!choices.ContainsKey(conflict.ConflictId) &&
                !conflict.Dependencies.Any(id => choices.GetValueOrDefault(id) == "SKIP_BRANCH"))
                throw InvalidReview($"Chưa chọn cách xử lý cho {conflict.AssetCode}.", "decisions");
        return choices;
    }

    private async Task<IReadOnlyList<ReviewedImportCommitItem>> WriteReviewedFixturesAsync(
        (Candidate Row, string? Action)[] rows, string commune, string source, CancellationToken ct)
    {
        var poleCodes = rows.Select(x => x.Row.Cells["pole_external_ref"]).Distinct().ToArray();
        var poles = await dbContext.Set<Pole>().Where(p => p.CommuneId == commune && poleCodes.Contains(p.ExternalRef))
            .ToDictionaryAsync(p => p.ExternalRef!, p => p.PoleId, ct);
        var fixtureIds = rows.SelectMany(x => new[] { x.Row.Existing?.Id, x.Row.Occupied?.Id }).OfType<string>().Distinct().ToArray();
        var fixtures = await dbContext.Set<Fixture>().Where(f => fixtureIds.Contains(f.FixtureId)).ToDictionaryAsync(f => f.FixtureId, ct);
        var changed = new List<(Candidate Row, Fixture Fixture, bool Created, string? RetiredId)>();
        foreach (var (row, action) in rows.Where(x => x.Action == "REPLACE_LAMP"))
        {
            var occupant = fixtures[row.Occupied!.Id];
            var replacementDate = DateOnly.Parse(row.Cells["install_date"]!, CultureInfo.InvariantCulture);
            if (replacementDate < occupant.InstallDate)
                throw InvalidReview($"Ngày lắp {row.Code} phải từ ngày lắp của bộ đèn đang dùng trở đi.", "install_date");
            occupant.RemovedDate = replacementDate;
            Touch(occupant);
        }
        await dbContext.SaveChangesAsync(ct);

        foreach (var (row, action) in rows)
        {
            var id = action == "ASSIGN_CODE_TO_EXISTING" ? row.Occupied!.Id : row.Existing?.Id;
            var targetPoleId = poles[row.Cells["pole_external_ref"]!];
            var fixture = id is null ? new Fixture { PoleId = targetPoleId, CommuneId = commune } : fixtures[id];
            fixture.LampCode = row.Code;
            if (row.Cells.TryGetValue("lamp_model", out var model)) fixture.LampModel = model;
            if (row.Cells.TryGetValue("manufacturer", out var manufacturer) && !string.IsNullOrWhiteSpace(manufacturer))
                fixture.Manufacturer = LuxMap.Modules.Assets.Crud.FixtureInput.Text(manufacturer, 128, "manufacturer");

            if (action != "ASSIGN_CODE_TO_EXISTING")
            {
                var errors = new List<ImportRowError>();
                var reader = new ImportRowReader(new WorkbookSheetRow(new(row.Row, row.Cells), commune, source, []), errors);
                fixture.PoleId = targetPoleId;
                fixture.FixtureType = reader.RequiredEnum<FixtureType>("fixture_type");
                fixture.PowerSource = reader.RequiredEnum<PowerSource>("power_source");
                fixture.DataSource = reader.RequiredEnum<DataSource>("data_source");
                fixture.LampWatt = reader.RequiredInt("lamp_watt");
                fixture.InstallDate = reader.Date("install_date", true)!.Value;
                if (row.Cells.ContainsKey("removed_date")) fixture.RemovedDate = reader.Date("removed_date", false);
                if (fixture.RemovedDate < fixture.InstallDate)
                    throw InvalidReview($"Ngày tháo {row.Code} phải từ ngày lắp trở đi.", "install_date");
                if (row.Cells.ContainsKey("warranty_expiry")) fixture.WarrantyExpiry = reader.Date("warranty_expiry", false);
                if (row.Cells.TryGetValue("note", out var note)) fixture.Note = note;
                if (row.Cells.TryGetValue("rated_lifetime_hours", out var lifetime))
                    fixture.RatedLifetimeHours = double.Parse(lifetime!, CultureInfo.InvariantCulture);
                if (errors.Count != 0) throw InvalidReview(errors[0].Message, errors[0].Column ?? "workbook");
            }
            if (id is null) dbContext.Set<Fixture>().Add(fixture);
            Touch(fixture);
            changed.Add((row, fixture, id is null, action == "REPLACE_LAMP" ? row.Occupied!.Id : null));
        }
        await dbContext.SaveChangesAsync(ct);
        return changed.Select(x => ResultItem(x.Row, x.Created ? "INSERTED" : "UPDATED", x.Fixture.FixtureId, x.RetiredId)).ToArray();
    }

    private static void ApplyReviewedCabinetFields(ImportRowReader reader, ElectricalCabinet cabinet)
    {
        if (reader.Row is not WorkbookSheetRow { PreserveMissingLinks: true }) return;
        if (reader.Optional("install_date") is not null) cabinet.InstallDate = reader.Date("install_date", false);
        if (reader.Optional("managing_unit") is { } unit) cabinet.ManagingUnit = unit;
        if (reader.Optional("rated_capacity_kva") is { } capacity)
            cabinet.RatedCapacityKva = double.Parse(capacity, CultureInfo.InvariantCulture);
        if (reader.Optional("maintenance_interval_months") is not null)
            cabinet.MaintenanceIntervalMonths = reader.OptionalInt("maintenance_interval_months", 0, 1, 120);
    }

    private static void ApplyReviewedPoleFields(ImportRowReader reader, Pole pole)
    {
        if (reader.Row is not WorkbookSheetRow { PreserveMissingLinks: true }) return;
        if (reader.Optional("install_date") is not null) pole.InstallDate = reader.Date("install_date", false);
        if (reader.Optional("managing_unit") is { } unit) pole.ManagingUnit = unit;
        if (reader.Optional("is_owned") is not null) pole.IsOwned = reader.Flag("is_owned", pole.IsOwned);
        if (reader.Optional("material") is { } material) pole.Material = material;
        if (reader.Optional("cross_section_shape") is { } shape) pole.CrossSectionShape = shape;
        foreach (var (field, choice) in new[] { ("material_other", pole.Material), ("cross_section_shape_other", pole.CrossSectionShape) })
        {
            var text = reader.Optional(field)?.Trim();
            if (text?.Length > 128 || (choice != "other" && !string.IsNullOrWhiteSpace(text)))
                throw InvalidReview($"{field} chỉ dùng cho Khác và tối đa 128 ký tự.", field);
            if (field == "material_other") pole.MaterialOther = choice == "other" ? text ?? pole.MaterialOther : null;
            else pole.CrossSectionShapeOther = choice == "other" ? text ?? pole.CrossSectionShapeOther : null;
        }
        if (reader.Optional("height_m") is { } height) pole.HeightM = double.Parse(height, CultureInfo.InvariantCulture);
        if (reader.Optional("cross_section_size_mm") is { } size) pole.CrossSectionSizeMm = double.Parse(size, CultureInfo.InvariantCulture);
    }

    private static ReviewedImportCommitItem ResultItem(Candidate row, string status, string? fixtureId = null, string? retired = null) =>
        new(WorkbookSheets.Name(row.Kind), row.Row, row.Code, status,
            fixtureId ?? (row.Kind == ImportKind.Fixtures ? row.Existing?.Id : null), retired);
}
