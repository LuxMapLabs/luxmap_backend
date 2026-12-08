using LuxMap.Modules.Faults.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Modules.Survey.Review;

/// <summary>What every path that raises a lamp fault from a published observation shares; the caller holds the pole lock.</summary>
internal static class LampFaults
{
    /// <summary>Whether the pole already has an open fault whose effective type (override, else original) is <paramref name="type"/>.</summary>
    public static Task<bool> HasOpenAsync(LuxMapDbContext db, string poleId, FaultType type, CancellationToken ct)
    {
        // EF cannot translate `override ?? fault_type` on text-stored enums, nor Contains on a set:
        // two branches over the effective type, and the open set (still FaultStatusSets.Open) as an array.
        var open = FaultStatusSets.Open.ToArray();
        FaultType? overridden = type;
        return db.Set<Fault>().AnyAsync(f => f.PoleId == poleId && open.Contains(f.FaultStatus)
            && (f.OverrideFaultType == overridden || (f.OverrideFaultType == null && f.FaultType == type)), ct);
    }

    public static Task<string> NextIdAsync(LuxMapDbContext db, CancellationToken ct)
    {
        // Trusted registry SQL only; never constructed from request input.
        var sql = $"SELECT {PrefixedIds.Fault.DefaultValueSql} AS \"Value\"";
        return db.Database.SqlQueryRaw<string>(sql).SingleAsync(ct);
    }
}
