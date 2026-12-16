using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace LuxMap.Api.Tests;

/// <summary>
/// Asset records for a database stopped at an older migration: EF would write columns added later (testing.md).
/// The returned objects carry the ids only and are NOT tracked.
/// </summary>
internal static class OldSchemaDevice
{
    public static async Task<ElectricalCabinet> CabinetAsync(LuxMapDbContext db, string communeId, string name, DataSource source)
    {
        var id = await NextIdAsync(db, PrefixedIds.ElectricalCabinet.DefaultValueSql);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO electrical_cabinet (cabinet_id, cabinet_name, commune_id, data_source, geom) "
            + "VALUES ({0}, {1}, {2}, {3}, ST_SetSRID(ST_MakePoint(106, 10), 4326))",
            id, name, communeId, WireEnum.Name(source));
        return new ElectricalCabinet
        {
            CabinetId = id, CabinetName = name, CommuneId = communeId, DataSource = source,
            Geom = new Point(106, 10) { SRID = 4326 },
        };
    }

    public static async Task<IotNode> NodeAsync(LuxMapDbContext db, string communeId, string cabinetId, DataSource source)
    {
        var id = await NextIdAsync(db, PrefixedIds.IotNode.DefaultValueSql);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO iot_node (node_id, cabinet_id, commune_id, data_source, node_role) "
            + "VALUES ({0}, {1}, {2}, {3}, 'segment_controller')",
            id, cabinetId, communeId, WireEnum.Name(source));
        return new IotNode { NodeId = id, CabinetId = cabinetId, CommuneId = communeId, DataSource = source };
    }

    public static async Task<Pole> PoleAsync(LuxMapDbContext db, string communeId, DataSource source)
    {
        var id = await NextIdAsync(db, PrefixedIds.Pole.DefaultValueSql);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO pole (pole_id, commune_id, data_source) VALUES ({0}, {1}, {2})",
            id, communeId, WireEnum.Name(source));
        return new Pole { PoleId = id, CommuneId = communeId, DataSource = source };
    }

    private static Task<string> NextIdAsync(LuxMapDbContext db, string defaultValueSql)
    {
        var idSql = $"SELECT {defaultValueSql} AS \"Value\"";
        return db.Database.SqlQueryRaw<string>(idSql).SingleAsync();
    }
}
