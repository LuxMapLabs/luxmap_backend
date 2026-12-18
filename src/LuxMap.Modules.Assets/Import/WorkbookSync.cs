using System.Globalization;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Http;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace LuxMap.Modules.Assets.Import;

public sealed partial class AssetImportService
{
    private async Task<bool> DeleteWorkbookRowsAsync(ImportKind kind, List<ImportRowReader> readers, string commune,
        List<WorkbookRowError> errors, Dictionary<ImportKind, WorkbookKindCounts> counts, CancellationToken ct)
    {
        var refs = readers.Where(r => r.IsValid).Select(r => r.Optional("external_ref")!).ToArray();
        if (refs.Length == 0) return true;
        var ids = kind switch
        {
            ImportKind.Poles => await DeleteIdsAsync<Pole>("PoleId"),
            ImportKind.Feeders => await DeleteIdsAsync<Feeder>("FeederId"),
            ImportKind.Cabinets => await DeleteIdsAsync<ElectricalCabinet>("CabinetId"),
            ImportKind.Segments => await DeleteIdsAsync<RoadSegment>("SegmentId"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        foreach (var reader in readers.Where(r => r.IsValid))
        {
            var reference = reader.Optional("external_ref")!;
            if (!ids.TryGetValue(reference, out var id))
            {
                errors.Add(new(WorkbookSheets.Name(kind), reader.Row.Row, "external_ref",
                    $"Cannot delete '{reference}': external_ref matches nothing in this commune."));
                continue;
            }
            try
            {
                switch (kind)
                {
                    case ImportKind.Poles: await crud.DeletePoleAsync(id, ct); break;
                    case ImportKind.Feeders: await crud.DeleteFeederAsync(id, ct); break;
                    case ImportKind.Cabinets: await crud.DeleteCabinetAsync(id, ct); break;
                    case ImportKind.Segments: await crud.DeleteSegmentAsync(id, ct); break;
                }
                counts[kind] = counts[kind] with { Deleted = counts[kind].Deleted + 1 };
            }
            catch (LuxMapException ex) when (ex.Code is ErrorCodes.AssetInUse or ErrorCodes.AssetNotFound)
            {
                // Constraint/table are the CRUD service's authoritative explanation, including cascaded fixture FKs.
                errors.Add(new(WorkbookSheets.Name(kind), reader.Row.Row, "external_ref",
                    $"Cannot delete '{reference}': {ex.Message} {string.Join(", ", ex.Details.Select(d => $"{d.Key}: {d.Value}"))}"));
                return false;
            }
        }
        return true;

        Task<Dictionary<string, string>> DeleteIdsAsync<T>(string idColumn) where T : class
            => dbContext.Set<T>().HoldingTheirCode().Where(e => EF.Property<string>(e, "CommuneId") == commune
                    && refs.Contains(EF.Property<string>(e, "ExternalRef")))
                .Select(e => new { Reference = EF.Property<string>(e, "ExternalRef"), Id = EF.Property<string>(e, idColumn) })
                .ToDictionaryAsync(e => e.Reference, e => e.Id, ct);
    }

    private sealed class NearbyPole
    {
        public int Row { get; init; }
        public string? Reference { get; init; }
        public string Id { get; init; } = null!;
        public double Distance { get; init; }
    }

    private async Task WarnNearbyWorkbookPolesAsync(List<ImportRowReader> readers, string commune,
        List<WorkbookRowError> warnings, CancellationToken ct)
    {
        var rows = readers.Where(r => r.IsValid).ToDictionary(r => r.Optional("external_ref")!, r => r.Row.Row,
            StringComparer.Ordinal);
        if (rows.Count == 0) return;
        var refs = rows.Keys.ToArray();
        // Upserts have been saved inside the transaction: DB and file neighbours now share one query path.
        var positions = await dbContext.Set<Pole>().AsNoTracking().Where(p => p.RetiredAt == null)
            .Where(p => p.CommuneId == commune && refs.Contains(p.ExternalRef!) && p.Geom != null)
            .ToListAsync(ct);
        foreach (var batch in positions.Chunk(100))
        {
            // At most one warning per input row, at most 100 results/roundtrip; no per-row DB calls or pair explosion.
            foreach (var other in await NearbyWorkbookPoleQuery(batch, rows, commune).ToListAsync(ct))
                warnings.Add(new(WorkbookSheets.Name(ImportKind.Poles), other.Row, "pole_lat",
                    string.Create(CultureInfo.InvariantCulture,
                        $"Another pole '{other.Reference ?? other.Id}' is {other.Distance:F2} m away (within 3 m).")));
        }
    }

    private IQueryable<NearbyPole> NearbyWorkbookPoleQuery(Pole[] batch, Dictionary<string, int> rows, string commune)
    {
        IQueryable<NearbyPole>? query = null;
        foreach (var position in batch)
        {
            var point = position.Geom!;
            // Conservative angular bbox only, never a distance measurement. 0.001 degrees exceeds 3 m
            // throughout Vietnam (EPSG:3405's area of use); refinement below is exclusively in metres.
            var envelope = new Envelope(point.Coordinate);
            envelope.ExpandBy(0.001);
            var box = point.Factory.ToGeometry(envelope);
            box.SRID = SpatialConstants.Srid;
            var row = rows[position.ExternalRef!];
            var nearest = dbContext.Set<Pole>().AsNoTracking().Where(p => p.RetiredAt == null)
                .Where(p => p.CommuneId == commune && p.PoleId != position.PoleId
                    && p.ExternalRef != position.ExternalRef && p.Geom != null && p.Geom.Intersects(box))
                .Select(p => new NearbyPole { Row = row, Reference = p.ExternalRef, Id = p.PoleId, Distance = SpatialFunctions.DistanceMeters(p.Geom!, point) })
                .Where(p => p.Distance <= 3)
                .OrderBy(p => p.Distance).ThenBy(p => p.Reference).ThenBy(p => p.Id.Length).ThenBy(p => p.Id).Take(1);
            query = query is null ? nearest : query.Concat(nearest);
        }
        return query!;
    }
}
