using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Maintenance;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.WorkOrders;

public sealed record WorkOrderAssetItem : MaintenanceTargetDetails
{
    [SetsRequiredMembers]
    public WorkOrderAssetItem(MaintenanceTargetDetails item) : base(item) { }
    public string WorkOrderId { get; init; } = null!;
    public int Position { get; init; }
}

public sealed class ActiveAssetMaintenanceLookup : IActiveAssetMaintenanceLookup
{
    public async Task RequireNodeDeletableAsync(LuxMapDbContext db, string nodeId, CancellationToken ct)
    {
        // Target scope is commune-only, intentionally independent of the assignee filter on its parent.
        if (await db.Set<WorkOrderAssetTarget>().AnyAsync(t => t.NodeId == nodeId && t.ReleasedAt == null, ct))
            throw new LuxMapException("ASSET_IN_USE", HttpStatusCode.Conflict,
                "This node is an unreleased maintenance target. Verify or cancel its work order before deletion.");
    }

    public async Task<IReadOnlyDictionary<MaintenanceTarget, string>> ActiveWorkOrdersAsync(LuxMapDbContext db,
        IReadOnlyCollection<MaintenanceTarget> targets, CancellationToken ct)
    {
        if (targets.Count == 0) return new Dictionary<MaintenanceTarget, string>();
        var rows = await Holding(db, targets).Select(t => new { t.AssetKind, AssetId = t.CabinetId ?? t.NodeId!, t.WorkOrderId }).ToListAsync(ct);
        // At most one row per asset: ux_wo_asset_target_{cabinet,node}_active.
        return rows.ToDictionary(r => new MaintenanceTarget(r.AssetKind, r.AssetId), r => r.WorkOrderId);
    }

    /// <summary>Unreleased targets (released only on verify/cancel), so done and returned orders still hold their assets.</summary>
    internal static IQueryable<WorkOrderAssetTarget> Holding(LuxMapDbContext db, IReadOnlyCollection<MaintenanceTarget> targets)
    {
        var nodeIds = targets.Where(t => t.AssetKind == MaintenanceAssetKind.IotNode).Select(t => t.AssetId).ToArray();
        var cabinetIds = targets.Where(t => t.AssetKind == MaintenanceAssetKind.Cabinet).Select(t => t.AssetId).ToArray();
        return db.Set<WorkOrderAssetTarget>().AsNoTracking().Where(t => t.ReleasedAt == null &&
            (cabinetIds.Contains(t.CabinetId!) || nodeIds.Contains(t.NodeId!)));
    }
}

public sealed partial class WorkOrderService
{
    private static MaintenanceTarget[] MaintenanceTargets(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Array || body.GetArrayLength() is < 1 or > 200)
            throw OptionalJson.Invalid("asset_targets");
        var targets = new List<MaintenanceTarget>();
        foreach (var item in body.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 2 ||
                !item.TryGetProperty("asset_kind", out var kind) || !item.TryGetProperty("asset_id", out var id) ||
                id.ValueKind != JsonValueKind.String) throw OptionalJson.Invalid("asset_targets");
            try { targets.Add(new(kind.Deserialize<MaintenanceAssetKind>(LuxMapJsonOptions.Default), id.GetString()!)); }
            catch (JsonException) { throw OptionalJson.Invalid("asset_targets"); }
        }
        AssetMaintenanceService.ValidateWorkOrderTargets(targets);
        return targets.ToArray();
    }

    private static LuxMapException AssetConflict(WorkOrderAssetTarget target) => Error("ASSET_ALREADY_IN_MAINTENANCE",
        HttpStatusCode.Conflict, ("asset_kind", target.AssetKind), ("asset_id", target.CabinetId ?? target.NodeId), ("work_order_id", target.WorkOrderId));

    private async Task<WorkOrderDetail> CreateMaintenanceCore(CreateWorkOrderRequest request, string title, CancellationToken ct)
    {
        if (OptionalJson.Present(request.CommuneId)) throw Error("SERVER_OWNED_FIELD", HttpStatusCode.BadRequest);
        if (request.HasFaultIds || request.HasSegmentId || request.HasSegmentIds || request.HasPoleIds)
            throw OptionalJson.Invalid("fault_ids / segment_id / segment_ids / pole_ids");
        var targets = MaintenanceTargets(request.AssetTargets);
        var assets = await maintenance.LockWorkOrderTargetsAsync(targets, ct);
        var commune = assets[0].CommuneId;
        if (assets.Any(a => a.CommuneId != commune)) throw Error("CROSS_COMMUNE_REFERENCE", HttpStatusCode.Conflict);
        var busy = await ActiveAssetMaintenanceLookup.Holding(db, targets).FirstOrDefaultAsync(ct);
        if (busy is not null) throw AssetConflict(busy);
        if (request.AssignedTo is not null) await RequireAssignee(request.AssignedTo, commune, ct);
        var now = UtcMicrosecondClock.UtcNow();
        var idSql = $"SELECT {PrefixedIds.WorkOrder.DefaultValueSql} AS \"Value\"";
        var id = await db.Database.SqlQueryRaw<string>(idSql).SingleAsync(ct);
        var wo = new WorkOrder
        {
            WorkOrderId = id, CommuneId = commune, TaskKind = TaskKind.Maintenance, Title = title,
            CreatedBy = ActorId, AssignedTo = request.AssignedTo, AssignedAt = request.AssignedTo is null ? null : now,
            WoStatus = request.AssignedTo is null ? WorkOrderStatus.Open : WorkOrderStatus.Assigned,
            ScheduledDate = request.ScheduledDate, DueDate = request.DueDate, Note = request.Note,
            MaterialsNote = Materials(request.MaterialsNote), CreatedAt = now, UpdatedAt = now,
        };
        db.Add(wo);
        db.AddRange(targets.Select((t, position) => new WorkOrderAssetTarget
        {
            WorkOrderId = id, Position = position, CommuneId = commune, AssetKind = t.AssetKind,
            CabinetId = t.AssetKind == MaintenanceAssetKind.Cabinet ? t.AssetId : null,
            NodeId = t.AssetKind == MaintenanceAssetKind.IotNode ? t.AssetId : null,
        }));
        Record(wo, AuditAction.Created, null, new { work_order = Snapshot(wo, []), asset_targets = targets }, now, request.Note);
        Notify(WorkOrderNotices.Assigned(wo), [wo.AssignedTo], now);
        await Save(id, [], ct);
        return await Detail(id, ct);
    }

    private async Task PrelockMaintenanceBatchAsync(CreateWorkOrderRequest[] items, CancellationToken ct)
    {
        var all = new List<MaintenanceTarget>();
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i]?.TaskKind != TaskKind.Maintenance) continue;
            try
            {
                var targets = MaintenanceTargets(items[i].AssetTargets);
                // Validate availability before union locks, preserving the original batch index.
                await maintenance.RequireWorkOrderTargetsVisibleAsync(targets, ct);
                all.AddRange(targets);
            }
            catch (LuxMapException error)
            {
                throw new LuxMapException(error.Code, error.StatusCode, error.Message,
                    error.Details.Concat(new[] { new KeyValuePair<string, object?>("index", i) }).ToDictionary());
            }
        }
        if (all.Count == 0) return;
        try { await maintenance.LockWorkOrderTargetsAsync(all.Distinct().ToArray(), ct, batch: true); }
        catch (LuxMapException error)
        {
            var affected = error.Details.GetValueOrDefault("asset_id") as string;
            var index = Array.FindIndex(items, r => r?.TaskKind == TaskKind.Maintenance &&
                (affected is null || MaintenanceTargets(r.AssetTargets).Any(t => t.AssetId == affected)));
            throw new LuxMapException(error.Code, error.StatusCode, error.Message,
                error.Details.Concat(new[] { new KeyValuePair<string, object?>("index", index) }).ToDictionary());
        }
    }

    public async Task<PagedResult<WorkOrderAssetItem>> AssetsAsync(string id, PageRequest page, CancellationToken ct)
    {
        var wo = await Find(id, ct); // Both commune and assignee filters, before any target/metadata lookup.
        if (wo.TaskKind != TaskKind.Maintenance) return PagedResult<WorkOrderAssetItem>.From(page, 0, []);
        var rows = db.Set<WorkOrderAssetTarget>().AsNoTracking().Where(t => t.WorkOrderId == id);
        var total = await rows.CountAsync(ct);
        var targets = await rows.OrderBy(t => t.Position).Skip(page.Skip).Take(page.PageSize).ToArrayAsync(ct);
        return PagedResult<WorkOrderAssetItem>.From(page, total, await AssetItemsAsync(targets, ct));
    }

    /// <summary>All targets of already-visible orders; no page cap for the default offline bundle.</summary>
    public async Task<WorkOrderAssetItem[]> MaintenanceAssetsAsync(IReadOnlyCollection<string> orderIds, CancellationToken ct)
    {
        var visible = db.Set<WorkOrder>().Where(w => orderIds.Contains(w.WorkOrderId) && w.TaskKind == TaskKind.Maintenance);
        var rows = await (from w in visible.AsNoTracking()
                          join t in db.Set<WorkOrderAssetTarget>().AsNoTracking() on w.WorkOrderId equals t.WorkOrderId
                          orderby w.CreatedAt, w.WorkOrderId.Length, w.WorkOrderId, t.Position
                          select t).ToArrayAsync(ct);
        return await AssetItemsAsync(rows, ct);
    }

    private async Task<WorkOrderAssetItem[]> AssetItemsAsync(WorkOrderAssetTarget[] rows, CancellationToken ct)
    {
        var details = await maintenance.DescribeWorkOrderTargetsAsync(rows.Select(Target).Distinct().ToArray(), ct);
        return rows.Select(t => new WorkOrderAssetItem(details[Target(t)]) { WorkOrderId = t.WorkOrderId, Position = t.Position }).ToArray();
    }

    private static MaintenanceTarget Target(WorkOrderAssetTarget t) => new(t.AssetKind, t.CabinetId ?? t.NodeId!);
}
