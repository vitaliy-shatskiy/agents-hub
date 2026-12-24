using System.Buffers.Binary;
using System.Security.Cryptography;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentsHub.Memory.Push;

/// <summary>Facts pushed on events (D98): linked facts, word matches, rule triggers and the nearest fact by meaning.</summary>
/// <remarks>
/// <para>Linked facts are within 2 graph hops of a touched path or task, ranked by distance, freshness, usage and newest wording.
/// A word match is pushed only when the fact holds at least half of the prompt's words, at most one a turn; the next ones are only
/// hinted by title. The meaning fact comes last and never displaces another.</para>
/// <para>Scope is that of a fact search; a fact goes to a session once per epoch. What is cut or left out is named after the table.</para>
/// <para>A call cancelled before its commit records nothing. For a caller that acknowledges, the push is held in memory until
/// confirmed; an unconfirmed one is dropped and its facts may repeat, which is cheaper than a fact the session never saw.</para>
/// </remarks>
public sealed partial class FactPushService(
    HubWriter writer,
    HubReader reader,
    IMemoryService memory,
    IGraphService graph,
    IUbtService ubt,
    PushBudget? budget = null,
    TimeProvider? time = null,
    IFactMeaning? meaning = null,
    double meaningThreshold = FactPushService.DefaultMeaningThreshold,
    ILogger<FactPushService>? log = null,
    TriggerLimits? triggerLimits = null) : IFactPush
{
    /// <summary>The default of <c>Memory:Push:MeaningThreshold</c>.</summary>
    public const double DefaultMeaningThreshold = 0.5;

    public const string AnchorPath = "path",
        AnchorTask = "task",
        AnchorWord = "word",
        AnchorMeaning = "meaning",
        AnchorTrigger = "trigger";

    /// <summary>Words of the prompt a fact must hold to count; a pushed word fact also holds at least half of them.</summary>
    public const int MatchWords = 3;

    /// <summary>A fact sent this often and never named ranks last among equals.</summary>
    public const int IgnoredAfter = 5;

    public const int HintFacts = 2;

    /// <summary>The goal is given back every this many turns.</summary>
    public const int GoalEvery = 10;

    private const int Hops = 2;
    private const int CutAt = 200;
    private const int TitleAt = 60;
    private const int HintWords = 4;
    private const int MoreIds = 2;
    private const int MinWordLength = 4;
    private const int MaxWords = 12;
    private const int MaxPromptChars = 4000; // as much of the prompt as the hook reads for its words

    private const int
        MaxLinked = 10; // the call's facts, the ones its note can name and one more: a fact past those is never shown

    private const int ChunkSize = 50; // FactsInScopeAsync and SearchFactsAsync take at most 50
    private const int NeighborLimit = 200;
    private const string StalePrefix = "check: ";
    private const string GoalPrefix = "goal: "; // as the hooks print the goal line
    private const string Ellipsis = "…";
    private const string Show = " - aghub fact show <id>";

    private const string FactsTable = "facts";

    /// <summary>A pack's budget when none is given, and the most it may take, in characters.</summary>
    public const int PackChars = 2000, MaxPackChars = 20000;

    public const int MaxPackFacts = 20;

    /// <summary>The pack anchors for a fact the brief named or find ranked.</summary>
    public const string AnchorFact = "fact", AnchorFind = "find";

    /// <summary>How long a push waits for its acknowledgement; the hook's run is far shorter.</summary>
    public static readonly TimeSpan HeldFor = TimeSpan.FromSeconds(2);

    /// <summary>How long a push waits for the query embedding.</summary>
    public static readonly TimeSpan MeaningWait = TimeSpan.FromSeconds(1);

    /// <summary>All rule matching of one tool call; past it the rest do not fire.</summary>
    public static readonly TimeSpan MatchBudget = TimeSpan.FromMilliseconds(50);

    private static readonly string[] Fields = ["id", "text", "why"];
    private static readonly string[] Walk = [EdgeKinds.Cites, EdgeKinds.Holds, EdgeKinds.LinksTo];
    private static readonly char[] Punctuation = [.. ".,;:!?\"'()[]{}<>«»“”‘’`".ToCharArray()];

    private static readonly string[] PackFields = ["id", "class", "text", "why"];

    private readonly PushBudget _budget = budget ?? PushBudget.Default;
    private readonly Dictionary<long, HeldPush> _held = [];
    private readonly ILogger _log = log ?? NullLogger<FactPushService>.Instance;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TriggerLimits _triggerLimits = triggerLimits ?? TriggerLimits.Default;
    private readonly FactTriggers _triggers = new(triggerLimits);

    public bool Delivered(string sessionKey, long pushId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        lock (_held)
        {
            // sweep first: an acknowledgement past HeldFor is lost, another push may have sent the facts again
            HeldOf(sessionKey);
            if (!_held.TryGetValue(pushId, out var h) || !string.Equals(h.SessionKey, sessionKey, StringComparison.Ordinal))
                return false;
            h.Delivered = true;
            return true;
        }
    }

    public async Task<int> RecordAsync(string sessionKey, long pushId, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        HeldPush? h;
        lock (_held)
        {
            h = _held.TryGetValue(pushId, out var found) && string.Equals(found.SessionKey, sessionKey, StringComparison.Ordinal) &&
                found is { Delivered: true, Recording: false }
                ? found
                : null;
            if (h is null)
                return 0;
            h.Recording = true;
        }

        try
        {
            return await writer.WriteAsync(ctx, async (s, c) =>
            {
                var db = s.Db<MemoryDbContext>();
                var turn = await TurnAsync(db, sessionKey, c).ConfigureAwait(false);
                var sent = (await db.PushedFacts.Where(p => p.SessionKey == sessionKey && p.Epoch == h.Epoch)
                    .Select(p => p.FactId).ToListAsync(c).ConfigureAwait(false)).ToHashSet();
                var told = (await db.HintedFacts.Where(x => x.SessionKey == sessionKey && x.Epoch == h.Epoch)
                    .Select(x => x.FactId).ToListAsync(c).ConfigureAwait(false)).ToHashSet();
                var facts = h.Facts.Where(f => !sent.Contains(f.FactId)).ToList();
                await AddRowsAsync(db, sessionKey, h.Turn, h.Epoch, facts, [.. h.Hints.Where(id => !told.Contains(id))],
                    s.Now, c).ConfigureAwait(false);
                // a late acknowledgement belongs to a finished turn and is not counted in this one; a pack has its own budget
                if (turn.Turn == h.Turn && !h.Pack)
                {
                    turn.FactsSent += facts.Count;
                    turn.CharsSent += h.Chars;
                }

                // the goal line was printed: no longer owed
                if (h.Goal)
                    turn.GoalOwed = false;
                await db.SaveChangesAsync(c).ConfigureAwait(false);
                return facts.Count;
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            // written or failed: from here the rows are the truth
            lock (_held)
            {
                _held.Remove(pushId);
            }
        }
    }

    public Task<int> NextTurnAsync(string sessionKey, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        return writer.WriteAsync(ctx, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            var turn = await TurnAsync(db, sessionKey, c).ConfigureAwait(false);
            turn.Turn++;
            turn.FactsSent = 0;
            turn.CharsSent = 0;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return turn.Turn;
        }, ct);
    }

    public async Task<int> NewEpochAsync(string sessionKey, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        return await writer.WriteAsync(ctx, async (s, c) =>
        {
            // a push is held inside the writer step, so none of this session's can slip in between
            lock (_held)
            {
                foreach (var (id, _) in _held.Where(x => string.Equals(x.Value.SessionKey, sessionKey, StringComparison.Ordinal)).ToList())
                    _held.Remove(id);
            }

            var db = s.Db<MemoryDbContext>();
            var turn = await TurnAsync(db, sessionKey, c).ConfigureAwait(false);
            turn.Epoch++;
            // the new context has had nothing yet: the turn's budget starts over
            turn.FactsSent = 0;
            turn.CharsSent = 0;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return turn.Epoch;
        }, ct).ConfigureAwait(false);
    }

    public async Task<int> UsedAsync(string sessionKey, IReadOnlyList<long> factIds, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        ArgumentNullException.ThrowIfNull(factIds);
        var ids = factIds.Distinct().ToList();
        // a read first: naming a fact that was never sent to the session (most `fact show` calls) takes no writer turn
        if (ids.Count == 0 || !await reader.ReadAsync<MemoryDbContext, bool>(async (db, c) =>
                    await db.PushedFacts
                        .AnyAsync(p => p.SessionKey == sessionKey && ids.Contains(p.FactId) && p.ReferencedAt == null,
                            c).ConfigureAwait(false)
                    || await db.HintedFacts
                        .AnyAsync(h => h.SessionKey == sessionKey && ids.Contains(h.FactId) && h.ReferencedAt == null,
                            c).ConfigureAwait(false),
                ct).ConfigureAwait(false))
            return 0;
        return await writer.WriteAsync(ctx, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            var marked = await MarkUsedAsync(db, sessionKey, ids, s.Now, c).ConfigureAwait(false);
            if (marked > 0)
                await db.SaveChangesAsync(c).ConfigureAwait(false);
            return marked;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Holds a push for its acknowledgement; returns the id the caller names. Called inside the push's writer step.</summary>
    private long Hold(string sessionKey, int turn, int epoch,
        IReadOnlyList<(long FactId, string Anchor, bool Cut, bool Check)> facts, IReadOnlyList<long> hints, int chars,
        bool goal, bool pack = false)
    {
        lock (_held)
        {
            // random, not a counter: an acknowledgement from before a restart must not name another session's push
            long pushId;
            do
            {
                pushId = BinaryPrimitives.ReadInt64LittleEndian(RandomNumberGenerator.GetBytes(8)) & long.MaxValue;
            } while (pushId == 0 || _held.ContainsKey(pushId));

            _held[pushId] = new HeldPush(sessionKey, turn, epoch, facts, hints, chars, _time.GetUtcNow() + HeldFor,
                goal, pack);
            return pushId;
        }
    }

    /// <summary>The characters the goal line takes of a hook call's output: <c>goal: text</c> and its line end.</summary>
    private static int GoalChars(string? goal)
    {
        return goal is null ? 0 : GoalPrefix.Length + goal.Length + 1;
    }

    /// <summary>Drops expired pushes of every session first. Called under the lock.</summary>
    private List<HeldPush> HeldOf(string sessionKey)
    {
        var now = _time.GetUtcNow();
        foreach (var (id, _) in _held.Where(x => !x.Value.Delivered && x.Value.Until <= now).ToList())
            _held.Remove(id);
        return [.. _held.Values.Where(h => string.Equals(h.SessionKey, sessionKey, StringComparison.Ordinal))];
    }

    private (HashSet<long> Facts, HashSet<long> Hints) HeldIds(string sessionKey)
    {
        lock (_held)
        {
            var held = HeldOf(sessionKey);
            return ([.. held.SelectMany(h => h.Facts).Select(f => f.FactId)], [.. held.SelectMany(h => h.Hints)]);
        }
    }

    /// <summary>Adds the pushed and hinted rows and counts them in the facts' usage. The caller saves.</summary>
    private static async Task AddRowsAsync(MemoryDbContext db, string sessionKey, int turn, int epoch,
        IReadOnlyList<(long FactId, string Anchor, bool Cut, bool Check)> facts,
        IReadOnlyList<long> hints, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var (factId, anchor, cut, check) in facts)
        {
            db.PushedFacts.Add(new PushedFact
            {
                SessionKey = sessionKey, FactId = factId, Turn = turn, Epoch = epoch, PushedAt = now, Anchor = anchor
            });
            var usage = await UsageRowAsync(db, factId, ct).ConfigureAwait(false);
            usage.PushCount++;
            if (cut)
                usage.CutCount++;
            // a fact shown as check: is not in use as current and must not restart its aging
            if (!check)
                usage.LastPushedAt = now;
        }

        foreach (var factId in hints)
        {
            db.HintedFacts.Add(new HintedFact
            { SessionKey = sessionKey, FactId = factId, Turn = turn, Epoch = epoch, HintedAt = now });
            (await UsageRowAsync(db, factId, ct).ConfigureAwait(false)).HintCount++;
        }
    }

    /// <summary>
    ///     The line after the table: the rows that lost text (<c>cut</c>) and up to <see cref="MoreIds" /> facts left out
    ///     (<c>more</c>), ending with the command that prints a fact whole; empty when there is neither.
    /// </summary>
    private static string Note(IReadOnlyList<string> cut, IReadOnlyList<string> left)
    {
        if (cut.Count == 0 && left.Count == 0)
            return "";
        var parts = new List<string>(2);
        if (cut.Count > 0)
            parts.Add("cut: " + string.Join(' ', cut));
        if (left.Count > 0)
            parts.Add("more: " + string.Join(' ', left.Take(MoreIds)));
        return string.Join("; ", parts) + Show + "\n";
    }

    /// <summary>
    ///     The find hint: one line naming the facts by id and title, the command that prints one whole, and a find of the
    ///     prompt's telling words.
    /// </summary>
    private static string Hint(IReadOnlyList<Candidate> facts, IReadOnlyList<string> telling)
    {
        var find = string.Join(' ',
            telling.Take(HintWords).Select(w => w.Replace("\"", "", StringComparison.Ordinal))
                .Where(w => w.Length > 0));
        return "memory: " + string.Join("; ", facts.Select(x => $"{x.Fact.DisplayId} \"{Title(x)}\"")) + Show
               + (find.Length > 0 ? $", aghub find \"{find}\"" : "") + "\n";
    }

    /// <summary>
    ///     A fact in a few words: its text on one line, at most <see cref="TitleAt" /> characters, <c>check: </c> first when
    ///     stale
    ///     or aged.
    /// </summary>
    private static string Title(Candidate x)
    {
        return Clip(string.Join(' ',
                ((x.Check ? StalePrefix : "") + x.Fact.Text).Split((char[]?)null,
                    StringSplitOptions.RemoveEmptyEntries))
            .Replace('"', '\''), TitleAt);
    }

    /// <summary>The usage row, created at zero; also finds rows added by this write.</summary>
    private static async Task<FactUsage> UsageRowAsync(MemoryDbContext db, long factId, CancellationToken ct)
    {
        return await db.FactUsages.FindAsync([factId], ct).ConfigureAwait(false) ??
               db.FactUsages.Add(new FactUsage { FactId = factId }).Entity;
    }

    /// <summary>
    ///     Marks the session's pushed and hinted rows of these facts referenced, once each, and counts one use per fact;
    ///     returns
    ///     the facts marked. The caller saves.
    /// </summary>
    private static async Task<int> MarkUsedAsync(MemoryDbContext db, string sessionKey, IReadOnlyList<long> factIds,
        DateTimeOffset now, CancellationToken ct)
    {
        if (factIds.Count == 0)
            return 0;
        var pushed = await db.PushedFacts
            .Where(p => p.SessionKey == sessionKey && factIds.Contains(p.FactId) && p.ReferencedAt == null)
            .ToListAsync(ct).ConfigureAwait(false);
        var hinted = await db.HintedFacts
            .Where(h => h.SessionKey == sessionKey && factIds.Contains(h.FactId) && h.ReferencedAt == null)
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var p in pushed)
            p.ReferencedAt = now;
        foreach (var h in hinted)
            h.ReferencedAt = now;
        var marked = pushed.Select(p => p.FactId).Concat(hinted.Select(h => h.FactId)).Distinct().ToList();
        foreach (var id in marked)
        {
            var usage = await UsageRowAsync(db, id, ct).ConfigureAwait(false);
            usage.UseCount++;
            usage.LastUsedAt = now;
        }

        return marked.Count;
    }

    /// <summary>0 for a session with no turn yet.</summary>
    private static async Task<int> EpochAsync(MemoryDbContext db, string sessionKey, CancellationToken ct)
    {
        return await db.PushTurns.Where(t => t.SessionKey == sessionKey).Select(t => (int?)t.Epoch)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false) ?? 0;
    }

    /// <summary>A subagent's push key is <c>session/agent_id</c>; a session id has no <c>/</c>.</summary>
    private static bool IsSubagent(string sessionKey)
    {
        return sessionKey.Contains('/', StringComparison.Ordinal);
    }

    private static async Task<PushTurn> TurnAsync(MemoryDbContext db, string sessionKey, CancellationToken ct)
    {
        return await db.PushTurns.FirstOrDefaultAsync(t => t.SessionKey == sessionKey, ct).ConfigureAwait(false)
               ?? db.PushTurns.Add(new PushTurn { SessionKey = sessionKey }).Entity;
    }

    private async Task<Dictionary<long, FactUsage>> UsageAsync(IReadOnlyCollection<long> factIds, CancellationToken ct)
    {
        return factIds.Count == 0
            ? []
            : await reader.ReadAsync<MemoryDbContext, Dictionary<long, FactUsage>>(async (db, c) =>
            {
                var rows = new Dictionary<long, FactUsage>();
                foreach (var chunk in factIds.Chunk(ChunkSize))
                    foreach (var u in await db.FactUsages.AsNoTracking().Where(u => chunk.Contains(u.FactId)).ToListAsync(c)
                                 .ConfigureAwait(false))
                        rows[u.FactId] = u;
                return rows;
            }, ct).ConfigureAwait(false);
    }

    /// <summary>Only sends that gave a reason to open the fact count (hinted or cut): a fact pushed whole needs no <c>fact show</c>.</summary>
    private static bool Ignored(FactUsage? u)
    {
        return u is { UseCount: 0 } && u.HintCount + u.CutCount >= IgnoredAfter;
    }

    /// <summary>When a session last named the fact after it was sent; the earliest time for one never named.</summary>
    private static DateTimeOffset LastUsed(FactUsage? u)
    {
        return u?.LastUsedAt ?? DateTimeOffset.MinValue;
    }

    /// <summary>A held push: what to record once the caller confirms it.</summary>
    /// <param name="Goal">The reply carries the goal line, owed until recorded.</param>
    /// <param name="Pack">A pack, not counted in the turn's budget.</param>
    private sealed record HeldPush(
        string SessionKey,
        int Turn,
        int Epoch,
        IReadOnlyList<(long FactId, string Anchor, bool Cut, bool Check)> Facts,
        IReadOnlyList<long> Hints,
        int Chars,
        DateTimeOffset Until,
        bool Goal = false,
        bool Pack = false)
    {
        public bool Delivered { get; set; }

        public bool Recording { get; set; }
    }

    private sealed record Candidate(FactView Fact, string Text, string? Why, string Anchor, bool Cut, bool Check);

    private sealed record WordHits(
        IReadOnlyList<(FactHit Hit, int Words)> Matches,
        int Terms,
        IReadOnlyList<string> Telling)
    {
        public static WordHits None { get; } = new([], 0, []);
    }
}
