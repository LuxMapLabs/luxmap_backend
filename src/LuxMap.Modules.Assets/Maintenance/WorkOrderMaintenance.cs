using System.Net;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Contracts;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Assets.Maintenance;

public sealed record MaintenanceTarget(MaintenanceAssetKind AssetKind, string AssetId);

/// <summary>Safe scalar metadata, shared by the work-order target reader and offline snapshot.</summary>
public record MaintenanceTargetDetails
{
    public MaintenanceAssetKind AssetKind { get; init; }
    public required string AssetId { get; init; }
    public required string CommuneId { get; init; }
    public DataSource? DataSource { get; init; }
    public string? CabinetId { get; init; }
    public string? CabinetName { get; init; }
    public AssetLocation? Location { get; init; }
    public DateOnly? InstallDate { get; init; }
    public int? MaintenanceIntervalMonths { get; init; }
    public DateTime? LastMaintainedAt { get; init; }
    public DateOnly? NextMaintenanceDue { get; init; }
    public MaintenanceStatus MaintenanceStatus { get; init; }
    public DateTime? DeletedAt { get; init; }
}

/// <summary>Read under the shared device lock; callers supply their context, including background/system contexts.</summary>
public interface IActiveAssetMaintenanceLookup
{
    Task RequireNodeDeletableAsync(LuxMap.Persistence.LuxMapDbContext db, string nodeId, CancellationToken ct);

    /// <summary>Unreleased maintenance order per target: the same hold that answers 409 ASSET_ALREADY_IN_MAINTENANCE.</summary>
    Task<IReadOnlyDictionary<MaintenanceTarget, string>> ActiveWorkOrdersAsync(LuxMap.Persistence.LuxMapDbContext db,
        IReadOnlyCollection<MaintenanceTarget> targets, CancellationToken ct);
}

public sealed record MaintenanceNodeIdentity
{
    public required string NodeId { get; init; }
    public required string CommuneId { get; init; }
    public DateTime? DeletedAt { get; init; }
}

public sealed record WorkOrderMaintenanceLog(string MaintenanceId, MaintenanceAssetKind AssetKind, string AssetId,
    string CommuneId, DateTime PerformedAt, string PerformedBy, string Note, string WorkOrderId, DataSource DataSource, DateTime CreatedAt);

public sealed partial class AssetMaintenanceService
{
    public static void ValidateWorkOrderTargets(IReadOnlyList<MaintenanceTarget> targets)
    {
        if (targets.Count is < 1 or > 200 || targets.Any(t => t is null ||
            t.AssetKind is not (MaintenanceAssetKind.Cabinet or MaintenanceAssetKind.IotNode) ||
            string.IsNullOrWhiteSpace(t.AssetId) || t.AssetId.Length > 32 ||
            (t.AssetKind == MaintenanceAssetKind.Cabinet ? !t.AssetId.StartsWith("CAB-", StringComparison.Ordinal)
                : !t.AssetId.StartsWith("NODE-", StringComparison.Ordinal))) || targets.Distinct().Count() != targets.Count)
            throw OptionalJson.Invalid("asset_targets");
    }

    private static LuxMapException MissingTarget(MaintenanceTarget target) => new("ASSET_NOT_FOUND", HttpStatusCode.NotFound,
        "That asset does not exist, or it is outside your permitted commune scope.",
        new Dictionary<string, object?> { ["asset_kind"] = target.AssetKind, ["asset_id"] = target.AssetId });

    public async Task RequireWorkOrderTargetsVisibleAsync(IReadOnlyList<MaintenanceTarget> targets, CancellationToken ct)
    {
        var nodeIds = targets.Where(t => t.AssetKind == MaintenanceAssetKind.IotNode).Select(t => t.AssetId).ToArray();
        var cabinetIds = targets.Where(t => t.AssetKind == MaintenanceAssetKind.Cabinet).Select(t => t.AssetId).ToArray();
        var visibleNodes = await nodes.Query(db).Where(a => nodeIds.Contains(a.AssetId)).Select(a => a.AssetId).ToArrayAsync(ct);
        var visibleCabinets = await Cabinets().Where(a => cabinetIds.Contains(a.AssetId)).Select(a => a.AssetId).ToArrayAsync(ct);
        if (targets.FirstOrDefault(t => !(t.AssetKind == MaintenanceAssetKind.Cabinet ? visibleCabinets : visibleNodes).Contains(t.AssetId)) is { } missing)
            throw MissingTarget(missing);
    }

    /// <summary>Scope before locks; nodes ordinally, then cabinets ordinally. No save or audit in this method.</summary>
    public async Task<MaintenanceAssetRow[]> LockWorkOrderTargetsAsync(IReadOnlyList<MaintenanceTarget> targets, CancellationToken ct, bool batch = false)
    {
        if (!batch) ValidateWorkOrderTargets(targets);
        var nodeIds = targets.Where(t => t.AssetKind == MaintenanceAssetKind.IotNode).Select(t => t.AssetId).ToArray();
        var cabinetIds = targets.Where(t => t.AssetKind == MaintenanceAssetKind.Cabinet).Select(t => t.AssetId).ToArray();
        // Check the entire visible set before waiting on any row, including mixed batches.
        await RequireWorkOrderTargetsVisibleAsync(targets, ct);
        var found = new Dictionary<MaintenanceTarget, MaintenanceAssetRow>();
        foreach (var id in nodeIds.Order(StringComparer.Ordinal))
        {
            MaintenanceAssetRow row;
            try { row = await nodes.LockAsync(db, id, ct); }
            catch (LuxMapException e) when (e.StatusCode == HttpStatusCode.NotFound)
            { throw MissingTarget(new(MaintenanceAssetKind.IotNode, id)); }
            if (row.DataSource is not (DataSource.CalibrationRig or DataSource.Simulated)) throw OptionalJson.Invalid("data_source");
            found.Add(new(MaintenanceAssetKind.IotNode, id), row);
        }
        foreach (var id in cabinetIds.Order(StringComparer.Ordinal))
        {
            var commune = await Cabinets().Where(a => a.AssetId == id).Select(a => a.CommuneId).SingleOrDefaultAsync(ct) ?? throw MissingTarget(new(MaintenanceAssetKind.Cabinet, id));
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM electrical_cabinet WHERE cabinet_id = {id} AND commune_id = {commune} FOR UPDATE", ct);
            found.Add(new(MaintenanceAssetKind.Cabinet, id), await Cabinets().SingleOrDefaultAsync(a => a.AssetId == id, ct) ?? throw MissingTarget(new(MaintenanceAssetKind.Cabinet, id)));
        }
        return targets.Select(t => found[t]).ToArray();
    }

    /// <summary>D-7 A: first done only. Caller stages the WO, one Completed audit and notices in this same SaveChanges.</summary>
    public async Task<WorkOrderMaintenanceLog[]> StageWorkOrderAsync(string workOrderId, string commune,
        MaintenanceTarget[] targets, DateTime performedAt, DateTime now, string note, CancellationToken ct)
    {
        if (actor.UserId is null || actor.Role != UserRole.FieldEngineer)
            throw new LuxMapException("ROLE_FORBIDDEN", HttpStatusCode.Forbidden, "Only the assigned Field Engineer may complete maintenance.");
        if (note.Length is < 10 or > 2000) throw OptionalJson.Invalid("report_note");
        if (performedAt == DateTime.MinValue || performedAt == DateTime.MaxValue || performedAt > now.AddMinutes(5))
            throw OptionalJson.Invalid("performed_at");
        ValidateWorkOrderTargets(targets);
        var previous = await db.Set<AssetMaintenance>().AsNoTracking().Where(m => m.WorkOrderId == workOrderId).ToListAsync(ct);
        if (previous.Count > 0)
        {
            if (previous.Count != targets.Length || targets.Any(t => !previous.Any(m => m.AssetKind == t.AssetKind && (m.CabinetId ?? m.NodeId) == t.AssetId)))
                throw new InvalidOperationException("Maintenance history does not match immutable work-order targets.");
            return []; // Return/recomplete corrects the report, never the recorded visit.
        }
        var assets = await LockWorkOrderTargetsAsync(targets, ct);
        if (assets.Any(a => a.CommuneId != commune))
            throw new LuxMapException("CROSS_COMMUNE_REFERENCE", HttpStatusCode.Conflict, "All maintenance targets must share the order's commune.");
        var logs = new List<WorkOrderMaintenanceLog>();
        foreach (var asset in assets)
        {
            var idSql = $"SELECT {PrefixedIds.AssetMaintenance.DefaultValueSql} AS \"Value\"";
            var row = new AssetMaintenance
            {
                MaintenanceId = await db.Database.SqlQueryRaw<string>(idSql).SingleAsync(ct),
                AssetKind = asset.AssetKind, CabinetId = asset.AssetKind == MaintenanceAssetKind.Cabinet ? asset.AssetId : null,
                NodeId = asset.AssetKind == MaintenanceAssetKind.IotNode ? asset.AssetId : null,
                CommuneId = asset.CommuneId, PerformedAt = performedAt, PerformedBy = actor.UserId, Note = note,
                WorkOrderId = workOrderId, DataSource = asset.DataSource, CreatedAt = now,
            };
            db.Add(row);
            logs.Add(new(row.MaintenanceId, row.AssetKind, asset.AssetId, row.CommuneId, row.PerformedAt,
                row.PerformedBy, row.Note, workOrderId, row.DataSource, row.CreatedAt));
        }
        return logs.ToArray();
    }

    public async Task<IReadOnlyDictionary<MaintenanceTarget, MaintenanceTargetDetails>> DescribeWorkOrderTargetsAsync(
        IReadOnlyCollection<MaintenanceTarget> targets, CancellationToken ct)
    {
        var cabinets = targets.Where(t => t.AssetKind == MaintenanceAssetKind.Cabinet).Select(t => t.AssetId).Distinct().ToArray();
        var nodeIds = targets.Where(t => t.AssetKind == MaintenanceAssetKind.IotNode).Select(t => t.AssetId).Distinct().ToArray();
        var assets = await Cabinets().Where(a => cabinets.Contains(a.AssetId)).ToListAsync(ct);
        assets.AddRange(await nodes.Query(db).Where(a => nodeIds.Contains(a.AssetId)).ToListAsync(ct));
        var parentIds = assets.Select(a => a.CabinetId).OfType<string>().Distinct().ToArray();
        var names = await db.Set<ElectricalCabinet>().AsNoTracking().Where(c => parentIds.Contains(c.CabinetId))
            .ToDictionaryAsync(c => c.CabinetId, c => c.CabinetName, ct);
        var result = new Dictionary<MaintenanceTarget, MaintenanceTargetDetails>();
        foreach (var kind in new[] { MaintenanceAssetKind.Cabinet, MaintenanceAssetKind.IotNode })
        {
            if (!assets.Any(a => a.AssetKind == kind)) continue;
            var dates = await DatesAsync(kind, assets.Where(a => a.AssetKind == kind).Select(a => a.AssetId).ToArray(), ct);
            foreach (var a in assets.Where(a => a.AssetKind == kind))
            {
                var date = dates.GetValueOrDefault(a.AssetId) ?? new MaintenanceDates(null, null, MaintenanceStatus.Unknown, null);
                result.Add(new(kind, a.AssetId), new()
                {
                    AssetKind = kind, AssetId = a.AssetId, CommuneId = a.CommuneId, DataSource = a.DataSource,
                    CabinetId = a.CabinetId, CabinetName = a.CabinetId is { } c ? names.GetValueOrDefault(c) : null,
                    Location = a.Lat is { } lat && a.Lng is { } lng ? new() { Lat = lat, Lng = lng } : null,
                    InstallDate = a.InstallDate, MaintenanceIntervalMonths = a.MaintenanceIntervalMonths,
                    LastMaintainedAt = date.LastMaintainedAt, NextMaintenanceDue = date.NextMaintenanceDue, MaintenanceStatus = date.MaintenanceStatus,
                });
            }
        }
        var missing = nodeIds.Except(assets.Where(a => a.AssetKind == MaintenanceAssetKind.IotNode).Select(a => a.AssetId)).ToArray();
        var lastVisits = await db.Set<AssetMaintenance>().Where(m => m.NodeId != null && missing.Contains(m.NodeId))
            .GroupBy(m => m.NodeId!).Select(g => new { NodeId = g.Key, Last = g.Max(m => m.PerformedAt) })
            .ToDictionaryAsync(g => g.NodeId, g => (DateTime?)g.Last, ct);
        foreach (var identity in await nodes.Identities(db).Where(i => missing.Contains(i.NodeId)).ToListAsync(ct))
        {
            // Identity retains no source/location/register fields. Do not fabricate current metadata from a past visit.
            result.Add(new(MaintenanceAssetKind.IotNode, identity.NodeId), new()
            {
                AssetKind = MaintenanceAssetKind.IotNode, AssetId = identity.NodeId, CommuneId = identity.CommuneId,
                DeletedAt = identity.DeletedAt, LastMaintainedAt = lastVisits.GetValueOrDefault(identity.NodeId),
            });
        }
        return result;
    }
}
