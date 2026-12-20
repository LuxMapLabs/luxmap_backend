using System.Globalization;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace LuxMap.Modules.Assets.Import;

public sealed partial class AssetImportService
{
    private sealed record AssetKey(ImportKind Kind, string Code);
    private sealed record AssetSnapshot(ImportKind Kind, string Id, string? Code, string Revision,
        Dictionary<string, string?> Fields, string? PoleId = null);
    private sealed record Inventory(Dictionary<AssetKey, AssetSnapshot> ByCode,
        Dictionary<string, AssetSnapshot> ActiveFixtures);

    private async Task<Inventory> ReadInventoryAsync(string commune, CancellationToken ct)
    {
        var segments = await dbContext.Set<RoadSegment>().AsNoTracking().Where(x => x.CommuneId == commune).ToListAsync(ct);
        var cabinets = await dbContext.Set<ElectricalCabinet>().AsNoTracking().HoldingTheirCode().Where(x => x.CommuneId == commune).ToListAsync(ct);
        var feeders = await dbContext.Set<Feeder>().AsNoTracking().Where(x => x.CommuneId == commune).ToListAsync(ct);
        var poles = await dbContext.Set<Pole>().AsNoTracking().HoldingTheirCode().Where(x => x.CommuneId == commune).ToListAsync(ct);
        var fixtures = await dbContext.Set<Fixture>().AsNoTracking().HoldingTheirCode().Where(x => x.CommuneId == commune).ToListAsync(ct);
        var segmentCodes = segments.ToDictionary(x => x.SegmentId, x => x.ExternalRef);
        var cabinetCodes = cabinets.ToDictionary(x => x.CabinetId, x => x.ExternalRef);
        var feederCodes = feeders.ToDictionary(x => x.FeederId, x => x.ExternalRef);
        var poleCodes = poles.ToDictionary(x => x.PoleId, x => x.ExternalRef);

        var rows = new List<AssetSnapshot>();
        rows.AddRange(segments.Select(x => Record(ImportKind.Segments, x.SegmentId, x.ExternalRef, x.UpdatedAt,
            ("segment_name", x.SegmentName), ("road_class", WireEnum.Name(x.RoadClass)), ("length_m", x.LengthM),
            ("geom_wkt", x.Geom), ("data_source", WireEnum.Name(x.DataSource)))));
        rows.AddRange(cabinets.Select(x => Record(ImportKind.Cabinets, x.CabinetId, x.ExternalRef, x.UpdatedAt,
            ("cabinet_name", x.CabinetName), ("geom_wkt", x.Geom), ("data_source", WireEnum.Name(x.DataSource)),
            ("install_date", x.InstallDate), ("managing_unit", x.ManagingUnit), ("warranty_expiry", x.WarrantyExpiry),
            ("rated_capacity_kva", x.RatedCapacityKva), ("maintenance_interval_months", x.MaintenanceIntervalMonths),
            ("segment_external_ref", Link(segmentCodes, x.SegmentId)), ("segment_id", x.SegmentId))));
        rows.AddRange(feeders.Select(x => Record(ImportKind.Feeders, x.FeederId, x.ExternalRef, x.UpdatedAt,
            ("feeder_name", x.FeederName), ("cabinet_external_ref", Link(cabinetCodes, x.CabinetId)), ("cabinet_id", x.CabinetId),
            ("cabinet_source", x.CabinetSource is { } source ? WireEnum.Name(source) : null))));
        rows.AddRange(poles.Select(x => Record(ImportKind.Poles, x.PoleId, x.ExternalRef, x.UpdatedAt,
            ("segment_external_ref", Link(segmentCodes, x.SegmentId)), ("feeder_external_ref", Link(feederCodes, x.FeederId)),
            ("segment_id", x.SegmentId), ("feeder_id", x.FeederId),
            ("feeder_source", x.FeederSource is { } source ? WireEnum.Name(source) : null),
            ("geom_wkt", x.Geom), ("near_sensitive_poi", x.NearSensitivePoi), ("note", x.Note),
            ("data_source", WireEnum.Name(x.DataSource)), ("install_date", x.InstallDate), ("managing_unit", x.ManagingUnit), ("is_owned", x.IsOwned), ("material", x.Material), ("height_m", x.HeightM), ("cross_section_size_mm", x.CrossSectionSizeMm), ("cross_section_shape", x.CrossSectionShape))));
        var lamps = fixtures.Select(x => Record(ImportKind.Fixtures, x.FixtureId, x.LampCode, x.UpdatedAt,
            ("lamp_code", x.LampCode), ("lamp_model", x.LampModel), ("manufacturer", x.Manufacturer), ("pole_external_ref", Link(poleCodes, x.PoleId)),
            ("pole_id", x.PoleId), ("fixture_type", WireEnum.Name(x.FixtureType)), ("power_source", WireEnum.Name(x.PowerSource)),
            ("data_source", WireEnum.Name(x.DataSource)), ("lamp_watt", x.LampWatt), ("lamp_count", x.LampCount),
            ("install_date", x.InstallDate), ("removed_date", x.RemovedDate), ("warranty_expiry", x.WarrantyExpiry),
            ("note", x.Note), ("rated_lifetime_hours", x.RatedLifetimeHours)) with { PoleId = x.PoleId }).ToArray();
        rows.AddRange(lamps);
        return new(rows.Where(x => x.Code is not null).ToDictionary(x => new AssetKey(x.Kind, x.Code!)),
            lamps.Where(x => x.Fields["removed_date"] is null).ToDictionary(x => x.PoleId!));
    }

    private static string? Link(Dictionary<string, string?> codes, string? id) =>
        id is null ? null : codes.GetValueOrDefault(id);

    private static AssetSnapshot Record(ImportKind kind, string id, string? code, DateTime version,
        params (string Field, object? Value)[] fields) =>
        new(kind, id, code, version.Ticks.ToString(CultureInfo.InvariantCulture),
            fields.ToDictionary(x => x.Field, x => FieldValue(x.Value), StringComparer.Ordinal));

    private static string? FieldValue(object? value) => value switch
    {
        null => null,
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Geometry geometry => geometry.AsText(),
        bool flag => flag ? "true" : "false",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };
}
