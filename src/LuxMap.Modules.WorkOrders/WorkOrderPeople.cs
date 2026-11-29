using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.WorkOrders;

/// <summary>
/// Who created, holds and verified some work orders, with their display names (drift WO-PEOPLE) — at most two queries for any number
/// of orders. The orders must already have been read through the query filters: only their people are looked up.
/// </summary>
/// <remarks>
/// The order has no column for its verifier; the append-only <c>verified</c> audit event is the record of that decision (D-R13). An
/// order that was planted as verified without going through <c>verify</c> has none, and answers null: the creator is NOT a stand-in,
/// since any manager of the commune can verify.
/// </remarks>
internal sealed class WorkOrderPeople
{
    private readonly Dictionary<string, string> verifiers;
    private readonly Dictionary<string, string> names;

    private WorkOrderPeople(Dictionary<string, string> verifiers, Dictionary<string, string> names)
        => (this.verifiers, this.names) = (verifiers, names);

    public static async Task<WorkOrderPeople> LoadAsync(LuxMapDbContext db, IReadOnlyCollection<WorkOrder> orders, CancellationToken ct)
    {
        var verifiers = new Dictionary<string, string>(StringComparer.Ordinal);
        var verified = orders.Where(x => x.WoStatus == WorkOrderStatus.Verified).Select(x => x.WorkOrderId).ToArray();
        if (verified.Length > 0)
        {
            var events = await db.Set<AuditEvent>().AsNoTracking()
                .Where(x => x.EntityType == AuditEntityType.WorkOrder && verified.Contains(x.EntityId)
                    && x.Action == AuditAction.Verified && x.ActorUserId != null)
                .OrderBy(x => x.AuditId).Select(x => new { x.EntityId, x.ActorUserId }).ToListAsync(ct);
            foreach (var decision in events) verifiers[decision.EntityId] = decision.ActorUserId!;
        }

        var userIds = orders.SelectMany(x => new[] { x.CreatedBy, x.AssignedTo }).OfType<string>()
            .Concat(verifiers.Values).Distinct(StringComparer.Ordinal).ToArray();
        var names = userIds.Length == 0 ? [] : await db.Set<AppUser>().AsNoTracking().Where(x => userIds.Contains(x.UserId))
            .ToDictionaryAsync(x => x.UserId, x => x.FullName, ct);
        return new(verifiers, names);
    }

    public string? VerifiedBy(string workOrderId) => verifiers.GetValueOrDefault(workOrderId);

    public string? Name(string? userId) => userId is null ? null : names.GetValueOrDefault(userId);
}
