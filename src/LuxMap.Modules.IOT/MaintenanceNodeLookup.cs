using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Maintenance;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace LuxMap.Modules.IOT;

public sealed class MaintenanceNodeLookup : IMaintenanceNodeLookup
{
    public IQueryable<MaintenanceNodeIdentity> Identities(LuxMapDbContext db)
        => db.Set<IotNodeIdentity>().AsNoTracking().Select(i => new MaintenanceNodeIdentity { NodeId = i.NodeId, CommuneId = i.CommuneId, DeletedAt = i.DeletedAt });

    public IQueryable<MaintenanceAssetRow> Query(LuxMapDbContext db)
        => from node in db.Set<IotNode>().AsNoTracking()
           join cabinet in db.Set<ElectricalCabinet>() on node.CabinetId equals cabinet.CabinetId into cabinets
           from cabinet in cabinets.DefaultIfEmpty()
           select new MaintenanceAssetRow
           {
               AssetKind = MaintenanceAssetKind.IotNode, AssetId = node.NodeId, CabinetId = node.CabinetId,
               CommuneId = node.CommuneId, DataSource = node.DataSource, InstallDate = node.InstallDate,
               MaintenanceIntervalMonths = node.MaintenanceIntervalMonths, AssetCreatedAt = node.CreatedAt, AssetRetiredAt = null,
               Lat = cabinet == null ? null : cabinet.Geom.Y, Lng = cabinet == null ? null : cabinet.Geom.X,
           };

    public async Task<MaintenanceAssetRow> LockAsync(LuxMapDbContext db, string nodeId, CancellationToken ct)
    {
        var commune = await db.Set<IotNode>().Where(n => n.NodeId == nodeId).Select(n => n.CommuneId).FirstOrDefaultAsync(ct)
            ?? throw Missing();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM iot_node WHERE node_id = {nodeId} AND commune_id = {commune} FOR UPDATE", ct);
        return await Query(db).SingleOrDefaultAsync(n => n.AssetId == nodeId, ct) ?? throw Missing();
    }

    private static LuxMapException Missing() => new(ErrorCodes.AssetNotFound, HttpStatusCode.NotFound,
        "That device does not exist, or it is outside your permitted commune scope.");
}
