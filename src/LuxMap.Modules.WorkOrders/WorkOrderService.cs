using System.Globalization;
using System.Net;
using System.Text.Json;
using LuxMap.Modules.Assets.Crud;
using LuxMap.Modules.Assets.Maintenance;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.Notifications;
using LuxMap.Modules.WorkOrders.Entities;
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
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace LuxMap.Modules.WorkOrders;

public sealed partial class WorkOrderService(LuxMapDbContext db, ICurrentActorAccessor actor,
    IAuditTrail audit, FaultTransitions transitions, ISurveyFindingLookup surveys, PoleRelocation relocation,
    IRepairStatusPublication repairStatus, ILampStatePublication lampStates, WorkOrderFaultEligibility faultEligibility, AssetMaintenanceService maintenance,
    WorkOrderAgendaOptions agendaOptions, FixtureChangePolicy fixturePolicy, IIotInspectionDeviceLookup inspectionDevices)
{
    private string ActorId => actor.UserId ?? throw new LuxMapException("UNAUTHENTICATED", HttpStatusCode.Unauthorized, "Authentication required.");

    private static LuxMapException Error(string code, HttpStatusCode status, params (string Key, object? Value)[] details)
        => new(code, status, code.Replace('_', ' '), details.ToDictionary(x => x.Key, x => x.Value));

    private async Task<WorkOrder> Find(string id, CancellationToken ct)
        => await db.Set<WorkOrder>().FirstOrDefaultAsync(x => x.WorkOrderId == id, ct)
            ?? throw Error("WORK_ORDER_NOT_FOUND", HttpStatusCode.NotFound);

    private IQueryable<AppUser> EligibleUsers(string commune) => WorkOrderAssignees.EligibleUsers(db, commune);

    private Task RequireAssignee(string id, string commune, CancellationToken ct)
        => WorkOrderAssignees.RequireAssignee(db, id, commune, ct);

    public async Task<PagedResult<WorkOrderAssignee>> Assignees(string commune, PageRequest page, CancellationToken ct)
    {
        CommuneFilter.Narrow(db.CurrentCommuneScope, [commune]);
        var query = EligibleUsers(commune);
        var count = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.CreatedAt).ThenBy(x => x.UserId.Length).ThenBy(x => x.UserId)
            .Skip(page.Skip).Take(page.PageSize).Select(x => new WorkOrderAssignee(x.UserId, x.FullName)).ToListAsync(ct);
        return PagedResult<WorkOrderAssignee>.From(page, count, items);
    }

    public async Task<PagedResult<WorkOrderItem>> List(WorkOrderStatus[]? statuses, TaskKind? kind,
        string? assigned, string? segment, string[]? communes, DateOnly? from, DateOnly? to,
        PageRequest page, CancellationToken ct, string? caseId = null, CancellationRequestStatus? cancellation = null,
        WorkOrderSort? sort = null)
    {
        if (from > to) throw OptionalJson.Invalid("scheduled_from");
        var scope = CommuneFilter.Narrow(db.CurrentCommuneScope, communes);
        var query = db.Set<WorkOrder>().AsNoTracking();
        if (scope is not null) query = query.Where(x => scope.Contains(x.CommuneId));
        if (statuses is not null) query = query.Where(x => statuses.Contains(x.WoStatus));
        if (cancellation is not null) query = query.Where(x => x.CancellationRequestStatus == cancellation);
        if (kind is not null) query = query.Where(x => x.TaskKind == kind);
        if (assigned is not null)
        {
            var user = assigned == "me" ? ActorId : assigned;
            query = query.Where(x => x.AssignedTo == user);
        }
        if (segment is not null) query = query.Where(x => x.SegmentId == segment);
        if (caseId is not null) query = query.Where(x => x.WorkOrderId == caseId || x.RootWorkOrderId == caseId);
        if (from is not null) query = query.Where(x => x.ScheduledDate >= from);
        if (to is not null) query = query.Where(x => x.ScheduledDate <= to);
        var total = await query.CountAsync(ct);
        var orders = await WorkOrderSort.Apply(query, sort ?? WorkOrderSort.Default)
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return PagedResult<WorkOrderItem>.From(page, total, await ItemsAsync(db, orders, ct));
    }

    /// <summary>The list shape of <paramref name="orders"/>, in the same order — shared by the listing and the agenda (BE-25).</summary>
    internal static async Task<WorkOrderItem[]> ItemsAsync(LuxMapDbContext db, IReadOnlyList<WorkOrder> orders, CancellationToken ct)
    {
        var ids = orders.Select(x => x.WorkOrderId).ToArray();
        var members = await (from link in db.Set<WorkOrderFault>()
                             join fault in db.Set<Fault>() on link.FaultId equals fault.FaultId
                             where ids.Contains(link.WorkOrderId)
                             orderby fault.CreatedAt, fault.FaultId.Length, fault.FaultId
                             select new { link.WorkOrderId, fault.FaultId, fault.PriorityScore }).ToListAsync(ct);
        var targets = await db.Set<WorkOrderPoleTarget>().AsNoTracking().Where(x => ids.Contains(x.WorkOrderId))
            .OrderBy(x => x.Position).Select(x => new { x.WorkOrderId, x.PoleId }).ToListAsync(ct);
        var assetTargets = await db.Set<WorkOrderAssetTarget>().AsNoTracking().Where(t => ids.Contains(t.WorkOrderId))
            .OrderBy(t => t.Position).ToListAsync(ct);
        var people = await WorkOrderPeople.LoadAsync(db, orders, ct);
        return orders.Select(wo => new WorkOrderItem
        {
            WorkOrderId = wo.WorkOrderId, Title = wo.Title, CommuneId = wo.CommuneId, TaskKind = wo.TaskKind,
            SegmentId = wo.SegmentId, ClusterId = wo.ClusterId, WoStatus = wo.WoStatus, AssignedTo = wo.AssignedTo,
            AssignedToName = people.Name(wo.AssignedTo), CreatedBy = wo.CreatedBy, CreatedByName = people.Name(wo.CreatedBy),
            VerifiedBy = people.VerifiedBy(wo.WorkOrderId), VerifiedByName = people.Name(people.VerifiedBy(wo.WorkOrderId)),
            CreatedAt = wo.CreatedAt, UpdatedAt = wo.UpdatedAt, DueDate = wo.DueDate, ScheduledDate = wo.ScheduledDate,
            CompletedAt = wo.CompletedAt, ClosedAt = wo.ClosedAt,
            CancellationRequestStatus = wo.CancellationRequestStatus, CancellationRequestNote = wo.CancellationRequestNote,
            CancellationRequestedAt = wo.CancellationRequestedAt, CancellationRejectNote = wo.CancellationRejectNote,
            CancellationRejectedAt = wo.CancellationRejectedAt,
            ParentWorkOrderId = wo.ParentWorkOrderId, CaseId = wo.RootWorkOrderId ?? wo.WorkOrderId,
            FaultIds = members.Where(x => x.WorkOrderId == wo.WorkOrderId).Select(x => x.FaultId).ToArray(),
            PoleIds = targets.Where(x => x.WorkOrderId == wo.WorkOrderId).Select(x => x.PoleId).ToArray(),
            AssetTargets = assetTargets.Where(t => t.WorkOrderId == wo.WorkOrderId).Select(Target).ToArray(),
            PriorityScore = members.Where(x => x.WorkOrderId == wo.WorkOrderId).Select(x => x.PriorityScore).DefaultIfEmpty().Max(),
        }).ToArray();
    }

    public async Task<WorkOrderDetail> Detail(string id, CancellationToken ct)
    {
        var wo = await Find(id, ct);
        var members = await (from link in db.Set<WorkOrderFault>()
                             join fault in db.Set<Fault>() on link.FaultId equals fault.FaultId
                             join pole in db.Set<Pole>() on fault.PoleId equals pole.PoleId into poles
                             from pole in poles.DefaultIfEmpty()
                             where link.WorkOrderId == id
                             orderby fault.CreatedAt, fault.FaultId.Length, fault.FaultId
                             select new { Fault = fault, link.InspectionOutcome,
                                 // Geom test: backstop only — a pole without a position cannot carry a fault (POLE-GEOM-NULL G-4).
                                 Lat = fault.Lat ?? (pole == null || pole.Geom == null ? 0 : pole.Geom.Y),
                                 Lng = fault.Lng ?? (pole == null || pole.Geom == null ? 0 : pole.Geom.X) }).ToListAsync(ct);
        var targets = await db.Set<WorkOrderPoleTarget>().AsNoTracking().Where(x => x.WorkOrderId == id)
            .OrderBy(x => x.Position).ToListAsync(ct);
        var assetTargets = await db.Set<WorkOrderAssetTarget>().AsNoTracking().Where(t => t.WorkOrderId == id).OrderBy(t => t.Position).ToListAsync(ct);
        var logs = await db.Set<AssetMaintenance>().AsNoTracking().Where(m => m.WorkOrderId == id).ToListAsync(ct);
        var people = await WorkOrderPeople.LoadAsync(db, [wo], ct);
        var lastReturnedAt = await db.Set<AuditEvent>().AsNoTracking()
            .Where(x => x.CommuneId == wo.CommuneId && x.EntityType == AuditEntityType.WorkOrder
                && x.EntityId == id && x.Action == AuditAction.Returned)
            .OrderByDescending(x => x.AuditId).Select(x => (DateTime?)x.OccurredAt).FirstOrDefaultAsync(ct);
        return new WorkOrderDetail
        {
            WorkOrderId = id, Title = wo.Title, CommuneId = wo.CommuneId, TaskKind = wo.TaskKind,
            SegmentId = wo.SegmentId, ClusterId = wo.ClusterId, WoStatus = wo.WoStatus, AssignedTo = wo.AssignedTo,
            AssignedToName = people.Name(wo.AssignedTo), CreatedBy = wo.CreatedBy, CreatedByName = people.Name(wo.CreatedBy),
            VerifiedBy = people.VerifiedBy(id), VerifiedByName = people.Name(people.VerifiedBy(id)),
            CreatedAt = wo.CreatedAt, UpdatedAt = wo.UpdatedAt, DueDate = wo.DueDate, ScheduledDate = wo.ScheduledDate,
            CancellationRequestStatus = wo.CancellationRequestStatus, CancellationRequestNote = wo.CancellationRequestNote,
            CancellationRequestedAt = wo.CancellationRequestedAt, CancellationRejectNote = wo.CancellationRejectNote,
            CancellationRejectedAt = wo.CancellationRejectedAt,
            ParentWorkOrderId = wo.ParentWorkOrderId, CaseId = wo.RootWorkOrderId ?? wo.WorkOrderId,
            SegmentIds = await db.Set<WorkOrderSegment>().Where(x => x.WorkOrderId == id).OrderBy(x => x.Position).Select(x => x.SegmentId).ToArrayAsync(ct),
            FaultIds = members.Select(x => x.Fault.FaultId).ToArray(),
            PoleIds = targets.Select(x => x.PoleId).ToArray(),
            AssetTargets = assetTargets.Select(Target).ToArray(),
            MaintenanceIds = assetTargets.SelectMany(t => logs.Where(m => m.AssetKind == t.AssetKind && (m.CabinetId ?? m.NodeId) == (t.CabinetId ?? t.NodeId)).Select(m => m.MaintenanceId)).ToArray(),
            PoleLocations = Reported(targets),
            PoleLampReports = LampOnly(targets),
            LampStatePoleIds = targets.Select(x => x.PoleId).ToArray(),
            GpsOptionalPoleIds = targets.Where(x => !x.WasUnlocated).Select(x => x.PoleId).ToArray(),
            Attachments = await WorkOrderAttachmentService.ItemsAsync(db, id, ct),
            FixtureChanges = await FixtureReportsAsync(id, ct),
            PriorityScore = members.Select(x => x.Fault.PriorityScore).DefaultIfEmpty().Max(),
            Note = wo.Note, ReviewNote = wo.ReviewNote, LastReturnedAt = lastReturnedAt, ReportNote = wo.ReportNote,
            MaterialsNote = wo.MaterialsNote, MaterialsUsed = wo.MaterialsUsed,
            AssignedAt = wo.AssignedAt, StartedAt = wo.StartedAt, CompletedAt = wo.CompletedAt, ClosedAt = wo.ClosedAt,
            AssigneeEligible = wo.AssignedTo is null ? null : await EligibleUsers(wo.CommuneId).AnyAsync(x => x.UserId == wo.AssignedTo, ct),
            AllowedActions = WorkOrderRules.AllowedActions(wo.WoStatus, actor.Role, wo.AssignedTo == actor.UserId, wo.TaskKind, wo.CancellationRequestStatus),
            InspectionReports = (await db.Set<IotInspectionReport>().AsNoTracking().Where(r => r.WorkOrderId == id).OrderBy(r => r.ReportedAt).ThenBy(r => r.ReportId).ToListAsync(ct)).Select(IotInspectionReportService.Item).ToArray(),
            Faults = members.Select(x => new WorkOrderFaultDetail(x.Fault.FaultId, x.Fault.PoleId, x.Fault.SegmentId,
                new(x.Lat, x.Lng), x.Fault.FaultType, x.Fault.FaultStatus, x.Fault.Severity, x.InspectionOutcome,
                x.Fault.OriginNodeId, x.Fault.FeederId, x.Fault.CabinetId, x.Fault.IotAnomalyCode, x.Fault.RecoveredAt)).ToArray(),
        };
    }

    public async Task<BatchCreateWorkOrdersResponse> CreateBatch(BatchCreateWorkOrdersRequest request, CancellationToken ct)
    {
        var items = request.Items;
        if (items is null || items.Length is < 1 or > 50) throw OptionalJson.Invalid("items");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Items over the per-order cap are rejected by CreateCore with their index; never lock their ids.
        var faultIds = items.Where(x => x?.FaultIds is not null and { Length: <= 200 }).SelectMany(x => x.FaultIds!)
            .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        await FaultLocks.LockAsync(db, faultIds, ct);
        await PrelockMaintenanceBatchAsync(items, ct);
        // Lock visible roads only, in one order for the whole batch. CreateCore still validates each item and reports its index.
        var surveyRoadIds = items.Where(x => x?.TaskKind == TaskKind.Survey && x.ScheduledDate is not null && x.SegmentIds is { Length: <= 200 })
            .SelectMany(x => x.SegmentIds!).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
        if (surveyRoadIds.Length > 0)
        {
            var visibleRoadIds = await db.Set<RoadSegment>().Where(x => surveyRoadIds.Contains(x.SegmentId))
                .Select(x => x.SegmentId).ToArrayAsync(ct);
            await SurveySlots.LockAsync(db, visibleRoadIds, ct);
        }
        var created = new List<WorkOrderDetail>(items.Length);
        for (var index = 0; index < items.Length; index++)
        {
            try
            {
                var item = items[index] ?? throw OptionalJson.Invalid("items");
                created.Add(await CreateCore(item, ct));
            }
            catch (LuxMapException error)
            {
                // Save may already have rolled back before resolving a database conflict.
                if (db.Database.CurrentTransaction == transaction) await transaction.RollbackAsync(ct);
                var details = error.Details.ToDictionary(x => x.Key, x => x.Value);
                details["index"] = index;
                if (error.Code == "SURVEY_ALREADY_SCHEDULED" && details["work_order_id"] is string holder)
                {
                    var conflictingIndex = created.FindIndex(x => x.WorkOrderId == holder);
                    if (conflictingIndex >= 0)
                    {
                        details["work_order_id"] = null;
                        details["conflicting_index"] = conflictingIndex;
                    }
                }
                throw new LuxMapException(error.Code, error.StatusCode, error.Message, details);
            }
        }
        await transaction.CommitAsync(ct);
        return new(created.Count, created.ToArray());
    }

    public async Task<WorkOrderDetail> Create(CreateWorkOrderRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await CreateCore(request, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<WorkOrderDetail> CreateCore(CreateWorkOrderRequest request, CancellationToken ct)
    {
        if (new[] { request.WorkOrderId, request.WoStatus, request.ClusterId, request.PriorityScore }.Any(OptionalJson.Present))
            throw Error("SERVER_OWNED_FIELD", HttpStatusCode.BadRequest);
        var title = ValidTitle(request.Title);
        Schedule(request.ScheduledDate, request.DueDate);
        var kind = request.TaskKind ?? throw OptionalJson.Invalid("task_kind");
        if (!Enum.IsDefined(kind)) throw OptionalJson.Invalid("task_kind");
        if (kind == TaskKind.Maintenance) return await CreateMaintenanceCore(request, title, ct);
        if (OptionalJson.Present(request.AssetTargets)) throw OptionalJson.Invalid("asset_targets");
        if (kind == TaskKind.PoleGpsUpdate) return await CreatePoleGpsCore(request, title, ct);
        if (request.PoleIds is not null) throw OptionalJson.Invalid("pole_ids");
        if (kind == TaskKind.Survey) return await CreateSurveyCore(request, title, ct);
        if (OptionalJson.Present(request.CommuneId)) throw Error("SERVER_OWNED_FIELD", HttpStatusCode.BadRequest);
        if (request.SegmentIds is not null) throw OptionalJson.Invalid("segment_ids");
        var ids = request.FaultIds ?? [];
        if (ids.Length > 200 || ids.Distinct().Count() != ids.Length || ids.Any(string.IsNullOrWhiteSpace)
            || (ids.Length > 0 && request.SegmentId is not null)
            || (ids.Length == 0 && (kind != TaskKind.Inspection || string.IsNullOrWhiteSpace(request.SegmentId))))
            throw OptionalJson.Invalid("fault_ids / segment_id");
        var faults = await db.Set<Fault>().Where(x => ids.Contains(x.FaultId))
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.FaultId.Length).ThenBy(x => x.FaultId).ToListAsync(ct);
        var missing = ids.Except(faults.Select(x => x.FaultId)).ToArray();
        if (missing.Length != 0) throw Error("FAULT_NOT_FOUND", HttpStatusCode.NotFound, ("fault_ids", missing));
        var road = faults.Count > 0 ? (RoadSegment?)null
            : await db.Set<RoadSegment>().FirstOrDefaultAsync(x => x.SegmentId == request.SegmentId, ct)
                ?? throw Error("ASSET_NOT_FOUND", HttpStatusCode.NotFound);
        return await InsertCore(new(kind, title, faults, road, request.AssignedTo, request.DueDate, request.ScheduledDate,
            request.Note, Materials(request.MaterialsNote), null), ct);
    }

    // SELF-SIGNED BE-15 P2a: uses the existing commune_id as the explicit anchor.
    private async Task<WorkOrderDetail> CreateSurveyCore(CreateWorkOrderRequest request, string title, CancellationToken ct)
    {
        var ids = request.SegmentIds ?? [];
        var commune = OptionalJson.Text(request.CommuneId, "commune_id", false);
        if (string.IsNullOrWhiteSpace(commune) || ids.Length is 0 or > 200 || ids.Any(string.IsNullOrWhiteSpace)
            || ids.Distinct().Count() != ids.Length || request.SegmentId is not null || request.FaultIds is { Length: > 0 })
            throw OptionalJson.Invalid("segment_ids / commune_id / fault_ids");
        if (!db.CurrentCommuneScope.Allows(commune)
            || !await db.Set<AdministrativeUnit>().AnyAsync(x => x.CommuneId == commune, ct)
            || await db.Set<RoadSegment>().CountAsync(x => ids.Contains(x.SegmentId), ct) != ids.Length)
            throw Error("ASSET_NOT_FOUND", HttpStatusCode.NotFound);
        if (request.AssignedTo is not null)
        {
            await RequireAssignee(request.AssignedTo, commune, ct);
            await RequireSurveyAssignee(request.AssignedTo, ids, ct);
        }
        if (request.ScheduledDate is { } date) await RequireFreeSurveySlot(ids, date, null, ct);
        var wo = await StageSurvey(db, audit, commune, ids, title, request.AssignedTo, request.DueDate,
            request.ScheduledDate, request.Note, Materials(request.MaterialsNote), ActorId, actor.Role,
            UtcMicrosecondClock.UtcNow(), ct);
        await db.SaveChangesAsync(ct);
        return await Detail(wo.WorkOrderId, ct);
    }

    /// <summary>
    /// WO-POLE-GPS PG-2/PG-3: chosen poles of one road, to label and locate. The commune is the road's, as for an inspection by segment;
    /// every pole must stand on that road, in that commune, and in no other open pole_gps_update order.
    /// </summary>
    private async Task<WorkOrderDetail> CreatePoleGpsCore(CreateWorkOrderRequest request, string title, CancellationToken ct)
    {
        if (OptionalJson.Present(request.CommuneId)) throw Error("SERVER_OWNED_FIELD", HttpStatusCode.BadRequest);
        if (request.SegmentIds is not null) throw OptionalJson.Invalid("segment_ids");
        if (request.FaultIds is { Length: > 0 }) throw OptionalJson.Invalid("fault_ids");
        var ids = request.PoleIds ?? [];
        if (string.IsNullOrWhiteSpace(request.SegmentId)) throw OptionalJson.Invalid("segment_id");
        if (ids.Length is 0 or > WorkOrderRules.MaxPoleTargets || ids.Any(string.IsNullOrWhiteSpace)
            || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            throw OptionalJson.Invalid("pole_ids");
        var road = await db.Set<RoadSegment>().AsNoTracking().FirstOrDefaultAsync(x => x.SegmentId == request.SegmentId, ct)
            ?? throw Error("ASSET_NOT_FOUND", HttpStatusCode.NotFound, ("segment_id", request.SegmentId));
        var poles = await db.Set<Pole>().AsNoTracking().Where(x => ids.Contains(x.PoleId))
            .Select(x => new { x.PoleId, x.SegmentId, x.CommuneId, Unlocated = x.Geom == null }).ToListAsync(ct);
        var missing = ids.Except(poles.Select(x => x.PoleId)).ToArray();
        if (missing.Length != 0) throw Error("ASSET_NOT_FOUND", HttpStatusCode.NotFound, ("pole_ids", missing));
        var elsewhere = ids.Where(x => poles.Single(p => p.PoleId == x).SegmentId != road.SegmentId).ToArray();
        if (elsewhere.Length != 0) throw Error("VALIDATION_FAILED", HttpStatusCode.BadRequest,
            ("field", "pole_ids"), ("segment_id", road.SegmentId), ("pole_ids_not_on_segment", elsewhere));
        if (poles.Any(x => x.CommuneId != road.CommuneId)) throw Error("CROSS_COMMUNE_REFERENCE", HttpStatusCode.Conflict);
        var busy = await db.Set<WorkOrderPoleTarget>().AsNoTracking()
            .FirstOrDefaultAsync(x => ids.Contains(x.PoleId) && x.ReleasedAt == null, ct);
        if (busy is not null) throw PoleConflict(busy);
        if (request.AssignedTo is not null) await RequireAssignee(request.AssignedTo, road.CommuneId, ct);

        var now = UtcMicrosecondClock.UtcNow();
        // SQL is constructed exclusively from the server's immutable prefixed-ID specification.
        var idSql = $"SELECT {PrefixedIds.WorkOrder.DefaultValueSql} AS \"Value\"";
        var id = await db.Database.SqlQueryRaw<string>(idSql).SingleAsync(ct);
        var wo = new WorkOrder
        {
            WorkOrderId = id, CommuneId = road.CommuneId, TaskKind = TaskKind.PoleGpsUpdate, Title = title, SegmentId = road.SegmentId,
            CreatedBy = ActorId, AssignedTo = request.AssignedTo, AssignedAt = request.AssignedTo is null ? null : now,
            WoStatus = request.AssignedTo is null ? WorkOrderStatus.Open : WorkOrderStatus.Assigned,
            DueDate = request.DueDate, ScheduledDate = request.ScheduledDate, Note = request.Note,
            MaterialsNote = Materials(request.MaterialsNote), CreatedAt = now, UpdatedAt = now,
        };
        db.Add(wo);
        for (var position = 0; position < ids.Length; position++)
            db.Add(new WorkOrderPoleTarget
            {
                WorkOrderId = id, Position = position, PoleId = ids[position], CommuneId = road.CommuneId,
                WasUnlocated = poles.Single(x => x.PoleId == ids[position]).Unlocated,
            });
        Record(wo, AuditAction.Created, null, new { work_order = Snapshot(wo), pole_ids = ids }, now, request.Note);
        Notify(WorkOrderNotices.Assigned(wo), [wo.AssignedTo], now);
        await Save(id, [], ct, ids);
        return await Detail(id, ct);
    }

    // Both the request and recurring job stage the SAME write; the caller saves with its occurrence, if any.
    internal static async Task<WorkOrder> StageSurvey(LuxMapDbContext db, IAuditTrail audit, string commune,
        string[] ids, string title, string? assigned, DateOnly? due, DateOnly? scheduled, string? note,
        string? materials, string creator, UserRole? actorRole, DateTime now, CancellationToken ct)
    {
        var idSql = $"SELECT {PrefixedIds.WorkOrder.DefaultValueSql} AS \"Value\"";
        var id = await db.Database.SqlQueryRaw<string>(idSql).SingleAsync(ct);
        var wo = new WorkOrder { WorkOrderId = id, CommuneId = commune, TaskKind = TaskKind.Survey,
            Title = title, CreatedBy = creator, AssignedTo = assigned,
            AssignedAt = assigned is null ? null : now,
            WoStatus = assigned is null ? WorkOrderStatus.Open : WorkOrderStatus.Assigned,
            DueDate = due, ScheduledDate = scheduled, Note = note,
            MaterialsNote = materials, CreatedAt = now, UpdatedAt = now };
        db.Add(wo);
        for (var position = 0; position < ids.Length; position++)
            db.Add(new WorkOrderSegment { WorkOrderId = id, CommuneId = commune, Position = position, SegmentId = ids[position] });
        audit.Record(new(now, actorRole is null ? AuditActorKind.System : AuditActorKind.User,
            actorRole is null ? null : creator, actorRole, commune, AuditEntityType.WorkOrder, id,
            AuditAction.Created, null, new { work_order = Snapshot(wo, []), segment_ids = ids }));
        Notifier.Stage(db, WorkOrderNotices.Assigned(wo), [assigned], actorRole is null ? null : creator, now);
        return wo;
    }

    /// <summary>SURVEY-SLOT. Must run inside a transaction: the lock is what stops two requests both finding the date free.</summary>
    private async Task RequireFreeSurveySlot(string[] segmentIds, DateOnly date, string? exceptWorkOrderId, CancellationToken ct)
    {
        await SurveySlots.LockAsync(db, segmentIds, ct);
        if (await SurveySlots.FindAsync(db, segmentIds, date, exceptWorkOrderId, ct) is { } taken)
        {
            // The slot is global, but the holder may be anchored outside the caller's visible communes.
            var visible = await db.Set<WorkOrder>().AnyAsync(w => w.WorkOrderId == taken.WorkOrderId, ct);
            throw Error("SURVEY_ALREADY_SCHEDULED", HttpStatusCode.Conflict, ("segment_id", taken.SegmentId),
                ("work_order_id", visible ? taken.WorkOrderId : null), ("scheduled_date", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>A moved survey needs its new date free. Returns the transaction opened to hold the lock, if the caller had none.</summary>
    private async Task<IDbContextTransaction?> GuardSurveyMove(WorkOrder wo, DateOnly? next, CancellationToken ct)
    {
        if (wo.TaskKind != TaskKind.Survey || next is not { } date || next == wo.ScheduledDate) return null;
        var opened = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var segments = await db.Set<WorkOrderSegment>()
                .Where(x => x.WorkOrderId == wo.WorkOrderId).Select(x => x.SegmentId).ToArrayAsync(ct);
            await RequireFreeSurveySlot(segments, date, wo.WorkOrderId, ct);
            return opened;
        }
        catch
        {
            if (opened is not null) await opened.DisposeAsync();
            throw;
        }
    }

    private Task RequireSurveyAssignee(string assigned, string[] ids, CancellationToken ct)
        => WorkOrderAssignees.RequireSurveyAssignee(db, assigned, ids, ct);

    /// <summary>
    /// Creates the next step of a chain from a verified work order (drift FR-2). The server carries the
    /// target over — the faults the inspection found present, or the open faults on the poles an accepted
    /// survey found out / dim (WSC-2) — so the Manager only picks who and when.
    /// </summary>
    public async Task<WorkOrderDetail> FollowUp(string id, FollowUpWorkOrderRequest request, CancellationToken ct)
    {
        if (OptionalJson.Present(request.AssetTargets)) throw OptionalJson.Invalid("asset_targets");
        var kind = request.TaskKind ?? throw OptionalJson.Invalid("task_kind");
        Schedule(request.ScheduledDate, request.DueDate);
        var parent = await Find(id, ct);
        RequireAction(parent, "follow_up");
        if (!WorkOrderRules.FollowUpKinds(parent.TaskKind).Contains(kind))
            throw Error("INVALID_STATE_TRANSITION", HttpStatusCode.Conflict, ("work_order_id", id),
                ("task_kind", parent.TaskKind), ("allowed_follow_up_kinds", WorkOrderRules.FollowUpKinds(parent.TaskKind)));
        Func<Fault, bool>? keep = null;
        List<string> present;
        if (parent.TaskKind == TaskKind.Survey)
        {
            var findings = (await surveys.FindingsAsync(id, parent.CommuneId, ct))
                .Select(x => (x.PoleId, x.FaultType, x.DataSource)).ToHashSet();
            var poles = findings.Select(x => x.PoleId).Distinct().ToArray();
            var open = FaultStatusSets.Open.ToArray();
            // WSC-2…WSC-4: open, in the survey's anchor commune, not held by a running order, and matching the pole's
            // latest accepted result by data source and EFFECTIVE type — a fault opened before the survey included.
            // A QR fault matching the finding is carried to repair too: the survey stands in for its inspection (WSR-5).
            keep = fault => fault.CommuneId == parent.CommuneId && FaultStatusSets.IsOpen(fault.FaultStatus)
                && findings.Contains((fault.PoleId!, fault.OverrideFaultType ?? fault.FaultType, fault.DataSource));
            var candidates = await db.Set<Fault>().AsNoTracking()
                .Where(x => x.CommuneId == parent.CommuneId && poles.Contains(x.PoleId!) && open.Contains(x.FaultStatus)
                    && !db.Set<WorkOrderFault>().Any(link => link.FaultId == x.FaultId && link.ReleasedAt == null))
                .ToListAsync(ct);
            present = candidates.Where(keep).Select(x => x.FaultId).ToList();
        }
        else present = await db.Set<WorkOrderFault>()
            .Where(x => x.WorkOrderId == id && x.InspectionOutcome == InspectionOutcome.FaultPresent
                && !faultEligibility.MeasurementFaultIds(id).Contains(x.FaultId))
            .Select(x => x.FaultId).ToListAsync(ct);
        if (present.Count == 0) throw Error("NOTHING_TO_FOLLOW_UP", HttpStatusCode.Conflict, ("work_order_id", id));
        var ids = request.FaultIds ?? present.ToArray();
        if (ids.Length == 0 || ids.Distinct().Count() != ids.Length || ids.Except(present).Any())
            throw Error("VALIDATION_FAILED", HttpStatusCode.BadRequest, ("field", "fault_ids"),
                ("carried_fault_ids", present.OrderBy(x => x.Length).ThenBy(x => x, StringComparer.Ordinal).ToArray()));
        var faults = await db.Set<Fault>().AsNoTracking().Where(x => ids.Contains(x.FaultId))
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.FaultId.Length).ThenBy(x => x.FaultId).ToListAsync(ct);
        var title = request.Title is null ? parent.Title : ValidTitle(request.Title);
        return await Insert(new(kind, title, faults, null, request.AssignedTo, request.DueDate, request.ScheduledDate,
            request.Note, Materials(request.MaterialsNote), parent, keep), ct);
    }

    /// <param name="Keep">
    /// Set for a survey follow-up: after the fault locks, a fault that no longer qualifies or was taken by
    /// another order meanwhile is dropped rather than failing the whole request (WSC-3).
    /// </param>
    private sealed record NewWorkOrder(TaskKind Kind, string Title, List<Fault> Faults, RoadSegment? Road,
        string? AssignedTo, DateOnly? DueDate, DateOnly? ScheduledDate, string? Note, string? MaterialsNote, WorkOrder? Parent,
        Func<Fault, bool>? Keep = null);

    private async Task<WorkOrderDetail> Insert(NewWorkOrder order, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await InsertCore(order, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<WorkOrderDetail> InsertCore(NewWorkOrder order, CancellationToken ct)
    {
        var ids = order.Faults.Select(x => x.FaultId).ToArray();
        // Lock, then RE-READ: the statuses checked below must be the ones a concurrent fault review
        // (BE-19) cannot change before this work order commits (FaultLocks).
        await FaultLocks.LockAsync(db, ids, ct);
        var faults = await db.Set<Fault>().AsNoTracking().Where(x => ids.Contains(x.FaultId))
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.FaultId.Length).ThenBy(x => x.FaultId).ToListAsync(ct);
        var surveyRepair = order.Kind == TaskKind.Repair && order.Parent?.TaskKind == TaskKind.Survey;
        // A survey's own finding stands in for the inspection a QR fault needs (WSR-5).
        var awaitingInspection = order.Kind == TaskKind.Repair && !surveyRepair
            ? await faultEligibility.AwaitingInspection().Where(faultId => ids.Contains(faultId)).ToArrayAsync(ct)
            : [];
        if (order.Keep is { } keep)
        {
            var busy = await db.Set<WorkOrderFault>().Where(x => ids.Contains(x.FaultId) && x.ReleasedAt == null)
                .Select(x => x.FaultId).ToListAsync(ct);
            faults = faults.Where(x => keep(x) && !busy.Contains(x.FaultId)).ToList();
            if (faults.Count == 0) throw Error("NOTHING_TO_FOLLOW_UP", HttpStatusCode.Conflict, ("work_order_id", order.Parent!.WorkOrderId));
            ids = faults.Select(x => x.FaultId).ToArray();
        }
        string commune;
        string? segment;
        if (faults.Count > 0)
        {
            if (faults.Select(x => x.CommuneId).Distinct().Count() != 1)
                throw Error("CROSS_COMMUNE_REFERENCE", HttpStatusCode.Conflict);
            commune = faults[0].CommuneId;
            segment = faults.Where(x => x.SegmentId is not null).OrderByDescending(x => x.PriorityScore)
                .ThenBy(x => x.CreatedAt).ThenBy(x => x.FaultId.Length).ThenBy(x => x.FaultId).FirstOrDefault()?.SegmentId;
            if (awaitingInspection.Length > 0)
                throw Error("INSPECTION_REQUIRED", HttpStatusCode.Conflict, ("fault_ids", awaitingInspection));
            var invalid = faults.Where(x => !WorkOrderRules.Eligible(order.Kind, x.FaultStatus)
                && !(surveyRepair && x.FaultStatus == FaultStatus.Detected)).ToArray();
            if (invalid.Length > 0) throw Error("FAULT_STATUS_NOT_ELIGIBLE", HttpStatusCode.Conflict,
                ("task_kind", order.Kind), ("accepted_statuses", FaultStatusSets.Open.Where(x => WorkOrderRules.Eligible(order.Kind, x)).ToArray()),
                ("faults", invalid.Select(x => new { x.FaultId, x.FaultStatus }).ToArray()));
            var conflict = await db.Set<WorkOrderFault>().FirstOrDefaultAsync(x => ids.Contains(x.FaultId) && x.ReleasedAt == null, ct);
            if (conflict is not null) throw LinkConflict(conflict);
        }
        else
        {
            commune = order.Road!.CommuneId;
            segment = order.Road.SegmentId;
        }
        if (order.AssignedTo is not null) await RequireAssignee(order.AssignedTo, commune, ct);
        var now = UtcMicrosecondClock.UtcNow();
        var clusters = faults.Select(x => x.ClusterId).Where(x => x is not null).Distinct().ToArray();
        // SQL is constructed exclusively from the server's immutable prefixed-ID specification.
        var idSql = $"SELECT {PrefixedIds.WorkOrder.DefaultValueSql} AS \"Value\"";
        var id = await db.Database.SqlQueryRaw<string>(idSql).SingleAsync(ct);
        var wo = new WorkOrder
        {
            WorkOrderId = id, CommuneId = commune, TaskKind = order.Kind, Title = order.Title, SegmentId = segment,
            ClusterId = clusters.Length == 1 ? clusters[0] : null, CreatedBy = ActorId,
            AssignedTo = order.AssignedTo, AssignedAt = order.AssignedTo is null ? null : now,
            WoStatus = order.AssignedTo is null ? WorkOrderStatus.Open : WorkOrderStatus.Assigned,
            DueDate = order.DueDate, ScheduledDate = order.ScheduledDate, Note = order.Note,
            MaterialsNote = order.MaterialsNote, CreatedAt = now, UpdatedAt = now,
            ParentWorkOrderId = order.Parent?.WorkOrderId,
            RootWorkOrderId = order.Parent is null ? null : order.Parent.RootWorkOrderId ?? order.Parent.WorkOrderId,
        };
        db.Add(wo);
        foreach (var fault in faults) db.Add(new WorkOrderFault
        {
            WorkOrderId = id, FaultId = fault.FaultId, CommuneId = commune, LinkedAt = now,
        });
        var confirmed = new List<FaultChange>();
        if (surveyRepair)
        {
            // Creating the repair is the Manager's confirmation of these accepted findings.
            var detected = await db.Set<Fault>().Where(x => ids.Contains(x.FaultId) && x.FaultStatus == FaultStatus.Detected)
                .ToListAsync(ct);
            foreach (var fault in detected)
            {
                transitions.Apply(fault, FaultStatus.Confirmed, now, ActorId);
                confirmed.Add(new(fault.FaultId, FaultStatus.Detected, FaultStatus.Confirmed));
            }
        }
        Record(wo, AuditAction.Created, null, Snapshot(wo, ids, changes: surveyRepair ? confirmed.ToArray() : null), now, order.Note);
        Notify(WorkOrderNotices.Assigned(wo), [wo.AssignedTo], now);
        await Save(id, ids, ct);
        return await Detail(id, ct);
    }

    public async Task<WorkOrderDetail> Patch(string id, PatchWorkOrderRequest request, CancellationToken ct)
    {
        if (OptionalJson.Present(request.CommuneId)) throw Error("SERVER_OWNED_FIELD", HttpStatusCode.BadRequest);
        if (new[] { request.WoStatus, request.AssignedTo, request.FaultIds, request.TaskKind, request.SegmentId, request.SegmentIds, request.PoleIds, request.AssetTargets }.Any(OptionalJson.Present))
            throw Error("VALIDATION_FAILED", HttpStatusCode.BadRequest, ("endpoint", "Use /assignee or a status action; targets and task_kind are immutable."));
        if (!new[] { request.Title, request.DueDate, request.ScheduledDate, request.MaterialsNote }.Any(OptionalJson.Present)) throw OptionalJson.Invalid("body");
        var title = OptionalJson.Present(request.Title) ? ValidTitle(OptionalJson.Text(request.Title, "title", false)) : null;
        var due = OptionalJson.Date(request.DueDate, "due_date");
        var scheduled = OptionalJson.Date(request.ScheduledDate, "scheduled_date");
        var materials = Materials(OptionalJson.Text(request.MaterialsNote, "materials_note"));
        var wo = await Find(id, ct);
        RequireAction(wo, "edit");
        var before = Snapshot(wo);
        var nextDue = OptionalJson.Present(request.DueDate) ? due : wo.DueDate;
        var nextScheduled = OptionalJson.Present(request.ScheduledDate) ? scheduled : wo.ScheduledDate;
        var nextMaterials = OptionalJson.Present(request.MaterialsNote) ? materials : wo.MaterialsNote;
        Schedule(nextScheduled, nextDue);
        if ((title ?? wo.Title) == wo.Title && nextDue == wo.DueDate && nextScheduled == wo.ScheduledDate
            && nextMaterials == wo.MaterialsNote) return await Detail(id, ct);
        await using var transaction = await GuardSurveyMove(wo, nextScheduled, ct);
        var rescheduled = nextDue != wo.DueDate || nextScheduled != wo.ScheduledDate;
        if (rescheduled) ResetCancellation(wo);
        wo.Title = title ?? wo.Title;
        wo.DueDate = nextDue;
        wo.ScheduledDate = nextScheduled;
        wo.MaterialsNote = nextMaterials;
        var now = UtcMicrosecondClock.UtcNow();
        wo.UpdatedAt = now;
        Record(wo, AuditAction.DetailsChanged, before, Snapshot(wo), now);
        if (rescheduled) Notify(WorkOrderNotices.Rescheduled(wo), [wo.AssignedTo], now);
        await Save(id, [], ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await Detail(id, ct);
    }

    public async Task<WorkOrderDetail> Assign(string id, AssignWorkOrderRequest request, CancellationToken ct)
    {
        if (!OptionalJson.Present(request.AssignedTo)) throw OptionalJson.Invalid("assigned_to");
        var assigned = OptionalJson.Text(request.AssignedTo, "assigned_to");
        var due = OptionalJson.Date(request.DueDate, "due_date");
        var scheduled = OptionalJson.Date(request.ScheduledDate, "scheduled_date");
        var withDates = OptionalJson.Present(request.DueDate) || OptionalJson.Present(request.ScheduledDate);
        // Dates ride with a person: taking the order off everyone has nothing to schedule (drift CR-7).
        if (withDates && assigned is null) throw OptionalJson.Invalid(OptionalJson.Present(request.DueDate) ? "due_date" : "scheduled_date");
        var wo = await Find(id, ct);
        RequireAction(wo, assigned is null ? "unassign" : "assign");
        if (assigned is not null)
        {
            await RequireAssignee(assigned, wo.CommuneId, ct);
            if (wo.TaskKind == TaskKind.Survey)
            {
                var segments = await db.Set<WorkOrderSegment>().Where(x => x.WorkOrderId == id).Select(x => x.SegmentId).ToArrayAsync(ct);
                await RequireSurveyAssignee(assigned, segments, ct);
            }
        }
        if (wo.AssignedTo == assigned)
            return withDates
                ? await Patch(id, new PatchWorkOrderRequest { DueDate = request.DueDate, ScheduledDate = request.ScheduledDate }, ct)
                : await Detail(id, ct);
        var nextDue = OptionalJson.Present(request.DueDate) ? due : wo.DueDate;
        var nextScheduled = OptionalJson.Present(request.ScheduledDate) ? scheduled : wo.ScheduledDate;
        Schedule(nextScheduled, nextDue);
        await using var transaction = await GuardSurveyMove(wo, nextScheduled, ct);
        var before = Snapshot(wo);
        var action = assigned is null ? AuditAction.Unassigned : wo.AssignedTo is null ? AuditAction.Assigned : AuditAction.Reassigned;
        var now = UtcMicrosecondClock.UtcNow();
        ResetCancellation(wo);
        var previous = wo.AssignedTo;
        wo.AssignedTo = assigned;
        wo.AssignedAt = assigned is null ? null : now;
        wo.WoStatus = assigned is null ? WorkOrderStatus.Open : WorkOrderStatus.Assigned;
        wo.StartedAt = null;
        wo.DueDate = nextDue;
        wo.ScheduledDate = nextScheduled;
        wo.UpdatedAt = now;
        Record(wo, action, before, Snapshot(wo), now);
        Notify(WorkOrderNotices.Assigned(wo), [assigned], now);
        Notify(WorkOrderNotices.Unassigned(wo), [previous], now);
        await Save(id, [], ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await Detail(id, ct);
    }

    public async Task<WorkOrderDetail> RequestCancellation(string id, RequestCancellationRequest request, CancellationToken ct)
    {
        var reason = CancellationReason(request.Reason, "reason");
        var wo = await Find(id, ct);
        if (wo.AssignedTo != ActorId) throw Error("WORK_ORDER_NOT_FOUND", HttpStatusCode.NotFound);
        RequireAction(wo, "request_cancellation");
        var before = Snapshot(wo);
        var now = UtcMicrosecondClock.UtcNow();
        wo.CancellationRequestStatus = CancellationRequestStatus.Pending;
        wo.CancellationRequestNote = reason;
        wo.CancellationRequestedAt = now;
        wo.CancellationRejectNote = null;
        wo.CancellationRejectedAt = null;
        wo.UpdatedAt = now;
        Record(wo, AuditAction.CancellationRequested, before, Snapshot(wo), now, reason);
        Notify(WorkOrderNotices.CancellationRequested(wo, reason), await Notifier.ManagersCoveringAsync(db, [wo.CommuneId], ct), now);
        await Save(id, [], ct);
        return await Detail(id, ct);
    }

    public async Task<WorkOrderDetail> RejectCancellation(string id, RejectCancellationRequest request, CancellationToken ct)
    {
        var reason = CancellationReason(request.RejectReason, "reject_reason");
        var wo = await Find(id, ct);
        RequireAction(wo, "reject_cancellation");
        var before = Snapshot(wo);
        var now = UtcMicrosecondClock.UtcNow();
        wo.CancellationRequestStatus = CancellationRequestStatus.Rejected;
        wo.CancellationRejectNote = reason;
        wo.CancellationRejectedAt = now;
        wo.UpdatedAt = now;
        Record(wo, AuditAction.CancellationRejected, before, Snapshot(wo), now, reason);
        Notify(WorkOrderNotices.CancellationRejected(wo, reason), [wo.AssignedTo], now);
        await Save(id, [], ct);
        return await Detail(id, ct);
    }

    private static string CancellationReason(string? value, string field)
    {
        var trimmed = value?.Trim();
        return trimmed is { Length: >= 1 and <= 500 } ? trimmed : throw OptionalJson.Invalid(field);
    }

    private static void ResetCancellation(WorkOrder wo)
    {
        wo.CancellationRequestStatus = CancellationRequestStatus.None;
        wo.CancellationRequestNote = null;
        wo.CancellationRequestedAt = null;
        wo.CancellationRejectNote = null;
        wo.CancellationRejectedAt = null;
    }

    public async Task<WorkOrderDetail> Act(string id, string action, string? note,
        JsonElement outcomes, CancellationToken ct, string? materialsUsed = null, DateTime? performedAt = null,
        JsonElement poleLocations = default, JsonElement fixtureChanges = default)
    {
        note = note?.Trim();
        if ((action == "complete" && (note?.Length ?? 0) < 10)
            || ((action is "return" or "cancel") && string.IsNullOrEmpty(note))) throw OptionalJson.Invalid("note");
        var claimed = Performed(performedAt);
        var wo = await Find(id, ct);
        await using var verification = await db.Database.BeginTransactionAsync(ct);
        // Only waiting inspections can gain members. Preserve xmin for competing review decisions.
        if (wo.TaskKind == TaskKind.Maintenance)
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work_order WHERE work_order_id = {id} FOR UPDATE", ct);
            await db.Entry(wo).ReloadAsync(ct);
            // Reload does not reapply query filters. Recheck visibility/ownership after the lock.
            await Find(id, ct);
            if (action is "start" or "complete" && wo.AssignedTo != ActorId)
                throw Error("WORK_ORDER_NOT_FOUND", HttpStatusCode.NotFound);
        }
        else if (wo.TaskKind == TaskKind.Repair && action is "complete" or "cancel" or "verify")
            await LockRepairOrderAsync(wo, ct);
        else if (action is "start" or "cancel")
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work_order WHERE work_order_id = {id} FOR UPDATE", ct);
        if (wo.TaskKind == TaskKind.Inspection && action is "complete" or "return" or "cancel" or "verify")
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work_order WHERE work_order_id = {id} FOR UPDATE", ct);
            await db.Entry(wo).ReloadAsync(ct);
            await Find(id, ct);
        }
        RequireAction(wo, action);
        if (fixtureChanges.ValueKind != JsonValueKind.Undefined && (wo.TaskKind != TaskKind.Repair || action != "complete"))
            throw OptionalJson.Invalid("fixture_changes");
        if (action == "verify" && wo.TaskKind == TaskKind.Survey)
        {
            var undecided = await db.Set<WorkOrderPolePhoto>().NotWithdrawn().AsNoTracking()
                .Where(p => p.WorkOrderId == id && p.Decision == null).InCaptureOrder()
                .Select(p => p.PhotoId).ToArrayAsync(ct);
            if (undecided.Length > 0)
                throw Error("POLE_PHOTOS_UNDECIDED", HttpStatusCode.Conflict, ("photo_ids", undecided));
        }
        // BE-43 D-6: the engineer's own clock may not put the step before the step it follows.
        var previous = action switch { "start" => wo.AssignedAt, "complete" => wo.StartedAt, _ => null };
        if (claimed is { } at && at < previous) throw OptionalJson.Invalid("performed_at");
        // BE-24: a repair is not finished until there is a photo of the lamp AFTER the repair — the
        // manager verifies against it. Inspections fix nothing, so they need no photo.
        if (action == "complete" && wo.TaskKind == TaskKind.Repair
            && !await db.Set<RepairEvidence>().AnyAsync(x => x.WorkOrderId == id && x.Kind == EvidenceKind.After, ct))
            throw Error("AFTER_EVIDENCE_REQUIRED", HttpStatusCode.Conflict);
        var links = await db.Set<WorkOrderFault>().Where(x => x.WorkOrderId == id).ToListAsync(ct);
        var ids = links.Select(x => x.FaultId).ToArray();
        if (wo.TaskKind == TaskKind.Inspection)
            await FaultLocks.LockAsync(db, ids, ct);
        var targets = await db.Set<WorkOrderPoleTarget>().Where(x => x.WorkOrderId == id).OrderBy(x => x.Position).ToListAsync(ct);
        var assetTargets = await db.Set<WorkOrderAssetTarget>().Where(t => t.WorkOrderId == id).OrderBy(t => t.Position).ToListAsync(ct);
        var before = Snapshot(wo, ids, links: links);
        // PG-12 / RS-5: pole changes and verification commit together, or neither happens.
        var repairVerify = wo.TaskKind == TaskKind.Repair && action == "verify";
        var gpsVerify = wo.TaskKind == TaskKind.PoleGpsUpdate && action == "verify";
        var fixtureReports = wo.TaskKind == TaskKind.Repair && action is "complete" or "verify"
            ? await PrepareFixtureChangesAsync(wo, fixtureChanges, repairVerify, ct) : [];
        if (repairVerify) await ApplyFixtureChangesAsync(fixtureReports, ct);
        var notFixed = fixtureReports.Where(r => r.Action == FixtureChangeAction.NotFixed).Select(r => r.PoleId).ToHashSet(StringComparer.Ordinal);
        if (gpsVerify) await MovePolesAsync(wo, targets, ct);
        if (action == "complete")
        {
            if (wo.TaskKind == TaskKind.Inspection && links.Count > 0)
            {
                FaultOutcomeRequest[]? reports;
                try { reports = outcomes.Deserialize<FaultOutcomeRequest[]>(LuxMapJsonOptions.Default); }
                catch (Exception error) when (error is JsonException or InvalidOperationException)
                { throw OptionalJson.Invalid("fault_outcomes"); }
                if (reports is null || reports.Length != links.Count || reports.Any(x => x is null || x.Outcome is null)
                    || !reports.Select(x => x.FaultId).Order().SequenceEqual(ids.Order())) throw OptionalJson.Invalid("fault_outcomes");
                await StageInspectionReports(wo, links.ToArray(), reports, ct);
                foreach (var link in links) link.InspectionOutcome = reports.Single(x => x.FaultId == link.FaultId).Outcome;
            }
            else if (OptionalJson.Present(outcomes)) throw OptionalJson.Invalid("fault_outcomes");
            if (wo.TaskKind == TaskKind.PoleGpsUpdate)
            {
                Report(targets, poleLocations, EarliestCapture(wo));
                await RequirePolePhotosAsync(id, targets, ct);
            }
            else if (OptionalJson.Present(poleLocations)) throw OptionalJson.Invalid("pole_locations");
        }
        if (wo.TaskKind == TaskKind.Inspection && action is "return" or "cancel") await SupersedeInspectionReports(id, ct);
        var now = UtcMicrosecondClock.UtcNow();
        var maintenanceLogs = wo.TaskKind == TaskKind.Maintenance && action == "complete"
            ? await maintenance.StageWorkOrderAsync(id, wo.CommuneId, assetTargets.Select(Target).ToArray(),
                Effective(claimed, previous, now), now, note!, ct) : [];
        // PG-20: after the poles are placed (a fault takes its place from its pole) and before the order changes (one audit per save).
        var lampOutcomes = gpsVerify
            ? await lampStates.PublishAsync(LampReports(targets), id, wo.AssignedTo!, now, ct) : [];
        var closedRepairs = wo.TaskKind == TaskKind.Repair && action is "complete" or "cancel"
            ? await CloseFeederRepairsAsync(id, now, ct) : [];
        var changes = new List<FaultChange>();
        var skipped = new List<string>();
        IReadOnlyList<RepairStatusOutcome> statusOutcomes = [];
        if (wo.TaskKind == TaskKind.Repair && action is "start" or "verify")
        {
            var faults = await db.Set<Fault>().Where(x => ids.Contains(x.FaultId)).ToListAsync(ct);
            foreach (var fault in faults)
            {
                var from = fault.FaultStatus;
                if (action == "start" && from == FaultStatus.Confirmed)
                    transitions.Apply(fault, FaultStatus.InProgress, now, ActorId);
                else if (action == "verify" && from == FaultStatus.InProgress && (fault.PoleId is null || !notFixed.Contains(fault.PoleId)))
                {
                    transitions.Apply(fault, FaultStatus.Resolved, now, wo.AssignedTo!, wo.CompletedAt);
                    transitions.Apply(fault, FaultStatus.Verified, now, ActorId);
                }
                else { skipped.Add(fault.FaultId); continue; }
                changes.Add(new(fault.FaultId, from, fault.FaultStatus));
            }
            if (repairVerify)
            {
                var verified = changes.Where(x => x.To == FaultStatus.Verified).Select(x => x.FaultId).ToArray();
                // RFC-11 (D-11): every pole declared fixed also returns to normal, lamp fault or not. The observation
                // stays dated completed_at (RS-3), and other_open_fault still applies inside the publisher.
                var candidates = faults.Where(x => verified.Contains(x.FaultId) && x.PoleId is not null
                    && (x.OverrideFaultType ?? x.FaultType) is FaultType.LampOut or FaultType.LampDim)
                    .Select(x => x.PoleId!)
                    .Concat(fixtureReports.Where(r => r.Action != FixtureChangeAction.NotFixed).Select(r => r.PoleId))
                    .Distinct(StringComparer.Ordinal).ToArray();
                // Legacy/cross-commune fault references must not grant write access to their poles.
                var poles = await db.Set<Pole>().Where(x => candidates.Contains(x.PoleId)).Select(x => x.PoleId).ToListAsync(ct);
                poles.Sort(StringComparer.Ordinal);
                foreach (var poleId in poles)
                    await db.Database.ExecuteSqlAsync($"SELECT 1 FROM pole WHERE pole_id = {poleId} FOR UPDATE", ct);
                statusOutcomes = await repairStatus.StageAsync(id, poles, verified, wo.CompletedAt!.Value, now, ct);
            }
        }
        // Drift FR-2a (C): verifying an inspection IS the Manager confirming what the engineer saw.
        // IoT measurement reports await Admin resolution; inconclusive remains pending. Other channels keep FR-2a.
        if (wo.TaskKind == TaskKind.Inspection && action == "verify")
        {
            var decided = links.Where(x => x.InspectionOutcome is InspectionOutcome.FaultPresent or InspectionOutcome.FaultAbsent)
                .ToDictionary(x => x.FaultId, x => x.InspectionOutcome);
            var measurementFaults = (await faultEligibility.MeasurementFaultIds(id)
                .Union(faultEligibility.PendingMeasurementFaultIds()).ToArrayAsync(ct)).ToHashSet(StringComparer.Ordinal);
            var decidedIds = decided.Keys.ToArray();
            var faults = await db.Set<Fault>().Where(x => decidedIds.Contains(x.FaultId)).ToListAsync(ct);
            foreach (var fault in faults)
            {
                // An IoT measurement report hands this fault to Admin, including after completion.
                if (measurementFaults.Contains(fault.FaultId) || FaultReviewRules.ReportedToAdmin(fault, null))
                { skipped.Add(fault.FaultId); continue; }
                if (fault.FaultStatus != FaultStatus.Detected) { skipped.Add(fault.FaultId); continue; }
                var absent = decided[fault.FaultId] == InspectionOutcome.FaultAbsent;
                if (absent && fault.SourceChannel != SourceChannel.Iot) continue;
                var target = absent ? FaultStatus.Rejected : FaultStatus.Confirmed;
                transitions.Apply(fault, target, now, ActorId);
                changes.Add(new(fault.FaultId, FaultStatus.Detected, target));
            }
        }
        switch (action)
        {
            case "start": wo.WoStatus = WorkOrderStatus.InProgress; wo.StartedAt = Effective(claimed, previous, now); break;
            case "complete": wo.WoStatus = WorkOrderStatus.Done; wo.CompletedAt = Effective(claimed, previous, now); wo.ReportNote = note;
                wo.MaterialsUsed = Materials(materialsUsed); break;
            case "return": wo.WoStatus = WorkOrderStatus.InProgress; wo.ReviewNote = note; wo.CompletedAt = null; break;
            case "verify": wo.WoStatus = WorkOrderStatus.Verified; wo.ReviewNote = note; wo.ClosedAt = now; break;
            case "cancel": wo.WoStatus = WorkOrderStatus.Cancelled; wo.ReviewNote = note; wo.ClosedAt = now; break;
        }
        if (action is "start" or "complete" or "verify" or "cancel") ResetCancellation(wo);
        if (wo.ClosedAt is not null)
        {
            foreach (var link in links) link.ReleasedAt = now;
            foreach (var target in targets) target.ReleasedAt = now;
            foreach (var target in assetTargets) target.ReleasedAt = now;
        }
        wo.UpdatedAt = now;
        var auditAction = action switch
        {
            "start" => AuditAction.Started, "complete" => AuditAction.Completed,
            "return" => AuditAction.Returned, "verify" => AuditAction.Verified, _ => AuditAction.Cancelled,
        };
        var after = Snapshot(wo, ids, changes.ToArray(), skipped.ToArray(), links);
        if (wo.TaskKind == TaskKind.Maintenance)
            Record(wo, auditAction, before, new { work_order = after, asset_targets = assetTargets.Select(t => new
                { t.AssetKind, asset_id = t.CabinetId ?? t.NodeId, t.Position, t.ReleasedAt }), maintenance_logs = maintenanceLogs }, now, note);
        else if (wo.TaskKind == TaskKind.PoleGpsUpdate && action == "complete")
            Record(wo, auditAction, before,
                new { work_order = after, pole_locations = Reported(targets), pole_lamp_reports = LampOnly(targets) }, now, note);
        else if (wo.TaskKind == TaskKind.Repair && action is "complete" or "verify")
            Record(wo, auditAction, before, new { work_order = after, pole_status = statusOutcomes,
                fixture_changes = fixtureReports.Select(FixtureReport).ToArray(), closed_feeder_repairs = closedRepairs }, now, note);
        else if (lampOutcomes.Count > 0)
            Record(wo, auditAction, before, new { work_order = after, pole_status = lampOutcomes }, now, note);
        else if (closedRepairs.Length > 0)
            Record(wo, auditAction, before, new { work_order = after, closed_feeder_repairs = closedRepairs }, now, note);
        else if (wo.TaskKind == TaskKind.Inspection && action is "complete" or "return" or "cancel"
            && db.Set<IotInspectionReport>().Local.Any(r => r.WorkOrderId == id))
            Record(wo, auditAction, before, new { work_order = after,
                inspection_reports = db.Set<IotInspectionReport>().Local.Where(r => r.WorkOrderId == id).Select(IotInspectionReportService.Item).ToArray() }, now, note);
        else Record(wo, auditAction, before, after, now, note);
        switch (action)
        {
            case "complete": Notify(WorkOrderNotices.Completed(wo), await Notifier.ManagersCoveringAsync(db, [wo.CommuneId], ct), now); break;
            case "return": Notify(WorkOrderNotices.Returned(wo, note), [wo.AssignedTo], now); break;
            case "verify": Notify(WorkOrderNotices.Verified(wo), [wo.AssignedTo], now); break;
            case "cancel": Notify(WorkOrderNotices.Cancelled(wo, note), [wo.AssignedTo], now); break;
        }
        await Save(id, [], ct);
        if (verification is not null) await verification.CommitAsync(ct);
        return await Detail(id, ct);
    }

    /// <summary>The reports that carry a position (PG-11); a lamp-only report (PG-24) is in <see cref="LampOnly"/>.</summary>
    private static WorkOrderPoleLocation[] Reported(IEnumerable<WorkOrderPoleTarget> targets)
        => targets.Where(x => x.ReportedLat is not null).Select(x => new WorkOrderPoleLocation(x.PoleId,
            x.ReportedLat!.Value, x.ReportedLng!.Value, x.ReportedAccuracyM, x.ReportedCapturedAt!.Value, x.ReportedLampState,
            x.ReportedBeforeOrder)).ToArray();

    /// <summary>PG-24: a pole that already had a position, reported with its lamp state only.</summary>
    private static WorkOrderPoleLampReport[] LampOnly(IEnumerable<WorkOrderPoleTarget> targets)
        => targets.Where(x => x.ReportedCapturedAt is not null && x.ReportedLat is null)
            .Select(x => new WorkOrderPoleLampReport(x.PoleId, x.ReportedCapturedAt!.Value, x.ReportedLampState!.Value, x.ReportedBeforeOrder)).ToArray();

    private static LampStateReport[] LampReports(IEnumerable<WorkOrderPoleTarget> targets)
        => targets.Where(x => x.ReportedLampState is not null)
            .Select(x => new LampStateReport(x.PoleId, x.ReportedLampState!.Value, x.ReportedCapturedAt!.Value)).ToArray();

    /// <summary>
    /// PG-10/PG-11: what the engineer measured, kept on the order — NOT the GIS. At least one pole (a pole not found is left out, never
    /// invented), each a target of this order, once. Replaces the previous report as a whole. <c>accuracy_m</c> may be absent (PG-14): a
    /// position read from a gallery photo's EXIF has none, and a made-up number would pass for a measured one. So may the lamp state
    /// (PG-17), which every pole of the order takes (PG-23): a pole fresh from import has no state, whether or not it has a position.
    /// A pole that had a position when the order was created may be reported with its lamp state only, no position (PG-24): it is not
    /// moved, and the report must then carry a state and no accuracy. A capture older than <paramref name="earliest"/> is accepted and flagged (PG-25).
    /// </summary>
    private static void Report(List<WorkOrderPoleTarget> targets, JsonElement body, DateTime earliest)
    {
        PoleLocationReport[]? reports;
        try { reports = body.ValueKind == JsonValueKind.Undefined ? null : body.Deserialize<PoleLocationReport[]>(LuxMapJsonOptions.Default); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        { throw OptionalJson.Invalid("pole_locations"); }
        if (reports is null || reports.Length == 0 || reports.Any(x => x is null)
            || reports.Select(x => x.PoleId).Distinct(StringComparer.Ordinal).Count() != reports.Length)
            throw OptionalJson.Invalid("pole_locations");
        var latest = UtcMicrosecondClock.UtcNow() + FaultReportService.FutureTolerance;
        var accepted = new Dictionary<string, (double? Lat, double? Lng, double? Accuracy, DateTime At, ObservedLampState? Lamp, bool Early)>(StringComparer.Ordinal);
        foreach (var report in reports)
        {
            var named = report.PoleId is null ? null : targets.Find(x => x.PoleId == report.PoleId);
            var lampOnly = report.Lat is null && report.Lng is null;
            if (named is null || report.CapturedAt is not { } captured
                || (lampOnly
                    ? named.WasUnlocated || report.ObservedLampState is null || report.AccuracyM is not null
                    : report.Lat is not { } lat || !double.IsFinite(lat) || Math.Abs(lat) > 90
                        || report.Lng is not { } lng || !double.IsFinite(lng) || Math.Abs(lng) > 180
                        || (report.AccuracyM is { } accuracy && (!double.IsFinite(accuracy) || accuracy < 0))))
                throw Error("VALIDATION_FAILED", HttpStatusCode.BadRequest, ("field", "pole_locations"), ("pole_id", report.PoleId));
            var utc = UtcNormalization.ToUtc(captured);
            // timestamptz keeps microseconds; trim so the response equals what is stored.
            var at = new DateTime(utc.Ticks / 10 * 10, DateTimeKind.Utc);
            if (at > latest) throw Error("VALIDATION_FAILED", HttpStatusCode.BadRequest, ("field", "pole_locations"), ("pole_id", report.PoleId));
            accepted[report.PoleId!] = (report.Lat, report.Lng, report.AccuracyM, at, report.ObservedLampState, at < earliest);
        }
        foreach (var target in targets)
        {
            var found = accepted.TryGetValue(target.PoleId, out var value);
            target.ReportedLat = found ? value.Lat : null;
            target.ReportedLng = found ? value.Lng : null;
            target.ReportedAccuracyM = found ? value.Accuracy : null;
            target.ReportedCapturedAt = found ? value.At : null;
            target.ReportedLampState = found ? value.Lamp : null;
            target.ReportedBeforeOrder = found && value.Early;
        }
    }

    /// <summary>
    /// PG-25: a report that predates its order is flagged, not refused (the Manager decides at verify). The floor is the start of the day
    /// the order was created, in the agenda's time zone — a whole day, so a photo taken that morning before the Manager raised the order
    /// is not flagged.
    /// </summary>
    private DateTime EarliestCapture(WorkOrder wo)
    {
        var zone = agendaOptions.Zone();
        return TimeZoneInfo.ConvertTimeToUtc(TimeZoneInfo.ConvertTimeFromUtc(wo.CreatedAt, zone).Date, zone);
    }

    /// <summary>
    /// PGP-2: every reported pole — with a position, or with its lamp state only (PG-24) — needs at least one <c>observation</c> photo of THIS order tied to it — photos of an
    /// earlier round before a <c>return</c> count, photos tied to no pole do not. Evidence has no delete path, so a photo seen here
    /// cannot vanish before the save; a photo still uploading only costs the engineer a retry.
    /// </summary>
    private async Task RequirePolePhotosAsync(string id, List<WorkOrderPoleTarget> targets, CancellationToken ct)
    {
        var reported = targets.Where(x => x.ReportedCapturedAt is not null).Select(x => x.PoleId).ToArray();
        var photographed = await db.Set<RepairEvidence>()
            .Where(x => x.WorkOrderId == id && x.Kind == EvidenceKind.Observation && x.PoleId != null && reported.Contains(x.PoleId))
            .Select(x => x.PoleId!).Distinct().ToListAsync(ct);
        var missing = reported.Except(photographed, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0)
            throw Error(ErrorCodes.PoleEvidenceRequired, HttpStatusCode.Conflict, ("work_order_id", id), ("pole_ids", missing));
    }

    /// <summary>
    /// PG-12: write each reported position into <c>pole.geom</c> by the same rule as <c>PUT /assets/poles/{id}/location</c> — inside the
    /// caller's transaction, all or nothing. Every reported pole is locked in one fixed order, a lamp-only one (PG-24) too: it is not
    /// moved, but its lamp state is published under the same lock (PG-20). The moves are saved with their own <c>relocated</c> audit
    /// events BEFORE the order changes: one save may carry only one audit event once an audited row is in it.
    /// </summary>
    private async Task MovePolesAsync(WorkOrder wo, List<WorkOrderPoleTarget> targets, CancellationToken ct)
    {
        var reported = targets.Where(x => x.ReportedCapturedAt is not null).ToList();
        var poleIds = reported.Select(x => x.PoleId).OrderBy(x => x.Length).ThenBy(x => x, StringComparer.Ordinal).ToArray();
        // Order first, then poles — the order every pole-photo path takes them in, so the two cannot deadlock. A change to the
        // order since it was read still surfaces as CONCURRENT_MODIFICATION at the save (xmin): FOR UPDATE leaves xmin alone.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work_order WHERE work_order_id = {wo.WorkOrderId} FOR UPDATE", ct);
        foreach (var poleId in poleIds)
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM pole WHERE pole_id = {poleId} FOR UPDATE", ct);
        var poles = await db.Set<Pole>().Where(x => poleIds.Contains(x.PoleId)).ToDictionaryAsync(x => x.PoleId, StringComparer.Ordinal, ct);
        var moves = new List<PoleRelocation.Measured>(reported.Count);
        foreach (var target in reported.Where(x => x.ReportedLat is not null))
            moves.Add(await relocation.MeasureAsync(poles[target.PoleId], target.ReportedLat!.Value, target.ReportedLng!.Value, ct));
        var off = moves.Where(relocation.IsOffSegment).ToArray();
        if (off.Length != 0)
            throw Error("POLE_OFF_SEGMENT", HttpStatusCode.Conflict, ("work_order_id", wo.WorkOrderId),
                ("poles", off.Select(x => new
                {
                    pole_id = x.Pole.PoleId, segment_id = x.Pole.SegmentId,
                    distance_m = Math.Round(x.SegmentDistanceM!.Value, 1), corridor_m = relocation.CorridorM,
                }).ToArray()));
        // COMMUNE-BOUNDARY-GUARD D-3: after the corridor 409, so an off-road point keeps the more specific complaint; a
        // point that is still on the road but outside its commune is a 400 (sync push turns it into a rejected row, D-4).
        await relocation.RequireInsideBoundaryAsync(moves, "pole_locations", ct);
        foreach (var move in moves) relocation.Stage(move, wo.WorkOrderId);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// BE-43 D-6 — when the engineer actually started or finished, for a step queued offline and sent later.
    /// Same rule as a fault's <c>detected_at</c> (drift R-4): microseconds, and no more than five minutes ahead.
    /// </summary>
    /// <remarks>
    /// Only <c>started_at</c> / <c>completed_at</c> take it. The fault transitions, the audit time and
    /// <c>updated_at</c> stay the moment the server received the step: that is when the system learnt of it.
    /// </remarks>
    private static DateTime? Performed(DateTime? claimed)
    {
        if (claimed is not { } value) return null;
        var utc = UtcNormalization.ToUtc(value);
        var at = new DateTime(utc.Ticks / 10 * 10, DateTimeKind.Utc);
        return at > UtcMicrosecondClock.UtcNow() + FaultReportService.FutureTolerance ? throw OptionalJson.Invalid("performed_at") : at;
    }

    /// <summary>
    /// The time the step is recorded at. Without <c>performed_at</c> it is the server's now — but never before the step
    /// it follows: a previous step may sit up to the five-minute tolerance ahead of the server clock, and a step that
    /// is ACCEPTED must not be stored as happening earlier (review finding on BE-43: completed_at &lt; started_at).
    /// </summary>
    private static DateTime Effective(DateTime? claimed, DateTime? previous, DateTime now)
        => claimed ?? (previous is { } before && before > now ? before : now);

    private void RequireAction(WorkOrder wo, string action)
    {
        if (!WorkOrderRules.Allows(wo.WoStatus, action, wo.CancellationRequestStatus)) throw Error("INVALID_STATE_TRANSITION", HttpStatusCode.Conflict,
            ("work_order_id", wo.WorkOrderId), ("wo_status", wo.WoStatus),
            ("cancellation_request_status", wo.CancellationRequestStatus), ("action", action),
            ("allowed_actions", WorkOrderRules.AllowedActions(wo.WoStatus, actor.Role, wo.AssignedTo == actor.UserId, wo.TaskKind, wo.CancellationRequestStatus)));
    }

    private static string ValidTitle(string? value)
    {
        value = value?.Trim();
        return value is { Length: > 0 and <= WorkOrderRules.MaxTitleLength } ? value : throw OptionalJson.Invalid("title");
    }

    /// <summary>Free text; blank is stored as NULL, so "nothing written" has one spelling (FR-3).</summary>
    private static string? Materials(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void Schedule(DateOnly? scheduled, DateOnly? due)
    {
        if (scheduled > due) throw OptionalJson.Invalid("scheduled_date");
    }

    private static LuxMapException LinkConflict(WorkOrderFault link) => Error("FAULT_ALREADY_IN_WORK_ORDER",
        HttpStatusCode.Conflict, ("fault_id", link.FaultId), ("work_order_id", link.WorkOrderId));

    private static LuxMapException PoleConflict(WorkOrderPoleTarget target) => Error("POLE_ALREADY_IN_WORK_ORDER",
        HttpStatusCode.Conflict, ("pole_id", target.PoleId), ("work_order_id", target.WorkOrderId));

    private async Task Save(string id, string[] faultIds, CancellationToken ct, string[]? poleIds = null)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: "23505" } pg &&
            pg.ConstraintName is Configurations.WorkOrderAssetTargetConfiguration.ActiveCabinetIndex or Configurations.WorkOrderAssetTargetConfiguration.ActiveNodeIndex
                or "ux_asset_maintenance_wo_cabinet" or "ux_asset_maintenance_wo_node")
        {
            if (db.Database.CurrentTransaction is { } open) await open.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw Error("ASSET_ALREADY_IN_MAINTENANCE", HttpStatusCode.Conflict);
        }
        catch (DbUpdateException error) when (FixtureInput.IsLampCodeCollision(error))
        {
            var candidates = db.ChangeTracker.Entries<Fixture>().Where(e => e.State == EntityState.Added)
                .Select(e => new { e.Entity.PoleId, e.Entity.CommuneId, e.Entity.LampCode }).ToArray();
            if (db.Database.CurrentTransaction is { } open) await open.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var codes = candidates.Select(c => c.LampCode).OfType<string>().ToArray();
            var taken = await db.Set<Fixture>().AsNoTracking().Where(f => !f.CodeReleased && codes.Contains(f.LampCode!))
                .Select(f => new { f.CommuneId, f.LampCode }).ToArrayAsync(ct);
            throw FixtureInput.LampCodeTaken(candidates.Where(c => taken.Any(t => t.CommuneId == c.CommuneId
                && t.LampCode == c.LampCode)).Select(c => c.PoleId).Distinct().ToArray());
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
            { SqlState: "23505", ConstraintName: "ux_fixture_pole_slot_active" })
        {
            var affected = db.ChangeTracker.Entries<Fixture>().Where(e => e.State == EntityState.Added)
                .Select(e => e.Entity.PoleId).Distinct().ToArray();
            if (db.Database.CurrentTransaction is { } open) await open.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw Error(ErrorCodes.FixtureStateChanged, HttpStatusCode.Conflict, ("pole_ids", affected));
        }
        catch (DbUpdateConcurrencyException)
        {
            // A failed statement aborts an open transaction; roll it back before the lookup below.
            if (db.Database.CurrentTransaction is { } open) await open.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            // Reapply BOTH filters: reassignment during a race can make the WO invisible now.
            var current = await Find(id, ct);
            throw Error("CONCURRENT_MODIFICATION", HttpStatusCode.Conflict, ("wo_status", current.WoStatus));
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
            { SqlState: "23505", ConstraintName: "ux_work_order_fault_fault_id_active" })
        {
            if (db.Database.CurrentTransaction is { } open) await open.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var link = await db.Set<WorkOrderFault>().FirstAsync(x => faultIds.Contains(x.FaultId) && x.ReleasedAt == null, ct);
            throw LinkConflict(link);
        }
        catch (DbUpdateException error) when (poleIds is not null && error.InnerException is PostgresException
            { SqlState: "23505", ConstraintName: Configurations.WorkOrderPoleTargetConfiguration.ActiveIndex })
        {
            if (db.Database.CurrentTransaction is { } open) await open.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var target = await db.Set<WorkOrderPoleTarget>().AsNoTracking().FirstAsync(x => poleIds.Contains(x.PoleId) && x.ReleasedAt == null, ct);
            throw PoleConflict(target);
        }
    }

    /// <summary>BE-27 — staged with the change, in the same save; the actor is never told about their own action.</summary>
    private void Notify(NotificationMessage message, IEnumerable<string?> recipients, DateTime now)
        => Notifier.Stage(db, message, recipients, ActorId, now);

    private void Record(WorkOrder wo, AuditAction action, object? before, object after, DateTime now, string? note = null)
        => audit.Record(new(now, AuditActorKind.User, ActorId, actor.Role, wo.CommuneId,
            AuditEntityType.WorkOrder, wo.WorkOrderId, action, before, after, note));

    // Only explicit snapshots cross the audit boundary: never serialize an EF entity or AppUser.
    private static WorkOrderSnapshot Snapshot(WorkOrder wo, string[]? ids = null, FaultChange[]? changes = null,
        string[]? skipped = null, List<WorkOrderFault>? links = null)
        => new(wo.WorkOrderId, wo.Title, wo.TaskKind, wo.WoStatus, wo.AssignedTo, wo.AssignedAt,
            wo.DueDate, wo.ScheduledDate, wo.Note, wo.ReviewNote, wo.ReportNote, wo.MaterialsNote, wo.MaterialsUsed,
            wo.CancellationRequestStatus, wo.CancellationRequestNote, wo.CancellationRequestedAt,
            wo.CancellationRejectNote, wo.CancellationRejectedAt,
            wo.ParentWorkOrderId, wo.RootWorkOrderId,
            wo.StartedAt, wo.CompletedAt,
            wo.ClosedAt, wo.CreatedAt, wo.UpdatedAt, wo.CreatedBy, wo.CommuneId, wo.SegmentId, wo.ClusterId,
            ids, changes, skipped, links?.Select(x => new FaultOutcomeSnapshot(x.FaultId, x.InspectionOutcome, x.ReleasedAt)).ToArray());

    private sealed record FaultChange(string FaultId, FaultStatus From, FaultStatus To);
    private sealed record FaultOutcomeSnapshot(string FaultId, InspectionOutcome? InspectionOutcome, DateTime? ReleasedAt);
    private sealed record WorkOrderSnapshot(string WorkOrderId, string Title, TaskKind TaskKind, WorkOrderStatus WoStatus,
        string? AssignedTo, DateTime? AssignedAt, DateOnly? DueDate, DateOnly? ScheduledDate, string? Note,
        string? ReviewNote, string? ReportNote, string? MaterialsNote, string? MaterialsUsed,
        CancellationRequestStatus CancellationRequestStatus, string? CancellationRequestNote, DateTime? CancellationRequestedAt,
        string? CancellationRejectNote, DateTime? CancellationRejectedAt,
        string? ParentWorkOrderId, string? RootWorkOrderId, DateTime? StartedAt, DateTime? CompletedAt, DateTime? ClosedAt,
        DateTime CreatedAt, DateTime UpdatedAt, string CreatedBy, string CommuneId, string? SegmentId, string? ClusterId,
        string[]? FaultIds, FaultChange[]? FaultChanges, string[]? FaultSkipped, FaultOutcomeSnapshot[]? FaultOutcomes);
}
