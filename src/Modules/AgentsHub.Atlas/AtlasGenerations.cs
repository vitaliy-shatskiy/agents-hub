using AgentsHub.Atlas.Domain;
using AgentsHub.Atlas.Persistence;
using AgentsHub.Graph;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Atlas;

/// <summary>The Atlas's generations (D169): one logged row per push or refresh run that wrote the Atlas.</summary>
public sealed partial class AtlasGenerations
{
    public const int MaxPage = 50;

    private readonly ILogger? _log;
    private readonly HubReader _reader;
    private readonly TimeProvider _time;

    private readonly HubWriter _writer;

    public AtlasGenerations(HubWriter writer, HubReader reader, TimeProvider time,
        ILogger<AtlasGenerations>? log = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _log = log;
        writer.Register<AtlasDbContext>(o => new AtlasDbContext(o));
    }

    /// <summary>
    ///     Records a failed run's partial write, whatever the caller's token says;
    ///     a failure to record it is logged and never replaces the run's own.
    /// </summary>
    public async Task RecordAfterFailureAsync(AtlasGenerationDraft draft, ChangeContext ctx)
    {
        try
        {
            await RecordAsync(draft, ctx, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (_log is not null)
                LogRecordFailed(_log, draft.By, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error,
        Message = "atlas: the generation of a {By} run that failed after it wrote could not be recorded")]
    static partial void LogRecordFailed(ILogger logger, string by, Exception ex);

    /// <summary>
    /// Ingests a push and records it as one generation; a push refused before writing throws and records nothing.
    /// cardSource tells whether a slot's source is a memory card.
    /// </summary>
    public async Task<(AtlasIngestResult Result, AtlasGenerationView Generation)> IngestAsync(IGraphService graph,
        AtlasSnapshot snapshot, int problems,
        int notes, ChangeContext ctx, CancellationToken ct, bool allowLargeDrop = false,
        SessionOrgRule? sessionOrgs = null, Func<string, bool>? cardSource = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(snapshot);
        var startedAt = _time.GetUtcNow();
        var progress = new AtlasIngestProgress();
        AtlasIngestResult result;
        try
        {
            result = await AtlasIngest.IngestAsync(graph, snapshot, ctx, ct, allowLargeDrop, progress, sessionOrgs)
                .ConfigureAwait(false);
        }
        catch (Exception) when (progress.Wrote)
        {
            // failed or cancelled after its first write: what was written is still a generation (D170 needs its end)
            await RecordAfterFailureAsync(new AtlasGenerationDraft(AtlasGeneration.ByPush, startedAt, progress.PerOrg,
                Math.Max(0, problems) + progress.Refused,
                Math.Max(0, notes), TreeOrgs(snapshot), ViewsOf(snapshot), CardSlots(progress, cardSource)), ctx)
                .ConfigureAwait(false);
            throw;
        }

        // recorded whatever the caller's token says now; push-wide problem and note counts show only to a scope
        // that sees all of its organisations
        var generation = await RecordAsync(new AtlasGenerationDraft(AtlasGeneration.ByPush, startedAt, progress.PerOrg,
                Math.Max(0, problems) + result.Errors.Count, Math.Max(0, notes), TreeOrgs(snapshot), ViewsOf(snapshot),
                CardSlots(progress, cardSource)), ctx,
            CancellationToken.None).ConfigureAwait(false);
        return (result, generation);
    }

    private static Dictionary<(long Org, string Source), AtlasOrgCounts>? CardSlots(AtlasIngestProgress progress,
        Func<string, bool>? cardSource)
    {
        return cardSource is null
            ? null
            : progress.PerSource.Where(p => cardSource(p.Key.Source)).ToDictionary(p => p.Key, p => p.Value);
    }

    private static IReadOnlyList<AtlasView> ViewsOf(AtlasSnapshot snapshot)
    {
        return AtlasViews.Of(snapshot.Slots.Select(s => s.Origin));
    }

    private static List<long> TreeOrgs(AtlasSnapshot snapshot)
    {
        return [.. snapshot.Trees.Concat(snapshot.Kept ?? []).Select(t => t.OrgId).Where(o => o != 0).Distinct()];
    }

    /// <summary>Writes the generation and one row per organisation; its At is the write's time.</summary>
    public Task<AtlasGenerationView> RecordAsync(AtlasGenerationDraft draft, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.By is not (AtlasGeneration.ByPush or AtlasGeneration.ByRefresh))
            throw new RefusedException(
                $"a generation is written by {AtlasGeneration.ByPush} or {AtlasGeneration.ByRefresh}, not '{draft.By}'");
        return _writer.WriteAsync(ctx, async (s, c) =>
        {
            var db = s.Db<AtlasDbContext>();
            var total = draft.PerOrg.Values.Aggregate(AtlasOrgCounts.Zero, (sum, x) => sum.Plus(x));
            var generation = new AtlasGeneration
            {
                StartedAt = Ms(draft.StartedAt <= s.Now ? draft.StartedAt : s.Now), At = Ms(s.Now), By = draft.By,
                Slots = total.Slots, Added = total.Added,
                Removed = total.Removed, Dropped = total.Dropped, AttrsChanged = total.AttrsChanged,
                Problems = draft.Problems, Notes = draft.Notes, Views = AtlasViews.Format(draft.Views)
            };
            db.Generations.Add(generation);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            foreach (var (org, x) in draft.PerOrg.OrderBy(p => p.Key))
                db.GenerationOrgs.Add(new AtlasGenerationOrg
                {
                    GenerationId = generation.Id, OrgId = org, Slots = x.Slots, Added = x.Added, Removed = x.Removed,
                    Dropped = x.Dropped, AttrsChanged = x.AttrsChanged,
                    Counted = true
                });
            // organisations read for and not counted see that the run happened, never a number
            foreach (var ((org, source), x) in (draft.CardSlots ?? new Dictionary<(long, string), AtlasOrgCounts>())
                     .Where(p => draft.PerOrg.ContainsKey(p.Key.Org)).OrderBy(p => p.Key.Org)
                     .ThenBy(p => p.Key.Source, StringComparer.Ordinal))
                db.GenerationSlots.Add(new AtlasGenerationSlot
                {
                    GenerationId = generation.Id, OrgId = org, SourcePath = SlotKey(source), Slots = x.Slots,
                    Added = x.Added,
                    Removed = x.Removed, Dropped = x.Dropped, AttrsChanged = x.AttrsChanged
                });
            foreach (var org in (draft.Uncounted ?? []).Where(o => !draft.PerOrg.ContainsKey(o)).Distinct().Order())
                db.GenerationOrgs.Add(new AtlasGenerationOrg
                { GenerationId = generation.Id, OrgId = org, Counted = false });
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return View(generation, [.. draft.PerOrg.Keys.Order()]);
        }, ct);
    }

    /// <summary>
    /// An index run does not count per organisation: its totals belong to one only when it read for that one alone,
    /// so a count never lands under an organisation that does not own it.
    /// </summary>
    public static AtlasGenerationDraft RefreshDraft(DateTimeOffset startedAt, IReadOnlyCollection<long> orgs,
        AtlasOrgCounts? totals, int problems, int notes, IReadOnlyCollection<AtlasView>? views = null)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        var all = orgs.Distinct().Order().ToList();
        return all.Count == 1 && totals is not null
            ? new AtlasGenerationDraft(AtlasGeneration.ByRefresh, startedAt,
                new Dictionary<long, AtlasOrgCounts> { [all[0]] = totals }, problems, notes, Views: views)
            : new AtlasGenerationDraft(AtlasGeneration.ByRefresh, startedAt, new Dictionary<long, AtlasOrgCounts>(),
                problems, notes, all, views);
    }

    /// <summary>Takes no token: the slots are written, so the run is recorded even when its caller has given up.</summary>
    public Task<AtlasGenerationView> RecordRefreshAsync(DateTimeOffset startedAt, IReadOnlyCollection<long> orgs,
        AtlasOrgCounts totals, int problems,
        int notes, ChangeContext ctx, IReadOnlyCollection<AtlasView>? views = null)
    {
        return RecordAsync(RefreshDraft(startedAt, orgs, totals, problems, notes, views), ctx, CancellationToken.None);
    }

    /// <summary>The id of the newest refresh generation, 0 when none; it carries no organisation's counts.</summary>
    public Task<long> LastRefreshIdAsync(CancellationToken ct)
    {
        return _reader.ReadAsync<AtlasDbContext, long>(async (db, c) =>
            await db.Generations.AsNoTracking().Where(g => g.By == AtlasGeneration.ByRefresh)
                .OrderByDescending(g => g.Id).Select(g => g.Id)
                .FirstOrDefaultAsync(c).ConfigureAwait(false), ct);
    }

    public DateTimeOffset Now()
    {
        return _time.GetUtcNow();
    }

    /// <summary>
    ///     Newest first, keyset by id, the generations counted for orgs or for none, each with those organisations'
    ///     counts.
    /// </summary>
    /// <param name="hidden">Sources the scope does not see: their slots are not counted.</param>
    /// <exception cref="RefusedException">A limit outside 1..50.</exception>
    public Task<(IReadOnlyList<AtlasGenerationView> Items, bool HasMore)> PageAsync(IReadOnlyCollection<long> orgs,
        long? beforeId, int limit,
        CancellationToken ct, IReadOnlyCollection<string>? hidden = null)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        if (limit is < 1 or > MaxPage)
            throw new RefusedException($"limit {limit} is outside 1..{MaxPage}");
        var visible = orgs.Distinct().ToList();
        return _reader.ReadAsync<AtlasDbContext, (IReadOnlyList<AtlasGenerationView>, bool)>(async (db, c) =>
        {
            var page = await db.Generations.AsNoTracking()
                .Where(g => (beforeId == null || g.Id < beforeId)
                            && (db.GenerationOrgs.Any(o => o.GenerationId == g.Id && visible.Contains(o.OrgId)) ||
                                !db.GenerationOrgs.Any(o => o.GenerationId == g.Id)))
                .OrderByDescending(g => g.Id).Take(limit + 1).ToListAsync(c).ConfigureAwait(false);
            return (await ScopedAsync(db, [.. page.Take(limit)], visible, hidden, c).ConfigureAwait(false),
                page.Count > limit);
        }, ct);
    }

    /// <summary>
    /// The instant an as-of read at at shows (D170): the end of a run writing at at, so no half-written run is shown,
    /// else at; with the newest generation at or before it. Runs another scope alone sees never move the instant.
    /// </summary>
    public Task<(DateTimeOffset Read, AtlasGenerationView? Generation)> AsOfAsync(IReadOnlyCollection<long> orgs,
        DateTimeOffset at, CancellationToken ct, IReadOnlyCollection<string>? hidden = null)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        var visible = orgs.Distinct().ToList();
        return _reader.ReadAsync<AtlasDbContext, (DateTimeOffset, AtlasGenerationView?)>(async (db, c) =>
        {
            var seen = db.Generations.AsNoTracking()
                .Where(g => db.GenerationOrgs.Any(o => o.GenerationId == g.Id && visible.Contains(o.OrgId)) ||
                            !db.GenerationOrgs.Any(o => o.GenerationId == g.Id));
            // runs may overlap; it ends because each move goes to a strictly later end
            var read = at;
            while (await seen.Where(g => g.StartedAt <= read && g.At > read).OrderByDescending(g => g.At)
                       .Select(g => (DateTimeOffset?)g.At)
                       .FirstOrDefaultAsync(c).ConfigureAwait(false) is { } end)
                read = end;
            var then = await seen.Where(g => g.At <= read).OrderByDescending(g => g.At).ThenByDescending(g => g.Id)
                .Take(1).ToListAsync(c).ConfigureAwait(false);
            var views = await ScopedAsync(db, then, visible, hidden, c).ConfigureAwait(false);
            return (read, views.Count > 0 ? views[0] : null);
        }, ct);
    }

    private static async Task<IReadOnlyList<AtlasGenerationView>> ScopedAsync(AtlasDbContext db,
        List<AtlasGeneration> page, List<long> visible, IReadOnlyCollection<string>? hidden, CancellationToken ct)
    {
        var ids = page.Select(g => g.Id).ToList();
        var rows = await db.GenerationOrgs.AsNoTracking().Where(o => ids.Contains(o.GenerationId)).ToListAsync(ct)
            .ConfigureAwait(false);
        var byGeneration = rows.ToLookup(o => o.GenerationId);
        var off = await HiddenSlotsAsync(db, ids, rows, visible, hidden, ct).ConfigureAwait(false);
        return
        [
            .. page.Select(g =>
            {
                var rows = byGeneration[g.Id].ToList();
                var seen = rows.Where(o => visible.Contains(o.OrgId)).ToList();
                var counted = seen.Where(o => o.Counted).ToList();
                // problems and notes are not split by organisation: shown only when every organisation of the run
                // is seen
                var whole = rows.Count > 0 && seen.Count == rows.Count;
                var less = off.GetValueOrDefault(g.Id, AtlasOrgCounts.Zero);
                return new AtlasGenerationView(g.Id, g.StartedAt, g.At, g.By, counted.Sum(o => o.Slots) - less.Slots,
                    counted.Sum(o => o.Added) - less.Added, counted.Sum(o => o.Removed) - less.Removed,
                    counted.Sum(o => o.Dropped) - less.Dropped, counted.Sum(o => o.AttrsChanged) - less.AttrsChanged,
                    whole ? g.Problems : 0,
                    whole ? g.Notes : 0, counted.Count > 0 || rows.Count == 0, AtlasViews.Parse(g.Views),
                    [.. counted.Select(o => o.OrgId).Order()]);
            })
        ];
    }

    // per generation, the card-slot counts whose card the scope does not see
    private static async Task<Dictionary<long, AtlasOrgCounts>> HiddenSlotsAsync(AtlasDbContext db, List<long> ids,
        List<AtlasGenerationOrg> orgRows, List<long> visible, IReadOnlyCollection<string>? hidden, CancellationToken ct)
    {
        if (hidden is not { Count: > 0 } || ids.Count == 0)
            return [];
        var counted = orgRows.Where(o => o.Counted && visible.Contains(o.OrgId))
            .Select(o => (o.GenerationId, o.OrgId)).ToHashSet();
        var cards = hidden.Select(SlotKey).Distinct(StringComparer.Ordinal).ToList();
        var slots = await db.GenerationSlots.AsNoTracking()
            .Where(s => ids.Contains(s.GenerationId) && visible.Contains(s.OrgId) && cards.Contains(s.SourcePath))
            .ToListAsync(ct).ConfigureAwait(false);
        return slots.Where(s => counted.Contains((s.GenerationId, s.OrgId)))
            .GroupBy(s => s.GenerationId).ToDictionary(g => g.Key, g => g.Aggregate(AtlasOrgCounts.Zero,
                (sum, s) => sum.Plus(new AtlasOrgCounts(s.Slots, s.Added, s.Removed, s.Dropped, s.AttrsChanged))));
    }

    /// <summary>Folded as PathKeys.Comparer compares, so the store can match ordinally in SQL.</summary>
    private static string SlotKey(string path)
    {
        return PathKeys.IgnoreCase ? path.ToUpperInvariant() : path;
    }

    // the store keeps milliseconds: what a write returns is what a read gives back
    private static DateTimeOffset Ms(DateTimeOffset at)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(at.ToUnixTimeMilliseconds());
    }

    private static AtlasGenerationView View(AtlasGeneration g, IReadOnlyList<long> countedOrgIds)
    {
        return new AtlasGenerationView(g.Id, g.StartedAt, g.At, g.By, g.Slots, g.Added, g.Removed, g.Dropped,
            g.AttrsChanged, g.Problems,
            g.Notes, true, AtlasViews.Parse(g.Views), countedOrgIds);
    }
}
