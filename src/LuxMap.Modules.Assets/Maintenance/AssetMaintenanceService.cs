using System.Net;
using LuxMap.Modules.Assets.Configurations;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Warranty;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Http;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LuxMap.Modules.Assets.Maintenance;

public sealed partial class AssetMaintenanceService(LuxMapDbContext db, IMaintenanceNodeLookup nodes,
    ICurrentActorAccessor actor, ICommuneScopeAccessor scope, IAuditTrail audit, TimeProvider clock, WarrantyOptions calendar,
    IActiveAssetMaintenanceLookup activeMaintenance)
{
    private static LuxMapException Missing() => new(ErrorCodes.AssetNotFound, HttpStatusCode.NotFound,
        "That asset or maintenance event does not exist, or it is outside your permitted commune scope.");
    private static LuxMapException Conflict() => new(ErrorCodes.IdempotencyConflict, HttpStatusCode.Conflict,
        "That client_op_id has already been used with different input, or is outside your permitted commune scope.");

    private void RequireManager()
    {
        if (actor.UserId is null) throw new LuxMapException("UNAUTHENTICATED", HttpStatusCode.Unauthorized, "Authentication is required.");
        if (actor.Role != UserRole.Manager) throw new LuxMapException(ErrorCodes.RoleForbidden, HttpStatusCode.Forbidden, "Only a Manager may enter maintenance history.");
    }

    private IQueryable<MaintenanceAssetRow> Cabinets(bool inServiceOnly = false) => db.Set<ElectricalCabinet>().AsNoTracking()
        .Where(c => !inServiceOnly || c.RetiredAt == null).Select(c => new MaintenanceAssetRow
    {
        AssetKind = MaintenanceAssetKind.Cabinet, AssetId = c.CabinetId, CabinetId = c.CabinetId, CommuneId = c.CommuneId,
        DataSource = c.DataSource, Lat = c.Geom.Y, Lng = c.Geom.X, InstallDate = c.InstallDate,
        MaintenanceIntervalMonths = c.MaintenanceIntervalMonths, AssetCreatedAt = c.CreatedAt, AssetRetiredAt = c.RetiredAt,
    });

    private IQueryable<MaintenanceAssetRow> Assets(MaintenanceAssetKind? kind, bool inServiceOnly = false) => kind switch
    {
        MaintenanceAssetKind.Cabinet => Cabinets(inServiceOnly),
        MaintenanceAssetKind.IotNode => nodes.Query(db),
        null => Cabinets(inServiceOnly).Concat(nodes.Query(db)),
        _ => throw OptionalJson.Invalid("asset_kind"),
    };

    private IQueryable<AssetMaintenanceItem> Items(IQueryable<AssetMaintenance> rows)
        => rows.Select(m => new AssetMaintenanceItem
        {
            MaintenanceId = m.MaintenanceId, AssetKind = m.AssetKind, AssetId = m.CabinetId ?? m.NodeId ?? m.PoleId!,
            CommuneId = m.CommuneId, PerformedAt = m.PerformedAt, PerformedBy = m.PerformedBy,
            PerformedByName = db.Set<AppUser>().Where(u => u.UserId == m.PerformedBy).Select(u => u.FullName).First()!,
            Note = m.Note, WorkOrderId = m.WorkOrderId, DataSource = m.DataSource, CreatedAt = m.CreatedAt,
        });

    public async Task<AssetMaintenanceItem> GetAsync(string id, CancellationToken ct)
        => await Items(db.Set<AssetMaintenance>().AsNoTracking().Where(m => m.MaintenanceId == id)).SingleOrDefaultAsync(ct) ?? throw Missing();

    public async Task<(AssetMaintenanceItem Item, bool Created)> CreateAsync(CreateAssetMaintenanceRequest request, CancellationToken ct)
    {
        RequireManager();
        if (request.AssetKind is not { } kind || !Enum.IsDefined(kind)) throw OptionalJson.Invalid("asset_kind");
        if (string.IsNullOrWhiteSpace(request.AssetId) || request.AssetId.Length > 32) throw OptionalJson.Invalid("asset_id");
        if (string.IsNullOrWhiteSpace(request.PerformedBy) || request.PerformedBy.Length > 32) throw OptionalJson.Invalid("performed_by");
        if (request.ClientOpId is not { } op || op == Guid.Empty) throw OptionalJson.Invalid("client_op_id");
        var note = request.Note?.Trim();
        if (string.IsNullOrEmpty(note) || note.Length > 2000) throw OptionalJson.Invalid("note");
        if (request.PerformedAt is not { } input || input == DateTime.MinValue || input == DateTime.MaxValue) throw OptionalJson.Invalid("performed_at");
        var utc = UtcNormalization.ToUtc(input);
        var performed = new DateTime(utc.Ticks - utc.Ticks % 10, DateTimeKind.Utc);

        // Replays compare submitted facts, before considering today's source, active-node state or clock tolerance.
        async Task<AssetMaintenanceItem?> Replay()
        {
            var old = await db.Set<AssetMaintenance>().AsNoTracking().SingleOrDefaultAsync(m => m.ClientOpId == op, ct);
            if (old is null) return null;
            if (old.AssetKind != kind || (old.CabinetId ?? old.NodeId ?? old.PoleId) != request.AssetId || old.PerformedAt != performed ||
                old.PerformedBy != request.PerformedBy || old.Note != note || old.WorkOrderId is not null) throw Conflict();
            return await GetAsync(old.MaintenanceId, ct);
        }
        if (await Replay() is { } replay) return (replay, false);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        MaintenanceAssetRow target;
        if (kind == MaintenanceAssetKind.IotNode) target = await nodes.LockAsync(db, request.AssetId, ct);
        else if (kind == MaintenanceAssetKind.Pole)
        {
            var commune = await db.Set<Pole>().Where(p => p.PoleId == request.AssetId)
                .Select(p => p.CommuneId).SingleOrDefaultAsync(ct) ?? throw Missing();
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM pole WHERE pole_id = {request.AssetId} AND commune_id = {commune} FOR UPDATE", ct);
            target = await db.Set<Pole>().AsNoTracking().Where(p => p.PoleId == request.AssetId)
                .Select(p => new MaintenanceAssetRow { AssetId = p.PoleId, CommuneId = p.CommuneId, DataSource = p.DataSource })
                .SingleOrDefaultAsync(ct) ?? throw Missing();
        }
        else
        {
            var commune = await Cabinets().Where(c => c.AssetId == request.AssetId).Select(c => c.CommuneId).SingleOrDefaultAsync(ct) ?? throw Missing();
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM electrical_cabinet WHERE cabinet_id = {request.AssetId} AND commune_id = {commune} FOR UPDATE", ct);
            target = await Cabinets().SingleOrDefaultAsync(c => c.AssetId == request.AssetId, ct) ?? throw Missing();
        }
        if (await Replay() is { } concurrent) return (concurrent, false);
        var now = UtcMicrosecondClock.UtcNow(clock);
        if (performed > now.AddMinutes(5)) throw OptionalJson.Invalid("performed_at");
        if (kind == MaintenanceAssetKind.IotNode && target.DataSource is not (DataSource.CalibrationRig or DataSource.Simulated))
            throw OptionalJson.Invalid("data_source");
        var performer = request.PerformedBy;
        if (!await db.Set<AppUser>().AnyAsync(u => u.UserId == performer &&
            (u.UserId == actor.UserId || u.CommuneAssignments.Any(a => a.CommuneId == target.CommuneId)), ct))
            throw OptionalJson.Invalid("performed_by");

        var idSql = $"SELECT {PrefixedIds.AssetMaintenance.DefaultValueSql} AS \"Value\"";
        var row = new AssetMaintenance
        {
            MaintenanceId = await db.Database.SqlQueryRaw<string>(idSql).SingleAsync(ct), AssetKind = kind,
            CabinetId = kind == MaintenanceAssetKind.Cabinet ? target.AssetId : null,
            NodeId = kind == MaintenanceAssetKind.IotNode ? target.AssetId : null,
            PoleId = kind == MaintenanceAssetKind.Pole ? target.AssetId : null,
            CommuneId = target.CommuneId, DataSource = target.DataSource, PerformedAt = performed,
            PerformedBy = performer, Note = note, ClientOpId = op, CreatedAt = now,
        };
        db.Add(row);
        audit.Record(new(now, AuditActorKind.User, actor.UserId, actor.Role, row.CommuneId,
            AuditEntityType.AssetMaintenance, row.MaintenanceId, AuditAction.Created, null,
            new { row.MaintenanceId, row.AssetKind, asset_id = target.AssetId, row.CommuneId, row.PerformedAt,
                row.PerformedBy, row.Note, row.WorkOrderId, row.DataSource, row.ClientOpId, row.CreatedAt }));
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: AssetMaintenanceConfiguration.ClientOperationIndex })
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (await Replay() is { } winner) return (winner, false);
            throw Conflict();
        }
        return (await GetAsync(row.MaintenanceId, ct), true);
    }

    private static void ValidateTarget(MaintenanceAssetKind? kind, string? assetId)
    {
        if (kind.HasValue && !Enum.IsDefined(kind.Value)) throw OptionalJson.Invalid("asset_kind");
        if (assetId is not null && (kind is null || string.IsNullOrWhiteSpace(assetId) || assetId.Length > 32))
            throw OptionalJson.Invalid("asset_id");
    }

    public async Task<PagedResult<AssetMaintenanceItem>> HistoryAsync(MaintenanceHistoryFilter filter, PageRequest page, CancellationToken ct)
    {
        ValidateTarget(filter.AssetKind, filter.AssetId);
        var communes = CommuneFilter.Narrow(scope.Scope, filter.Communes);
        var from = filter.From is { } f ? UtcNormalization.ToUtc(f) : (DateTime?)null;
        var to = filter.To is { } t ? UtcNormalization.ToUtc(t) : (DateTime?)null;
        if (from > to) throw OptionalJson.Invalid("to");
        var rows = db.Set<AssetMaintenance>().AsNoTracking();
        if (communes is not null) rows = rows.Where(m => communes.Contains(m.CommuneId));
        if (filter.AssetKind is { } kind) rows = rows.Where(m => m.AssetKind == kind);
        if (filter.AssetId is { } id) rows = rows.Where(m => (m.CabinetId ?? m.NodeId ?? m.PoleId) == id);
        if (filter.Sources is { } sources) rows = rows.Where(m => sources.Contains(m.DataSource));
        if (filter.WorkOrderId is { } workOrder) rows = rows.Where(m => m.WorkOrderId == workOrder);
        if (filter.PerformedBy is { } performer) rows = rows.Where(m => m.PerformedBy == performer);
        if (from.HasValue) rows = rows.Where(m => m.PerformedAt >= from);
        if (to.HasValue) rows = rows.Where(m => m.PerformedAt <= to);
        var ordered = filter.Sort switch
        {
            "performed_at" => rows.OrderBy(m => m.PerformedAt).ThenBy(m => m.CreatedAt).ThenBy(m => m.MaintenanceId.Length).ThenBy(m => m.MaintenanceId),
            "-performed_at" => rows.OrderByDescending(m => m.PerformedAt).ThenByDescending(m => m.CreatedAt).ThenByDescending(m => m.MaintenanceId.Length).ThenByDescending(m => m.MaintenanceId),
            "created_at" => rows.OrderBy(m => m.CreatedAt).ThenBy(m => m.MaintenanceId.Length).ThenBy(m => m.MaintenanceId),
            "-created_at" => rows.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.MaintenanceId.Length).ThenByDescending(m => m.MaintenanceId),
            _ => throw OptionalJson.Invalid("sort"),
        };
        return PagedResult<AssetMaintenanceItem>.From(page, await rows.CountAsync(ct),
            await Items(ordered.Skip(page.Skip).Take(page.PageSize)).ToListAsync(ct));
    }

    /// <summary>Adds calendar months to the last visit's local date or the installation date (PostgreSQL clamps month ends).</summary>
    private IQueryable<DueRow> Dates(IQueryable<MaintenanceAssetRow> assets, DateTime? before = null)
    {
        var zone = calendar.TimeZone;
        var last = assets.Select(a => new
        {
            Asset = a,
            // UNION's projected kind is a CLR enum constant (integer in SQL), whereas the stored
            // history kind uses a text converter. Match the typed XOR references, not those two SQL types.
            Last = db.Set<AssetMaintenance>().Where(m => (before == null || m.PerformedAt < before) &&
                ((a.AssetKind == MaintenanceAssetKind.Cabinet && m.CabinetId == a.AssetId) ||
                (a.AssetKind == MaintenanceAssetKind.IotNode && m.NodeId == a.AssetId)))
                .Max(m => (DateTime?)m.PerformedAt),
        });
        return from a in last
               let lastLocalDate = a.Last == null ? (DateOnly?)null
                   : DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(a.Last.Value, zone))
               let baseline = lastLocalDate ?? a.Asset.InstallDate
               select new DueRow
               {
                   Asset = a.Asset, Last = a.Last,
                   Next = baseline == null || a.Asset.MaintenanceIntervalMonths == null ? null
                       : baseline.Value.AddMonths(a.Asset.MaintenanceIntervalMonths.Value),
               };
    }

    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), calendar.Zone()).DateTime);
    private static MaintenanceStatus Status(DateOnly? next, DateOnly today) => next is null ? MaintenanceStatus.Unknown
        : next < today ? MaintenanceStatus.Overdue : next == today ? MaintenanceStatus.Due : MaintenanceStatus.Upcoming;

    public async Task<IReadOnlyDictionary<string, MaintenanceDates>> DatesAsync(MaintenanceAssetKind kind, IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        var today = Today;
        var rows = await Dates(Assets(kind).Where(a => ids.Contains(a.AssetId))).ToListAsync(ct);
        var active = await activeMaintenance.ActiveWorkOrdersAsync(db, rows.Select(r => new MaintenanceTarget(kind, r.Asset.AssetId)).ToArray(), ct);
        return rows.ToDictionary(r => r.Asset.AssetId, r => new MaintenanceDates(r.Last, r.Next, Status(r.Next, today),
            active.GetValueOrDefault(new(kind, r.Asset.AssetId))));
    }

    public async Task<PagedResult<MaintenanceDueItem>> DueAsync(MaintenanceDueFilter filter, PageRequest page, CancellationToken ct)
    {
        RequireManager();
        ValidateTarget(filter.AssetKind, filter.AssetId);
        if (filter.DueFrom > filter.DueTo) throw OptionalJson.Invalid("due_to");
        var communes = CommuneFilter.Narrow(scope.Scope, filter.Communes);
        NightRange.Require(("as_of", filter.AsOf));
        DateTime? end = filter.AsOf is { } day ? calendar.EndOfDayUtc(day) : null;
        var assets = end is { } standing
            ? Assets(filter.AssetKind).Where(a => a.AssetCreatedAt < standing && (a.AssetRetiredAt == null || a.AssetRetiredAt >= standing))
            : Assets(filter.AssetKind, inServiceOnly: true);
        if (communes is not null) assets = assets.Where(a => communes.Contains(a.CommuneId));
        if (filter.AssetId is { } id) assets = assets.Where(a => a.AssetId == id);
        if (filter.CabinetId is { } cabinet) assets = assets.Where(a => a.CabinetId == cabinet);
        if (filter.Sources is { } sources) assets = assets.Where(a => sources.Contains(a.DataSource));
        var rows = Dates(assets, end);
        var statuses = filter.Statuses ?? [MaintenanceStatus.Due, MaintenanceStatus.Overdue];
        if (statuses.Any(s => !Enum.IsDefined(s))) throw OptionalJson.Invalid("status");
        var unknown = statuses.Contains(MaintenanceStatus.Unknown);
        var due = statuses.Contains(MaintenanceStatus.Due);
        var overdue = statuses.Contains(MaintenanceStatus.Overdue);
        var upcoming = statuses.Contains(MaintenanceStatus.Upcoming);
        var today = filter.AsOf ?? Today;
        rows = rows.Where(r => (unknown && r.Next == null) || (due && r.Next == today) || (overdue && r.Next < today) || (upcoming && r.Next > today));
        if (filter.DueFrom is { } from) rows = rows.Where(r => r.Next >= from);
        if (filter.DueTo is { } to) rows = rows.Where(r => r.Next <= to);
        var ordered = filter.Sort switch
        {
            "next_maintenance_due" => rows.OrderBy(r => r.Next == null).ThenBy(r => r.Next),
            "-next_maintenance_due" => rows.OrderBy(r => r.Next == null).ThenByDescending(r => r.Next),
            "last_maintained_at" => rows.OrderBy(r => r.Last == null).ThenBy(r => r.Last),
            "-last_maintained_at" => rows.OrderBy(r => r.Last == null).ThenByDescending(r => r.Last),
            _ => throw OptionalJson.Invalid("sort"),
        };
        var total = await rows.CountAsync(ct);
        var pageRows = await ordered.ThenBy(r => r.Asset.AssetCreatedAt).ThenBy(r => r.Asset.AssetKind)
            .ThenBy(r => r.Asset.AssetId.Length).ThenBy(r => r.Asset.AssetId).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var active = await activeMaintenance.ActiveWorkOrdersAsync(db,
            pageRows.Select(r => new MaintenanceTarget(r.Asset.AssetKind, r.Asset.AssetId)).ToArray(), ct);
        return PagedResult<MaintenanceDueItem>.From(page, total, pageRows.Select(r => new MaintenanceDueItem
        {
            AssetKind = r.Asset.AssetKind, AssetId = r.Asset.AssetId, CabinetId = r.Asset.CabinetId,
            CommuneId = r.Asset.CommuneId, DataSource = r.Asset.DataSource,
            Location = r.Asset.Lat is { } lat && r.Asset.Lng is { } lng ? new AssetLocation { Lat = lat, Lng = lng } : null,
            InstallDate = r.Asset.InstallDate, MaintenanceIntervalMonths = r.Asset.MaintenanceIntervalMonths,
            LastMaintainedAt = r.Last, NextMaintenanceDue = r.Next, MaintenanceStatus = Status(r.Next, today),
            ActiveMaintenanceWorkOrderId = active.GetValueOrDefault(new(r.Asset.AssetKind, r.Asset.AssetId)),
        }).ToArray());
    }

    private sealed class DueRow
    {
        public required MaintenanceAssetRow Asset { get; init; }
        public DateTime? Last { get; init; }
        public DateOnly? Next { get; init; }
    }
}
