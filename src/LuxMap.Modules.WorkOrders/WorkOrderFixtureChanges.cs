using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.WorkOrders;

public sealed class FixtureChangeRequest
{
    public string? PoleId { get; init; }
    public FixtureChangeAction? Action { get; init; }
    public DateOnly? ReplacedOn { get; init; }
    public string? Manufacturer { get; init; }
    public string? LampModel { get; init; }
    public string? LampCode { get; init; }
    public int? LampWatt { get; init; }
    public int? LampCount { get; init; }
    public int? WarrantyMonths { get; init; }
    public string? LabelPhotoMissingReason { get; init; }
    public string? Note { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record WorkOrderFixtureChangeItem(string PoleId, FixtureChangeAction Action, DateOnly? ReplacedOn,
    string? Manufacturer, string? LampModel, string? LampCode, int? LampWatt, int? LampCount, int? WarrantyMonths,
    string? LabelPhotoMissingReason, string? Note, string? OldFixtureId, string? NewFixtureId, bool FixtureMissing)
{
    public string? OldManufacturer { get; init; }
    public string? OldLampModel { get; init; }
    public string? OldLampCode { get; init; }
    public int? OldLampWatt { get; init; }
    public int? OldLampCount { get; init; }
    public DateOnly? OldInstallDate { get; init; }
    public DateOnly? OldWarrantyExpiry { get; init; }
}

/// <summary>RFC-12: <c>WorkOrders:RequireFixtureChanges</c>, off by default until the WP6 app that sends reports ships.</summary>
public sealed record FixtureChangePolicy(bool Required)
{
    public const string Key = "WorkOrders:RequireFixtureChanges";
}

public sealed partial class WorkOrderService
{
    private static bool NewFitting(FixtureChangeAction action)
        => action is FixtureChangeAction.Replaced or FixtureChangeAction.InstalledNew;

    private static WorkOrderFixtureChangeItem FixtureReport(WorkOrderFixtureChange row) => new(row.PoleId, row.Action,
        row.ReplacedOn, row.Manufacturer, row.LampModel, row.LampCode, row.LampWatt, row.LampCount,
        row.ReplacedOn is { } start && row.WarrantyExpiry is { } end ? (end.Year - start.Year) * 12 + end.Month - start.Month : null,
        row.LabelPhotoMissingReason, row.Note, row.OldFixtureId, row.NewFixtureId,
        row.Action == FixtureChangeAction.RepairedInPlace && row.OldFixtureId is null);

    private async Task<WorkOrderFixtureChangeItem[]> FixtureReportsAsync(string id, CancellationToken ct)
    {
        var reports = await (from change in db.Set<WorkOrderFixtureChange>().AsNoTracking()
                             where change.WorkOrderId == id
                             join fixture in db.Set<Fixture>() on new { Id = change.OldFixtureId, change.CommuneId }
                                 equals new { Id = (string?)fixture.FixtureId, fixture.CommuneId } into oldFixtures
                             from old in oldFixtures.DefaultIfEmpty()
                             orderby change.PoleId.Length, change.PoleId
                             select new
                             {
                                 Change = change,
                                 old!.Manufacturer, old.LampModel, old.LampCode, LampWatt = (int?)old.LampWatt,
                                 LampCount = (int?)old.LampCount, InstallDate = (DateOnly?)old.InstallDate, old.WarrantyExpiry,
                             }).ToArrayAsync(ct);
        return reports.Select(row => FixtureReport(row.Change) with
        {
            OldManufacturer = row.Manufacturer, OldLampModel = row.LampModel, OldLampCode = row.LampCode,
            OldLampWatt = row.LampWatt, OldLampCount = row.LampCount, OldInstallDate = row.InstallDate,
            OldWarrantyExpiry = row.WarrantyExpiry,
        }).ToArray();
    }

    private static void RequirePoles(string code, IEnumerable<string> poleIds)
    {
        var ids = poleIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (ids.Length > 0) throw Error(code, HttpStatusCode.Conflict, ("pole_ids", ids));
    }

    private async Task<List<WorkOrderFixtureChange>> PrepareFixtureChangesAsync(WorkOrder wo, JsonElement body,
        bool verify, CancellationToken ct)
    {
        var stored = await db.Set<WorkOrderFixtureChange>().Where(x => x.WorkOrderId == wo.WorkOrderId).ToListAsync(ct);
        // RFC-12 (D-12): until the new app ships, an order nobody reported on completes and verifies exactly as before.
        // A report that is sent (or was stored) is checked in full, FIXTURE_CHANGES_REQUIRED included.
        if (!fixturePolicy.Required && (verify ? stored.Count == 0 : body.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null))
            return verify ? stored : [];
        List<WorkOrderFixtureChange> reports;
        if (verify) reports = stored;
        else
        {
            if (body.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.Array))
                throw OptionalJson.Invalid("fixture_changes");
            var submitted = body.ValueKind == JsonValueKind.Array
                ? body.EnumerateArray().Select(ReadFixtureChange).ToArray() : [];
            if (submitted.Any(x => x is null || string.IsNullOrWhiteSpace(x.PoleId)))
                throw OptionalJson.Invalid("fixture_changes");
            var duplicatePoles = submitted.GroupBy(x => x!.PoleId, StringComparer.Ordinal)
                .Where(g => g.Count() > 1).Select(g => g.Key!).ToArray();
            if (duplicatePoles.Length > 0) throw Error("VALIDATION_FAILED", HttpStatusCode.BadRequest,
                ("field", "fixture_changes"), ("pole_ids", duplicatePoles));
            reports = [];
            foreach (var input in submitted)
            {
                if (input!.Extra?.Keys.Any(k => k is "commune_id" or "data_source" or "old_fixture_id" or "new_fixture_id") == true)
                    throw Error("SERVER_OWNED_FIELD", HttpStatusCode.BadRequest, ("pole_ids", new[] { input.PoleId! }));
                if (input.Action is not { } action || !Enum.IsDefined(action))
                    throw FixtureValidation("action", input.PoleId!);
                var row = new WorkOrderFixtureChange
                {
                    WorkOrderId = wo.WorkOrderId, PoleId = input.PoleId!, CommuneId = "",
                    Action = action, ReplacedOn = input.ReplacedOn,
                    Manufacturer = FixtureText(input.Manufacturer, 128, "manufacturer", input.PoleId!),
                    LampModel = FixtureText(input.LampModel, 128, "lamp_model", input.PoleId!),
                    LampCode = FixtureText(input.LampCode, 64, "lamp_code", input.PoleId!),
                    LampWatt = input.LampWatt, LampCount = input.LampCount,
                    LabelPhotoMissingReason = FixtureText(input.LabelPhotoMissingReason, 500, "label_photo_missing_reason", input.PoleId!),
                    Note = FixtureText(input.Note, 2000, "note", input.PoleId!),
                };
                if (NewFitting(action))
                {
                    if (row.ReplacedOn is not { } date || row.LampWatt is not (>= 1 and <= 10000)
                        || row.LampCount is not (>= 1 and <= 4) || input.WarrantyMonths is < 0 or > 120
                        || input.LabelPhotoMissingReason is not null && row.LabelPhotoMissingReason is null)
                        throw FixtureValidation("fixture_changes", row.PoleId);
                    try { row.WarrantyExpiry = input.WarrantyMonths is { } months ? date.AddMonths(months) : null; }
                    catch (ArgumentOutOfRangeException) { throw FixtureValidation("replaced_on", row.PoleId); }
                }
                else if (input.ReplacedOn is not null || input.Manufacturer is not null || input.LampModel is not null
                    || input.LampCode is not null || input.LampWatt is not null || input.LampCount is not null
                    || input.WarrantyMonths is not null || input.LabelPhotoMissingReason is not null)
                    throw FixtureValidation("fixture_changes", row.PoleId);
                if (action == FixtureChangeAction.NotFixed && row.Note is null) throw FixtureValidation("note", row.PoleId);
                reports.Add(row);
            }
        }
        var requested = reports.Select(x => x.PoleId).ToArray();
        var targets = await new WorkOrderPoleService(db).Targets(wo.WorkOrderId).AsNoTracking()
            .Select(p => new { p.PoleId, p.CommuneId }).ToDictionaryAsync(p => p.PoleId, ct);
        var invalid = requested.Where(id => !targets.TryGetValue(id, out var p) || p.CommuneId != wo.CommuneId).ToArray();
        if (invalid.Length > 0) throw Error("VALIDATION_FAILED", HttpStatusCode.BadRequest,
            ("field", "fixture_changes"), ("pole_ids", invalid));
        var required = await (from link in db.Set<WorkOrderFault>()
                              join fault in db.Set<Fault>() on link.FaultId equals fault.FaultId
                              where link.WorkOrderId == wo.WorkOrderId && fault.PoleId != null
                              select fault.PoleId!).Distinct().ToArrayAsync(ct);
        // As /poles, cross-scope legacy fault references never grant access to another commune's pole.
        var faulted = required.Where(targets.ContainsKey).ToArray();
        RequirePoles(ErrorCodes.FixtureChangesRequired, faulted.Except(requested, StringComparer.Ordinal));
        // Lock every pole that may receive an asset or status change before any fixture lock.
        var poleIds = requested.Concat(faulted).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        foreach (var poleId in poleIds)
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM pole WHERE pole_id = {poleId} FOR UPDATE", ct);
        var fixtures = await db.Set<Fixture>().AsNoTracking().Where(f => requested.Contains(f.PoleId) && f.RemovedDate == null)
            .Select(f => f.FixtureId).ToArrayAsync(ct);
        foreach (var fixtureId in fixtures.Order(StringComparer.Ordinal))
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM fixture WHERE fixture_id = {fixtureId} FOR UPDATE", ct);
        // Fresh reads under locks, including pole metadata, never cached inventory from before the wait.
        var poles = await new WorkOrderPoleService(db).Targets(wo.WorkOrderId).AsNoTracking()
            .Where(p => requested.Contains(p.PoleId)).ToDictionaryAsync(p => p.PoleId, ct);
        var moved = requested.Where(id => !poles.TryGetValue(id, out var p) || p.CommuneId != wo.CommuneId).ToArray();
        if (moved.Length > 0) throw Error("VALIDATION_FAILED", HttpStatusCode.BadRequest,
            ("field", "fixture_changes"), ("pole_ids", moved));
        var active = await db.Set<Fixture>().Where(f => requested.Contains(f.PoleId) && f.RemovedDate == null)
            .ToDictionaryAsync(f => f.PoleId, ct);
        if (verify) RequirePoles(ErrorCodes.FixtureStateChanged, reports.Where(r => active.GetValueOrDefault(r.PoleId)?.FixtureId != r.OldFixtureId).Select(r => r.PoleId));
        RequirePoles(ErrorCodes.FixtureNotInService, reports.Where(r => r.Action == FixtureChangeAction.Replaced && !active.ContainsKey(r.PoleId)).Select(r => r.PoleId));
        RequirePoles(ErrorCodes.FixtureAlreadyInService, reports.Where(r => r.Action == FixtureChangeAction.InstalledNew && active.ContainsKey(r.PoleId)).Select(r => r.PoleId));
        var photographed = await db.Set<RepairEvidence>().Where(e => e.WorkOrderId == wo.WorkOrderId && e.Kind == EvidenceKind.FixtureLabel)
            .Select(e => e.PoleId).ToArrayAsync(ct);
        RequirePoles(ErrorCodes.FixtureLabelRequired, reports.Where(r => NewFitting(r.Action)
            && r.LabelPhotoMissingReason is null && !photographed.Contains(r.PoleId)).Select(r => r.PoleId));
        // RFC-14: the order-wide `after` rule cannot say which lamp a photo shows. A not_fixed pole had nothing done, so it owes
        // none. Checked at completion only, so an order already waiting for approval is not stranded by it.
        if (!verify)
        {
            var shownAfter = await db.Set<RepairEvidence>().Where(e => e.WorkOrderId == wo.WorkOrderId && e.Kind == EvidenceKind.After)
                .Select(e => e.PoleId).ToArrayAsync(ct);
            var notFixedPoles = reports.Where(r => r.Action == FixtureChangeAction.NotFixed).Select(r => r.PoleId);
            RequirePoles("AFTER_EVIDENCE_REQUIRED",
                faulted.Except(notFixedPoles, StringComparer.Ordinal).Where(id => !shownAfter.Contains(id)));
        }
        var zone = agendaOptions.Zone();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(UtcMicrosecondClock.UtcNow(), zone));
        var assigned = wo.AssignedAt is { } at ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(at, zone)) : (DateOnly?)null;
        foreach (var row in reports)
        {
            var pole = poles[row.PoleId];
            row.CommuneId = pole.CommuneId;
            if (!verify) row.OldFixtureId = active.GetValueOrDefault(row.PoleId)?.FixtureId;
            if (row.ReplacedOn is { } date && (date > today || date < assigned
                || active.TryGetValue(row.PoleId, out var old) && date < old.InstallDate))
                throw FixtureValidation("replaced_on", row.PoleId);
        }
        var newReports = reports.Where(r => NewFitting(r.Action)).ToArray();
        var duplicates = newReports.Where(r => r.LampCode is not null)
            .GroupBy(r => (r.CommuneId, r.LampCode)).Where(g => g.Count() > 1).SelectMany(g => g).Select(r => r.PoleId).ToArray();
        if (duplicates.Length > 0) throw FixtureInput.LampCodeTaken(duplicates);
        foreach (var row in newReports)
            await FixtureInput.RequireLampCodeAsync(db, row.CommuneId, row.LampCode, row.PoleId, null, ct);
        if (!verify)
        {
            // Replace every field on retained keys and delete omitted ones, preserving EF tracked identities.
            db.RemoveRange(stored.Where(old => !requested.Contains(old.PoleId)));
            foreach (var row in reports)
            {
                var previous = stored.SingleOrDefault(old => old.PoleId == row.PoleId);
                if (previous is null) db.Add(row);
                else db.Entry(previous).CurrentValues.SetValues(row);
            }
        }
        return reports;
    }

    private static FixtureChangeRequest? ReadFixtureChange(JsonElement value)
    {
        try { return value.Deserialize<FixtureChangeRequest>(LuxMapJsonOptions.Default); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("pole_id", out var pole)
                && pole.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(pole.GetString()))
                throw FixtureValidation("fixture_changes", pole.GetString()!);
            throw OptionalJson.Invalid("fixture_changes");
        }
    }

    private static string? FixtureText(string? text, int max, string field, string poleId)
    {
        if (text?.Trim().Length > max) throw FixtureValidation(field, poleId);
        return FixtureInput.Text(text, max, field);
    }

    private static LuxMap.Shared.Http.LuxMapException FixtureValidation(string field, string poleId)
        => Error("VALIDATION_FAILED", HttpStatusCode.BadRequest, ("field", field), ("pole_ids", new[] { poleId }));

    private async Task ApplyFixtureChangesAsync(List<WorkOrderFixtureChange> reports, CancellationToken ct)
    {
        foreach (var report in reports.Where(r => NewFitting(r.Action)))
        {
            var pole = await db.Set<Pole>().AsNoTracking().SingleAsync(p => p.PoleId == report.PoleId, ct);
            if (report.OldFixtureId is { } oldId)
            {
                var old = await db.Set<Fixture>().SingleAsync(f => f.FixtureId == oldId, ct);
                old.RemovedDate = report.ReplacedOn;
                FixtureInput.Stamp(db, old, actor);
            }
            // Allocate before the audited save so its snapshot includes the new ID, as for work-order creation.
            var nextId = $"SELECT {LuxMap.Shared.Contracts.PrefixedIds.Fixture.DefaultValueSql} AS \"Value\"";
            var id = await db.Database.SqlQueryRaw<string>(nextId).SingleAsync(ct);
            var fixture = new Fixture
            {
                FixtureId = id, PoleId = pole.PoleId, CommuneId = pole.CommuneId, DataSource = pole.DataSource,
                FixtureType = FixtureType.LedRoadLamp, PowerSource = PowerSource.Grid, Slot = FixtureSlots.First,
                InstallDate = report.ReplacedOn!.Value, WarrantyExpiry = report.WarrantyExpiry,
                Manufacturer = report.Manufacturer, LampModel = report.LampModel, LampCode = report.LampCode,
                LampWatt = report.LampWatt!.Value, LampCount = report.LampCount!.Value,
            };
            db.Add(fixture);
            FixtureInput.Stamp(db, fixture, actor);
            report.NewFixtureId = id;
        }
    }
}
