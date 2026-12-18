using System.Linq.Expressions;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Contracts.Warranty;
using LuxMap.Shared.Csv;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Statistics;

public enum WarrantyAssetKind { Fixture, Cabinet, IotNode }

/// <summary>Asset warranty report statuses, including fixtures explicitly sold without a warranty.</summary>
public enum AssetWarrantyStatus
{
    Active = (int)WarrantyStatus.Active,
    Expiring = (int)WarrantyStatus.Expiring,
    Expired = (int)WarrantyStatus.Expired,
    Unknown = (int)WarrantyStatus.Unknown,
    NoWarranty,
}

public sealed record AssetWarrantyQuery(
    IReadOnlyList<WarrantyAssetKind>? AssetKinds,
    IReadOnlyList<AssetWarrantyStatus>? Statuses,
    IReadOnlyList<string>? CommuneIds,
    IReadOnlyList<DataSource>? DataSources,
    int? ExpiringWithinDays);

public sealed record AssetWarrantyItem
{
    public WarrantyAssetKind AssetKind { get; init; }
    public required string AssetId { get; init; }
    public string? Name { get; init; }
    public string? PoleId { get; init; }
    public string? SegmentId { get; init; }
    public string? SegmentName { get; init; }
    public string? CabinetId { get; init; }
    public string? CabinetName { get; init; }
    public required string CommuneId { get; init; }
    public DataSource DataSource { get; init; }
    public DateOnly? WarrantyExpiry { get; init; }
    public AssetWarrantyStatus WarrantyStatus { get; init; } = AssetWarrantyStatus.Unknown;
    public int? DaysRemaining { get; init; }
}

public sealed record AssetWarrantyCount(WarrantyAssetKind AssetKind, DataSource DataSource,
    int Active, int Expiring, int Expired, int Unknown, int NoWarranty, int Total);

public sealed record AssetWarrantyList(DateOnly Today, int ExpiringWithinDays, int Page, int PageSize, int Total,
    IReadOnlyList<AssetWarrantyCount> Counts, IReadOnlyList<AssetWarrantyItem> Items);

/// <summary>The SQL counterpart of Classify, shared by both warranty lists. Bounds come only from WarrantyWindow.</summary>
internal static class WarrantyStatusFilter
{
    internal static IQueryable<T> Apply<T>(IQueryable<T> rows, Expression<Func<T, DateOnly?>> expiry,
        IReadOnlyList<WarrantyStatus>? statuses, WarrantyWindow window,
        Expression<Func<T, bool>>? noWarranty = null, bool includeNoWarranty = false)
    {
        if (statuses is not { Count: > 0 } && !includeNoWarranty) return rows;
        DateOnly today = window.Today, last = window.LastExpiringDay;
        bool unknown = statuses?.Contains(WarrantyStatus.Unknown) == true, expired = statuses?.Contains(WarrantyStatus.Expired) == true,
            expiring = statuses?.Contains(WarrantyStatus.Expiring) == true, active = statuses?.Contains(WarrantyStatus.Active) == true;
        Expression<Func<DateOnly?, bool, bool>> predicate = (end, uncovered) => uncovered ? includeNoWarranty
            : (unknown && end == null) || (expired && end < today) || (expiring && end >= today && end <= last) || (active && end > last);
        var body = new ReplaceParameter(predicate.Parameters[0], expiry.Body).Visit(predicate.Body);
        var uncovered = noWarranty is null ? Expression.Constant(false)
            : new ReplaceParameter(noWarranty.Parameters[0], expiry.Parameters[0]).Visit(noWarranty.Body);
        body = new ReplaceParameter(predicate.Parameters[1], uncovered).Visit(body);
        return rows.Where(Expression.Lambda<Func<T, bool>>(body, expiry.Parameters));
    }

    private sealed class ReplaceParameter(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? replacement : node;
    }
}

public sealed partial class StatisticsService
{
    // Identical scalar projection on every branch keeps the union, filtering, ordering and paging in SQL.
    private sealed class AssetWarrantyRow
    {
        public int Kind { get; init; }
        public string Id { get; init; } = null!;
        public string? Name { get; init; }
        public string? PoleId { get; init; }
        public string? SegmentId { get; init; }
        public string? SegmentName { get; init; }
        public string? CabinetId { get; init; }
        public string? CabinetName { get; init; }
        public string CommuneId { get; init; } = null!;
        public DataSource DataSource { get; init; }
        public DateOnly? Expiry { get; init; }
        public bool NoWarranty { get; init; }
        public DateTime CreatedAt { get; init; }
    }

    private IQueryable<AssetWarrantyRow> AssetWarrantyRows(AssetWarrantyQuery query)
    {
        var fixtures = from f in db.Set<Fixture>().AsNoTracking().Where(f => f.RemovedDate == null)
                       join p in db.Set<Pole>().Where(p => p.RetiredAt == null) on f.PoleId equals p.PoleId
                       select new AssetWarrantyRow
                       {
                           Kind = 0, Id = f.FixtureId, Name = p.ExternalRef, PoleId = p.PoleId,
                           SegmentId = p.SegmentId,
                           SegmentName = db.Set<RoadSegment>().Where(s => s.SegmentId == p.SegmentId).Select(s => s.SegmentName).FirstOrDefault(),
                           CabinetId = null, CabinetName = null, CommuneId = p.CommuneId, DataSource = p.DataSource,
                           Expiry = f.WarrantyExpiry, NoWarranty = f.WarrantyExpiry == f.InstallDate, CreatedAt = f.CreatedAt,
                       };
        var cabinets = db.Set<ElectricalCabinet>().AsNoTracking().Where(c => c.RetiredAt == null).Select(c => new AssetWarrantyRow
        {
            Kind = 1, Id = c.CabinetId, Name = c.CabinetName, PoleId = null, SegmentId = null, SegmentName = null,
            CabinetId = c.CabinetId, CabinetName = c.CabinetName, CommuneId = c.CommuneId, DataSource = c.DataSource,
            Expiry = c.WarrantyExpiry, NoWarranty = false, CreatedAt = c.CreatedAt,
        });
        var nodes = db.Set<IotNode>().AsNoTracking().Select(n => new AssetWarrantyRow
        {
            Kind = 2, Id = n.NodeId, Name = null, PoleId = null, SegmentId = null, SegmentName = null,
            CabinetId = n.CabinetId,
            CabinetName = db.Set<ElectricalCabinet>().Where(c => c.CabinetId == n.CabinetId).Select(c => c.CabinetName).FirstOrDefault(),
            CommuneId = n.CommuneId, DataSource = n.DataSource, Expiry = n.WarrantyExpiry, NoWarranty = false, CreatedAt = n.CreatedAt,
        });
        var rows = fixtures.Concat(cabinets).Concat(nodes);
        if (query.CommuneIds is { } communes) rows = rows.Where(r => communes.Contains(r.CommuneId));
        if (query.DataSources is { Count: > 0 } sources) rows = rows.Where(r => sources.Contains(r.DataSource));
        return rows;
    }

    public async Task<AssetWarrantyList> AssetWarrantyAsync(AssetWarrantyQuery query, PageRequest? page, CancellationToken ct)
    {
        if (query.ExpiringWithinDays is { } days && days is < 0 or > WarrantyWindow.MaxExpiringWithinDays)
            throw Invalid("within_days", $"within_days must be between 0 and {WarrantyWindow.MaxExpiringWithinDays}.");
        var window = warranty.Window(query.ExpiringWithinDays);
        var rows = AssetWarrantyRows(query);
        var grouped = await rows.GroupBy(r => new { r.Kind, r.DataSource, r.Expiry, r.NoWarranty })
            .Select(g => new { g.Key.Kind, g.Key.DataSource, g.Key.Expiry, g.Key.NoWarranty, Count = g.Count() }).ToListAsync(ct);
        var counts = grouped.GroupBy(g => new { g.Kind, g.DataSource }).OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.DataSource)
            .Select(g =>
            {
                int Count(AssetWarrantyStatus status) => g.Where(r => ReportStatus(window, r.Expiry, r.NoWarranty) == status).Sum(r => r.Count);
                return new AssetWarrantyCount((WarrantyAssetKind)g.Key.Kind, g.Key.DataSource, Count(AssetWarrantyStatus.Active),
                    Count(AssetWarrantyStatus.Expiring), Count(AssetWarrantyStatus.Expired), Count(AssetWarrantyStatus.Unknown),
                    Count(AssetWarrantyStatus.NoWarranty), g.Sum(r => r.Count));
            }).ToArray();
        if (query.AssetKinds is { Count: > 0 } kinds)
        {
            var ranks = kinds.Select(k => (int)k).ToArray();
            rows = rows.Where(r => ranks.Contains(r.Kind));
        }
        var ordinaryStatuses = query.Statuses?.Where(s => s != AssetWarrantyStatus.NoWarranty).Select(s => (WarrantyStatus)s).ToArray();
        rows = WarrantyStatusFilter.Apply(rows, r => r.Expiry, ordinaryStatuses, window, r => r.NoWarranty,
            includeNoWarranty: query.Statuses?.Contains(AssetWarrantyStatus.NoWarranty) == true);
        var total = await rows.CountAsync(ct);
        if (page is null) CsvExport.EnsureWithinLimit(total);
        var ordered = rows.OrderBy(r => r.Expiry == null).ThenBy(r => r.Expiry).ThenBy(r => r.Kind)
            .ThenBy(r => r.CreatedAt).ThenBy(r => r.Id.Length).ThenBy(r => r.Id);
        var found = await (page is null ? ordered : ordered.Skip(page.Skip).Take(page.PageSize)).ToListAsync(ct);
        return new(window.Today, window.ExpiringWithinDays, page?.Page ?? PageRequest.FirstPage, page?.PageSize ?? found.Count,
            total, counts, found.Select(r => new AssetWarrantyItem
            {
                AssetKind = (WarrantyAssetKind)r.Kind, AssetId = r.Id, Name = r.Name, PoleId = r.PoleId,
                SegmentId = r.SegmentId, SegmentName = r.SegmentName, CabinetId = r.CabinetId, CabinetName = r.CabinetName,
                CommuneId = r.CommuneId, DataSource = r.DataSource, WarrantyExpiry = r.Expiry,
                WarrantyStatus = ReportStatus(window, r.Expiry, r.NoWarranty),
                DaysRemaining = r.NoWarranty ? null : window.DaysRemaining(r.Expiry),
            }).ToArray());
    }

    private static AssetWarrantyStatus ReportStatus(WarrantyWindow window, DateOnly? expiry, bool noWarranty)
        => noWarranty ? AssetWarrantyStatus.NoWarranty : (AssetWarrantyStatus)window.Classify(expiry);
}
