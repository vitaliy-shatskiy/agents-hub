using System.Globalization;
using System.Reflection;
using System.Text.Json;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

/// <summary>History, supersede chain, changed ids, revision-checked retire, conflict resolution and similar-pair dismissal.</summary>
public sealed partial class MemoryService
{
    private const int MaxHistoryFirst = 20;
    private const int MaxChainCap = 20;
    private const int MaxChangedCap = 200;
    private const int MaxDismissedPairs = 500;
    private const int ChangedBatch = 500;

    private static readonly string ConflictEntity = typeof(FileConflict).GetCustomAttribute<LogEntityAttribute>()!.Name;
    private static readonly string CardFactEntity = typeof(CardFact).GetCustomAttribute<LogEntityAttribute>()!.Name;

    private static readonly HashSet<string> HiddenFactFields =
        new(["revision", "updatedAt", "normalizedHash"], StringComparer.Ordinal);

    private static readonly HashSet<string> FactInstantFields = new(
        ["validFrom", "validTo", "verifiedAt", "checkedAt", "staleAt", "createdAt", "updatedAt"],
        StringComparer.Ordinal);

    /// <summary>Test seam: runs after the superseding fact is written and before the conflict closes.</summary>
    internal Func<Task>? FaultAfterSupersede { get; set; }

    public Task<FactHistoryPage> FactHistoryAsync(FactRef r, int first, long? beforeSeq, CancellationToken ct)
    {
        if (first is < 1 or > MaxHistoryFirst)
            throw new RefusedException($"first {first} is outside 1..{MaxHistoryFirst}");
        return ReadAsync(async (db, c) =>
        {
            var fact = await FactAsync(db, r, c).ConfigureAwait(false);
            var conn = Connection(db);
            IReadOnlyList<(string, IReadOnlyCollection<long>)> sets = [(FactEntity, [fact.Id])];
            var rows = await ChangeLogReader.RowsForAsync(conn, sets, beforeSeq, first + 1, c).ConfigureAwait(false);
            var total = await ChangeLogReader.CountForAsync(conn, sets, c).ConfigureAwait(false);
            var items = rows.Take(first).Select(row =>
            {
                using var after = JsonDocument.Parse(row.After);
                return new FactHistoryItem(row.Seq, row.Op, new FactProvenance(row.At, row.Agent, row.Session),
                    FactDiffs(row.Changed, after.RootElement),
                    row.EntityId);
            }).ToList();
            return new FactHistoryPage(items, rows.Count > first, total);
        }, ct);
    }

    public Task<FactChain> FactChainAsync(FactRef r, int cap, CancellationToken ct)
    {
        if (cap is < 1 or > MaxChainCap)
            throw new RefusedException($"cap {cap} is outside 1..{MaxChainCap}");
        return ReadAsync(async (db, c) =>
        {
            var fact = await FactAsync(db, r, c).ConfigureAwait(false);
            var seen = new HashSet<long> { fact.Id };
            // backwards by SupersedesId, nearest first; one past the cap tells whether it capped
            var older = new List<Fact>();
            for (var cur = fact; cur.SupersedesId is { } prev && older.Count <= cap && seen.Add(prev);)
            {
                if (await db.Facts.AsNoTracking().SingleOrDefaultAsync(f => f.Id == prev, c)
                        .ConfigureAwait(false) is not { } p)
                    break;
                older.Add(p);
                cur = p;
            }

            // forwards: the fact that supersedes it (the SupersedesId index), and a fact it was merged into as the last
            var newer = new List<Fact>();
            for (var cur = fact; newer.Count <= cap;)
            {
                var next = cur.MergedIntoId is { } merged
                    ? await db.Facts.AsNoTracking().SingleOrDefaultAsync(f => f.Id == merged, c).ConfigureAwait(false)
                    : await db.Facts.AsNoTracking().Where(f => f.SupersedesId == cur.Id).OrderBy(f => f.Id)
                        .FirstOrDefaultAsync(c).ConfigureAwait(false);
                if (next is null || !seen.Add(next.Id))
                    break;
                newer.Add(next);
                if (cur.MergedIntoId is not null)
                    break;
                cur = next;
            }

            var capped = older.Count > cap || newer.Count > cap;
            var olderViews = new List<FactView>();
            foreach (var f in older.Take(cap).Reverse())
                olderViews.Add(await ViewAsync(db, f, c).ConfigureAwait(false));
            var newerViews = new List<FactView>();
            foreach (var f in newer.Take(cap))
                newerViews.Add(await ViewAsync(db, f, c).ConfigureAwait(false));
            return new FactChain(olderViews, newerViews, capped);
        }, ct);
    }

    public Task<ChangedFactIds> ChangedFactIdsAsync(long afterSeq, long untilSeq, int cap, CancellationToken ct)
    {
        if (cap is < 1 or > MaxChangedCap)
            throw new RefusedException($"cap {cap} is outside 1..{MaxChangedCap}");
        if (afterSeq < 0 || untilSeq < afterSeq)
            throw new RefusedException($"the range ({afterSeq}, {untilSeq}] is not a change-log range");
        return ReadAsync(async (db, c) =>
        {
            var conn = Connection(db);
            var ids = new SortedSet<long>();
            string[] entities = [FactEntity, CardFactEntity, ConflictEntity];
            for (var pos = afterSeq; ;)
            {
                var rows = await ChangeLogReader.BetweenAsync(conn, pos, untilSeq, entities, ChangedBatch, c)
                    .ConfigureAwait(false);
                foreach (var row in rows)
                {
                    var touched = TouchedFacts(row);
                    // the first row always lands, so a reader that continues from UntilSeq always moves on
                    if (ids.Count > 0 && ids.Count + touched.Count(id => !ids.Contains(id)) > cap)
                        return new ChangedFactIds([.. ids], pos, true);
                    ids.UnionWith(touched);
                    pos = row.Seq;
                }

                if (rows.Count < ChangedBatch)
                    return new ChangedFactIds([.. ids], untilSeq, false);
            }
        }, ct);
    }

    public Task RetireFactAsync(FactRef r, string? reason, long expectedRevision, ChangeContext ctx,
        CancellationToken ct)
    {
        return RetireAsync(r, reason, expectedRevision, ctx, ct);
    }

    public async Task<FactView?> ResolveConflictAsync(long conflictId, ConflictChoice choice, long expectedRevision,
        ChangeContext ctx, CancellationToken ct)
    {
        if (!Enum.IsDefined(choice))
            throw new RefusedException($"{choice} is not a ConflictChoice");
        var orgs = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        return await WriteAsync(ctx, async (db, now, c) =>
        {
            var conflict = await db.Conflicts.SingleOrDefaultAsync(x => x.Id == conflictId, c).ConfigureAwait(false)
                           ?? throw new NotFoundException($"conflict {conflictId} does not exist");
            if (conflict.Revision != expectedRevision)
                throw new ConcurrencyConflictException(ConflictEntity, conflict.Id, currentRevision: conflict.Revision);
            if (conflict.ResolvedAt is not null)
                throw new RefusedException($"conflict {conflictId} is already resolved");
            FactView? result = null;
            switch (conflict.HubFactId, conflict.FileFactId, choice)
            {
                case (_, _, ConflictChoice.KeepFile):
                    if (conflict.FileFactId is { } kept)
                        result = await ViewAsync(db, await FactAsync(db, new FactRef(kept), c).ConfigureAwait(false), c)
                            .ConfigureAwait(false);
                    break;
                case (null, null, _):
                    throw new RefusedException($"conflict {conflictId} is a notice: mark it reviewed");
                case (_, null, _):
                    throw new RefusedException("the file dropped this fact: add it again in the file");
                case ({ } hubId, { } fileId, ConflictChoice.UseDatabase):
                    {
                        await RequireHubCardAsync(db, conflict.CardId, c).ConfigureAwait(false);
                        // the retired hub row's own fields, never HubText: that joins text, why and how and cannot be split
                        var hub = await FactAsync(db, new FactRef(hubId), c).ConfigureAwait(false);
                        var file = await FactAsync(db, new FactRef(fileId), c).ConfigureAwait(false);
                        var fileRef = new FactRef(file.Id);
                        if (file.ValidTo is not null)
                            throw new RefusedException($"{fileRef} is retired: nothing stands to take the database edit");
                        if (Same(hub.Text, file.Text) && Same(hub.Why, file.Why) && Same(hub.HowToApply, file.HowToApply))
                        {
                            result = await ViewAsync(db, file, c).ConfigureAwait(false);
                            break;
                        }

                        ValidText(hub.Text);
                        await RefuseShadowAsync(db, await CardIdsAsync(db, file.Id, c).ConfigureAwait(false),
                            fileRef.ToString(), c).ConfigureAwait(false);
                        var next = await SupersedeAsync(db, file, hub.Text, hub.Why, hub.HowToApply, file.Kind,
                            file.CheckId, file.CheckArgs, (file.TriggerTool, file.TriggerMatch, file.TriggerSubagents),
                            file.ExpiresAt, ctx, now, orgs,
                            fileRef.ToString(), c).ConfigureAwait(false);
                        if (FaultAfterSupersede is { } fault)
                            await fault().ConfigureAwait(false);
                        result = await ViewAsync(db, next, c).ConfigureAwait(false);
                        break;
                    }
                case (null, { } fileId, ConflictChoice.RetireAgain):
                    await RequireHubCardAsync(db, conflict.CardId, c).ConfigureAwait(false);
                    await RetireInAsync(db, await FactAsync(db, new FactRef(fileId), c).ConfigureAwait(false),
                        $"retired again over the file edit (conflict {conflictId.ToString(CultureInfo.InvariantCulture)})",
                        now, orgs, c).ConfigureAwait(false);
                    break;
                case (null, _, ConflictChoice.UseDatabase):
                    throw new RefusedException("the hub had retired this fact: keep the file edit or retire it again");
                default:
                    throw new RefusedException(
                        "the hub did not retire this fact: keep the file edit or use the database edit");
            }

            conflict.ResolvedAt = now;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return result;
        }, ct).ConfigureAwait(false);
    }

    public async Task DismissSimilarAsync(FactRef a, FactRef b, ChangeContext ctx, CancellationToken ct)
    {
        if (a.Id == b.Id)
            throw new RefusedException($"{a} cannot be kept apart from itself");
        var (lo, hi) = a.Id < b.Id ? (a.Id, b.Id) : (b.Id, a.Id);
        var orgs = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        await WriteAsync(ctx, async (db, now, c) =>
        {
            var first = await FactAsync(db, new FactRef(lo), c).ConfigureAwait(false);
            var second = await FactAsync(db, new FactRef(hi), c).ConfigureAwait(false);
            if (await db.SimilarDismissals.AnyAsync(x => x.FactA == lo && x.FactB == hi, c).ConfigureAwait(false))
                return 0;
            db.SimilarDismissals.Add(new SimilarDismissal
            { FactA = lo, FactB = hi, OrgId = Strictest(first.OrgId, second.OrgId, orgs), At = now });
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 1;
        }, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<(long A, long B)>> DismissedPairsAsync(IReadOnlyList<(long A, long B)> pairs,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        if (pairs.Count > MaxDismissedPairs)
            throw new RefusedException($"{pairs.Count} pairs are more than {MaxDismissedPairs}");
        if (pairs.Count == 0)
            return [];

        static (long, long) Key((long A, long B) p)
        {
            return p.A < p.B ? (p.A, p.B) : (p.B, p.A);
        }

        var keys = pairs.Select(Key).ToList();
        var los = keys.Select(k => k.Item1).Distinct().ToList();
        var his = keys.Select(k => k.Item2).Distinct().ToList();
        var kept = await ReadAsync(async (db, c) => (await db.SimilarDismissals
                .Where(x => los.Contains(x.FactA) && his.Contains(x.FactB))
                .Select(x => new { x.FactA, x.FactB }).ToListAsync(c).ConfigureAwait(false))
            .Select(x => (x.FactA, x.FactB))
            .ToHashSet(), ct).ConfigureAwait(false);
        return [.. pairs.Where(p => kept.Contains(Key(p)))];
    }

    /// <summary>
    ///     Refuses a resolution that writes a card whose file is still the truth (D92): only a card the hub owns takes
    ///     it.
    /// </summary>
    private static async Task RequireHubCardAsync(MemoryDbContext db, long cardId, CancellationToken c)
    {
        if (await CardOwnership.OfAsync(db, cardId, c).ConfigureAwait(false) == CardOwner.Hub)
            return;
        var path = await db.Cards.Where(x => x.Id == cardId).Select(x => x.RealPath).SingleAsync(c)
            .ConfigureAwait(false);
        throw new RefusedException($"the file is still the truth of {path}: switch its directory first");
    }

    /// <summary>The facts a change-log row names: a fact, its predecessor and merge target, a card position's facts, a conflict's two sides.</summary>
    private static List<long> TouchedFacts(ChangeRow row)
    {
        var ids = new List<long>();
        using var after = JsonDocument.Parse(row.After);
        var a = after.RootElement;

        void Add(JsonElement e, string field)
        {
            if (e.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number)
                ids.Add(v.GetInt64());
        }

        if (row.Entity == FactEntity)
        {
            ids.Add(row.EntityId);
            Add(a, "supersedesId");
            Add(a, "mergedIntoId");
        }
        else if (row.Entity == CardFactEntity)
        {
            Add(a, "factId");
            if (row.Changed is { } changed)
            {
                using var doc = JsonDocument.Parse(changed);
                foreach (var change in doc.RootElement.EnumerateArray())
                    if (change.GetProperty("f").GetString() == "factId")
                        Add(change, "old");
            }
        }
        else
        {
            Add(a, "hubFactId");
            Add(a, "fileFactId");
        }

        return ids;
    }

    private static IReadOnlyList<FactFieldDiff> FactDiffs(string? changed, JsonElement after)
    {
        if (changed is null)
            return [];
        using var doc = JsonDocument.Parse(changed);
        var diffs = new List<FactFieldDiff>();
        foreach (var change in doc.RootElement.EnumerateArray())
        {
            var field = change.GetProperty("f").GetString()!;
            if (HiddenFactFields.Contains(field))
                continue;
            change.TryGetProperty("old", out var old);
            after.TryGetProperty(field, out var now);
            diffs.Add(new FactFieldDiff(field, Printed(field, old), Printed(field, now)));
        }

        return diffs;

        static string? Printed(string field, JsonElement v)
        {
            return v.ValueKind switch
            {
                JsonValueKind.Undefined or JsonValueKind.Null => null,
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number when FactInstantFields.Contains(field) =>
                    DateTimeOffset.FromUnixTimeMilliseconds(v.GetInt64())
                        .ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                _ => v.GetRawText()
            };
        }
    }
}