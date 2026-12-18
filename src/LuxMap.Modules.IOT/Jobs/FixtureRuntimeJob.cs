using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Contracts.Paging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LuxMap.Modules.IOT.Jobs;

/// <summary>Observed energised time, independent of page views and command requests.</summary>
public sealed class FixtureRuntimeJob(JobContextFactory contexts, IServiceScopeFactory scopes,
    ILogger<FixtureRuntimeJob> log) : IScheduledJob
{
    public const string Algorithm = "fixture-runtime-sequence-v1-gap30";
    public string Name => "fixture_runtime";
    public TimeSpan Interval => TimeSpan.FromSeconds(30);

    public async Task RunAsync(DateTime now, string correlationId, CancellationToken ct)
    {
        await using var scan = contexts.Unscoped();
        var communes = await scan.Set<IotNode>().IgnoreQueryFilters().Where(n => n.CabinetId != null).Select(n => n.CommuneId)
            .Union(scan.Set<FixtureRuntimeBinding>().IgnoreQueryFilters().Select(b => b.CommuneId)).Distinct().ToArrayAsync(ct);
        using var scope = scopes.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<IotDiagnosticsService>();
        foreach (var commune in communes)
        {
            await using var db = contexts.Open(commune);
            try
            {
                var feederIds = await db.Set<Feeder>().Select(f => f.FeederId).ToArrayAsync(ct);
                var (_, monitored) = await scope.ServiceProvider.GetRequiredService<IotFeederSourceLookup>().LinksAsync(db, feederIds, ct);
                var changed = await SynchronizeAsync(db, now, ct, monitored.Keys.ToArray());
                var feeders = await db.Set<FixtureRuntimeBinding>().Select(b => b.FeederId).Distinct().ToArrayAsync(ct);
                foreach (var feeder in feeders)
                {
                    try
                    {
                    ct.ThrowIfCancellationRequested();
                    var checkpoint = await db.Set<FixtureRuntimeCursor>().AsNoTracking().SingleOrDefaultAsync(c => c.FeederId == feeder, ct);
                    var from = checkpoint?.ReceivedThrough?.AddSeconds(-1)
                        ?? await db.Set<FixtureRuntimeBinding>().Where(b => b.FeederId == feeder).MinAsync(b => b.From, ct);
                    var windows = await reader.ForContext(db).RuntimeBindingsAsync(feeder, ct);
                    var samples = new List<IotFeederArchivedSample>();
                    for (var page = 1; ; page++)
                    {
                        var batch = await reader.ForContext(db).RuntimeSamplesAsync(feeder, PageRequest.Create(page, 200), from, now, ct);
                        samples.AddRange(batch.Items);
                        if ((long)page * 200 >= batch.Total) break;
                    }
                    await ApplyAsync(db, feeder, commune, windows, samples, now, changed, log, ct);
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested)
                    {
                        db.ChangeTracker.Clear();
                        log.LogError(e, "Fixture runtime failed for feeder {FeederId}; correlation {CorrelationId}", feeder, correlationId);
                    }
                }
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogError(e, "Fixture runtime accounting failed for commune {CommuneId}; correlation {CorrelationId}", commune, correlationId);
            }
        }
    }

    private static Task LockAsync(LuxMapDbContext db, string commune, CancellationToken ct)
        => db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"fixture-runtime/" + commune}, 0))", ct);

    internal static async Task<bool> SynchronizeAsync(LuxMapDbContext db, DateTime now, CancellationToken ct,
        IReadOnlyCollection<string>? monitoredFeeders = null)
    {
        var commune = db.CurrentCommuneScope.CommuneIds.Single();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, commune, ct);
        var mounted = await (from f in db.Set<Fixture>() join p in db.Set<Pole>().Where(p => p.RetiredAt == null) on f.PoleId equals p.PoleId
            where f.RemovedDate == null && p.FeederId != null
            select new { Fixture = f, p.FeederId }).ToDictionaryAsync(x => x.Fixture.FixtureId, ct);
        var open = await db.Set<FixtureRuntimeBinding>().Where(b => b.Until == null).ToListAsync(ct);
        var changed = false;
        foreach (var b in open)
        {
            if (!mounted.TryGetValue(b.FixtureId, out var current) || current.FeederId != b.FeederId)
            {
                // A changed association was not observed between polls: never attribute that unknown gap.
                b.Until = b.LastObservedAt; changed = true;
            }
            else b.LastObservedAt = now > b.LastObservedAt ? now : b.LastObservedAt;
        }
        await db.SaveChangesAsync(ct); // free the filtered unique key before adding a replacement binding
        foreach (var current in mounted.Values)
            if ((monitoredFeeders is null || monitoredFeeders.Contains(current.FeederId!)) &&
                !open.Any(b => b.FixtureId == current.Fixture.FixtureId && b.Until == null))
            {
                db.Add(new FixtureRuntimeBinding { CommuneId = commune, FixtureId = current.Fixture.FixtureId,
                    FeederId = current.FeederId!, From = now, LastObservedAt = now });
                current.Fixture.RuntimeTrackedFrom ??= now;
                current.Fixture.TotalOnSeconds ??= 0;
                changed = true;
            }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return changed;
    }

    internal static async Task ApplyAsync(LuxMapDbContext db, string feeder, string commune,
        IReadOnlyList<FeederTelemetryBinding> windows, IReadOnlyList<IotFeederArchivedSample> incoming,
        DateTime now, bool force, ILogger log, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, commune, ct);
        var cursor = await db.Set<FixtureRuntimeCursor>().SingleOrDefaultAsync(c => c.FeederId == feeder, ct);
        if (cursor is null) { cursor = new() { FeederId = feeder, CommuneId = commune }; db.Add(cursor); }
        var candidates = new Dictionary<string, FixtureRuntimeSample>(StringComparer.Ordinal);
        var rejected = 0;
        foreach (var sample in incoming)
        {
            var data = sample.Reading.Data;
            var at = IotDiagnosticsService.MeasuredAt(data.Timestamp)?.UtcDateTime;
            FeederTelemetryBinding[] owners = at is null ? [] : windows.Where(w => w.NodeId == sample.NodeId && w.ServerId == sample.ServerId &&
                at >= w.From.UtcDateTime && (w.Until == null || at < w.Until.Value.UtcDateTime)).ToArray();
            if (at is null || at > now || string.IsNullOrWhiteSpace(data.SessionId) || data.SequenceNumber is not >= 0 ||
                data.LampCommand is not ("ON" or "OFF") || owners.Length != 1)
            { rejected++; continue; }
            var owner = owners[0];
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new object[] {
                owner.NodeId, owner.ServerId, owner.DeviceId, data.SessionId, data.SequenceNumber.Value }))));
            var candidate = new FixtureRuntimeSample { CommuneId = commune, FeederId = feeder, SampleKey = key,
                NodeId = owner.NodeId, ServerId = owner.ServerId, DeviceId = owner.DeviceId,
                SessionId = data.SessionId, Sequence = data.SequenceNumber.Value, WindowFrom = owner.From.UtcDateTime,
                MeasuredAt = at.Value, IsOn = data.LampCommand == "ON" };
            if (!candidates.TryAdd(key, candidate) &&
                (candidates[key].MeasuredAt != candidate.MeasuredAt || candidates[key].IsOn != candidate.IsOn))
                throw new InvalidOperationException("Runtime sample identity has conflicting immutable payloads.");
        }
        if (rejected > 0) log.LogWarning("Runtime rejected {Count} invalid or unassignable samples for {FeederId}", rejected, feeder);
        var keys = candidates.Keys.ToArray();
        var existing = await db.Set<FixtureRuntimeSample>().AsNoTracking().Where(s => s.FeederId == feeder && keys.Contains(s.SampleKey))
            .ToDictionaryAsync(s => s.SampleKey, ct);
        if (candidates.Values.Any(s => existing.TryGetValue(s.SampleKey, out var prior) &&
                (s.MeasuredAt != prior.MeasuredAt || s.IsOn != prior.IsOn)))
            throw new InvalidOperationException("Runtime sample identity has conflicting immutable payloads.");
        var added = candidates.Values.Where(s => !existing.ContainsKey(s.SampleKey)).ToArray();
        db.AddRange(added);
        if (incoming.Count > 0)
        {
            var through = incoming.Max(s => s.Reading.ReceivedAt.UtcDateTime);
            if (cursor.ReceivedThrough is null || through > cursor.ReceivedThrough) cursor.ReceivedThrough = through;
        }
        await db.SaveChangesAsync(ct);
        if (added.Length > 0 || force)
        {
            var affected = await db.Set<FixtureRuntimeBinding>().Where(b => b.FeederId == feeder).Select(b => b.FixtureId).Distinct().ToArrayAsync(ct);
            var bindings = await db.Set<FixtureRuntimeBinding>().Where(b => affected.Contains(b.FixtureId)).ToListAsync(ct);
            var feederIds = bindings.Select(b => b.FeederId).Distinct().ToArray();
            if (bindings.Count == 0) { await transaction.CommitAsync(ct); return; }
            var since = bindings.Min(b => b.From).AddSeconds(-30);
            var evidence = await db.Set<FixtureRuntimeSample>().AsNoTracking()
                .Where(s => feederIds.Contains(s.FeederId) && s.MeasuredAt >= since && s.MeasuredAt <= now).ToListAsync(ct);
            var spans = BuildSpans(evidence);
            foreach (var fixture in await db.Set<Fixture>().Where(f => affected.Contains(f.FixtureId)).ToListAsync(ct))
            {
                var owned = bindings.Where(b => b.FixtureId == fixture.FixtureId).ToArray();
                fixture.TotalOnSeconds = CountSeconds(spans, owned, LocalDate(fixture.InstallDate),
                    fixture.RemovedDate is { } date && date < DateOnly.MaxValue ? LocalDate(date.AddDays(1)) : now);
                fixture.RuntimeUpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    internal sealed record Span(string FeederId, DateTime From, DateTime Until);
    internal static IReadOnlyList<Span> BuildSpans(IEnumerable<FixtureRuntimeSample> samples)
    {
        var spans = new List<Span>();
        foreach (var group in samples.GroupBy(s => (s.FeederId, s.NodeId, s.ServerId, s.DeviceId, s.SessionId, s.WindowFrom)))
        {
            FixtureRuntimeSample? previous = null;
            foreach (var sample in group.OrderBy(s => s.Sequence))
            {
                if (previous is { IsOn: true } && previous.Sequence == sample.Sequence - 1 &&
                    sample.MeasuredAt > previous.MeasuredAt && sample.MeasuredAt - previous.MeasuredAt <= TimeSpan.FromSeconds(30))
                    spans.Add(new(sample.FeederId, previous.MeasuredAt, sample.MeasuredAt));
                previous = sample;
            }
        }
        return spans;
    }

    internal static double CountSeconds(IReadOnlyList<Span> spans, IReadOnlyList<FixtureRuntimeBinding> bindings,
        DateTime installed, DateTime removed)
    {
        var clipped = (from b in bindings from s in spans where b.FeederId == s.FeederId
            let start = new[] { b.From, s.From, installed }.Max()
            let end = new[] { b.Until ?? removed, s.Until, removed }.Min()
            where end > start orderby start, end select (Start: start, End: end)).ToArray();
        double total = 0;
        DateTime? until = null;
        foreach (var item in clipped)
        {
            var start = until > item.Start ? until.Value : item.Start;
            if (item.End > start) total += (item.End - start).TotalSeconds;
            if (until is null || item.End > until) until = item.End;
        }
        return total;
    }

    private static DateTime LocalDate(DateOnly date) => date == DateOnly.MinValue
        ? DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc)
        : new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).UtcDateTime;
}
