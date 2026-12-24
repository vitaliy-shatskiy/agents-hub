using AgentsHub.Formats;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Push;

/// <summary>What goes out on a call, cut to the call's and the turn's budgets.</summary>
public sealed partial class FactPushService
{
    public async Task<PushResult> PushAsync(PushQuery query, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (string.IsNullOrWhiteSpace(query.SessionKey))
            throw new ArgumentException("the session key is empty", nameof(query));
        try
        {
            return await PushOrCancelAsync(query, ctx, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (query is { StartsTurn: true, GoalReplaces: true })
        {
            // a /goal is kept even when the hook gave up on the push before its commit: written in a step the call's token cannot cancel
            await writer.WriteAsync(ctx, (s, c) => ReplaceGoalAsync(s, query, c), CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
    }

    private async Task<PushResult> PushOrCancelAsync(PushQuery query, ChangeContext ctx, CancellationToken ct)
    {
        var fired = await FiredForAsync(query, ct).ConfigureAwait(false);
        if (fired is null)
            return new PushResult("", [], false);
        var offer = await OfferAsync(query, fired, ct).ConfigureAwait(false);
        var refs = (query.FactRefs ?? []).Distinct().ToList();
        if (offer.IsEmpty && !query.StartsTurn)
            return new PushResult("", [], false);
        return await writer.WriteAsync(ctx, (s, c) => PushStepAsync(s, query, offer, refs, c), ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The rules the tool call fires; null when the push is for the tool call alone and has nothing new. Triggers are read first, so
    /// a call that fires none costs one indexed read.
    /// </summary>
    private async Task<List<long>?> FiredForAsync(PushQuery query, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(query.Tool))
            return [];
        List<long> fired =
        [
            .. await FiredAsync(query.Tool, query.ToolInput ?? "", IsSubagent(query.SessionKey), ct)
                .ConfigureAwait(false)
        ];
        if (!ToolOnly(query))
            return fired;
        // a rule that keeps firing in a session already shown it needs no other read
        if (fired.Count > 0)
        {
            var shown = await reader.ReadAsync<MemoryDbContext, List<long>>(async (db, c) =>
            {
                var epoch = await EpochAsync(db, query.SessionKey, c).ConfigureAwait(false);
                return await db.PushedFacts
                    .Where(p => p.SessionKey == query.SessionKey && p.Epoch == epoch && fired.Contains(p.FactId))
                    .Select(p => p.FactId)
                    .ToListAsync(c).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
            shown.AddRange(HeldIds(query.SessionKey).Facts);
            fired = [.. fired.Except(shown)];
        }

        return fired.Count == 0 ? null : fired;
    }

    private async Task<Offer> OfferAsync(PushQuery query, List<long> fired, CancellationToken ct)
    {
        var project = string.IsNullOrWhiteSpace(query.ProjectDirectory)
            ? null
            : await ubt.ProjectForPathAsync(query.ProjectDirectory, ct).ConfigureAwait(false);
        var personal = project is null
            ? (await ubt.OrgsAsync(ct).ConfigureAwait(false)).Where(o => o.DataClass == DataClass.Personal)
            .Select(o => o.Id).ToHashSet()
            : null;
        // the push by meaning: its query embedding runs beside the reads below
        var nearest = NearestAsync(query, project, ct);
        // at the next prompt, whatever an earlier hook never acknowledged may go out again
        if (query.StartsTurn)
            DropUnacknowledged(query.SessionKey);
        var (already, hinted, firstPush) = await SentSoFarAsync(query, ct).ConfigureAwait(false);

        // the personal filter runs before the cut, so work facts never use up a personal session's slots
        var triggered = await TriggeredAsync([.. fired.Where(id => !already.Contains(id))], project?.Id, personal, ct)
            .ConfigureAwait(false);
        var (linkedHits, anchors) = await LinkedAsync(query, project?.Id, ct).ConfigureAwait(false);
        var linked = await CandidatesAsync(
            [.. linkedHits.Where(h => !already.Contains(h.Id) && triggered.All(t => t.Fact.Id != h.Id))], personal,
            Math.Min(MaxLinked, _budget.FactsPerCall + MoreIds + 1), id => anchors[id], ct).ConfigureAwait(false);
        var words = firstPush
            ? await WordHitsAsync(query.Words ?? [], project?.Id, ct).ConfigureAwait(false)
            : WordHits.None;
        var free = words.Matches.Where(m => !already.Contains(m.Hit.Id) && linked.All(l => l.Fact.Id != m.Hit.Id))
            .ToList();
        var worded = await CandidatesAsync([.. free.Where(m => m.Words * 2 >= words.Terms).Select(m => m.Hit)],
            personal, 1, _ => AnchorWord, ct).ConfigureAwait(false);
        var hints = await CandidatesAsync(
            [
                .. free.Where(m => !hinted.Contains(m.Hit.Id) && worded.All(w => w.Fact.Id != m.Hit.Id))
                    .Select(m => m.Hit)
            ],
            personal, HintFacts, _ => AnchorWord, ct).ConfigureAwait(false);
        var meant = await nearest.ConfigureAwait(false) is { } near && !already.Contains(near)
            ? await CandidatesAsync(
                [.. await memory.FactsInScopeAsync([near], OrgScope.ForProject(project?.Id), ct).ConfigureAwait(false)],
                personal, 1, _ => AnchorMeaning, ct).ConfigureAwait(false)
            : [];
        return new Offer(triggered, linked, worded, hints, meant, words);
    }

    private void DropUnacknowledged(string sessionKey)
    {
        lock (_held)
        {
            foreach (var (id, _) in _held
                         .Where(x => string.Equals(x.Value.SessionKey, sessionKey, StringComparison.Ordinal) &&
                                     !x.Value.Delivered)
                         .ToList())
                _held.Remove(id);
        }
    }

    /// <summary>Facts and hints of the session's epoch, held pushes included, and whether this is the turn's first push.</summary>
    private async Task<(HashSet<long> Already, HashSet<long> Hinted, bool FirstPush)> SentSoFarAsync(PushQuery query,
        CancellationToken ct)
    {
        var (already, hinted, firstPush) = await reader
            .ReadAsync<MemoryDbContext, (HashSet<long>, HashSet<long>, bool)>(async (db, c) =>
            {
                var turn = await db.PushTurns.Where(t => t.SessionKey == query.SessionKey)
                    .Select(t => new { t.FactsSent, t.Epoch }).FirstOrDefaultAsync(c).ConfigureAwait(false);
                var epoch = turn?.Epoch ?? 0;
                var sent = await db.PushedFacts.Where(p => p.SessionKey == query.SessionKey && p.Epoch == epoch)
                    .Select(p => p.FactId).ToListAsync(c).ConfigureAwait(false);
                var told = await db.HintedFacts.Where(h => h.SessionKey == query.SessionKey && h.Epoch == epoch)
                    .Select(h => h.FactId).ToListAsync(c).ConfigureAwait(false);
                return (sent.ToHashSet(), told.ToHashSet(), query.StartsTurn || (turn?.FactsSent ?? 0) == 0);
            }, ct).ConfigureAwait(false);
        // a held push counts as sent while it waits for its acknowledgement
        var (heldFacts, heldHints) = HeldIds(query.SessionKey);
        already.UnionWith(heldFacts);
        hinted.UnionWith(heldHints);
        return (already, hinted, firstPush);
    }

    private async Task<PushResult> PushStepAsync(WriteScope s, PushQuery query, Offer offer, List<long> refs,
        CancellationToken c)
    {
        var db = s.Db<MemoryDbContext>();
        var turn = await TurnAsync(db, query.SessionKey, c).ConfigureAwait(false);
        // a push is held inside its writer step and the writer serialises, so this read is complete
        List<HeldPush> held;
        lock (_held)
        {
            held = HeldOf(query.SessionKey);
        }

        var goal = StartTurn(turn, query, held);
        // what the session names was sent earlier: mark it before this call's rows exist
        await MarkUsedAsync(db, query.SessionKey, refs, s.Now, c).ConfigureAwait(false);
        // a parallel push may have sent some meanwhile: this read is the current one
        var sent = (await db.PushedFacts.Where(p => p.SessionKey == query.SessionKey && p.Epoch == turn.Epoch)
            .Select(p => p.FactId).ToListAsync(c).ConfigureAwait(false)).ToHashSet();
        // and the pushes held for this session
        sent.UnionWith(held.SelectMany(h => h.Facts).Select(f => f.FactId));
        var factsSent = turn.FactsSent + held.Where(h => h.Turn == turn.Turn).Sum(h => h.Facts.Count);
        var charsSent = turn.CharsSent + held.Where(h => h.Turn == turn.Turn).Sum(h => h.Chars);
        var maxFacts = Math.Min(_budget.FactsPerCall, _budget.FactsPerTurn - factsSent);
        // the goal line is printed by the same hook call: its characters are the call's
        var goalChars = GoalChars(goal);
        var maxChars = Math.Min(_budget.CharsPerCall, _budget.CharsPerTurn - charsSent) - goalChars;
        var first = factsSent == 0;
        var (offered, close) = Offered(offer, sent, maxFacts, first);
        var fill = Fill(offered, close, maxFacts, maxChars);
        var text = fill.Text(maxChars);
        var (told, hint) = first && offer.Hints.Count > 0
            ? await HintAsync(db, query.SessionKey, turn.Epoch, held, offer, sent, fill.Chosen, maxChars - text.Length, c)
                .ConfigureAwait(false)
            : ([], "");
        var sending = new Sending(goal, goalChars, fill, told, text + hint);
        if ((fill.Chosen.Count == 0 && told.Count == 0) || (query.StartsTurn && c.IsCancellationRequested))
            return await EmptyPushAsync(db, query, turn, sending, c).ConfigureAwait(false);
        return await SendAsync(db, s.Now, query, turn, sending, c).ConfigureAwait(false);
    }

    /// <summary>Moves the turn on and sets or gives back the goal; returns the goal line this call prints, if any.</summary>
    /// <remarks>
    /// A plain prompt gives the goal only on the session's first recorded turn; <c>/goal</c> replaces it at any turn. It returns every
    /// <see cref="GoalEvery"/>th turn and is owed until acknowledged.
    /// </remarks>
    private static string? StartTurn(PushTurn turn, PushQuery query, List<HeldPush> held)
    {
        if (!query.StartsTurn)
        {
            if (turn.Turn == 0)
                turn.Turn = 1;
            return null;
        }

        // no turn was ever recorded: this prompt is the first
        var firstTurn = turn.Turn == 0;
        turn.Turn++;
        turn.FactsSent = 0;
        turn.CharsSent = 0;
        if (query.GoalReplaces || (!string.IsNullOrEmpty(query.Goal) && firstTurn && turn.Goal is null))
        {
            ReplaceGoal(turn, query);
            return null;
        }

        if (turn.Goal is null || (!turn.GoalOwed && turn.Turn % GoalEvery != 0) ||
            held.Any(h => h is { Goal: true, Delivered: true }))
            return null;
        turn.GoalOwed = true;
        return turn.Goal;
    }

    /// <summary>An empty goal (<c>/goal clear</c>) clears it.</summary>
    private static void ReplaceGoal(PushTurn turn, PushQuery query)
    {
        turn.Goal = string.IsNullOrEmpty(query.Goal) ? null : query.Goal;
        turn.GoalOwed = false;
    }

    /// <summary>A /goal of a cancelled push, written alone.</summary>
    private static async Task<int> ReplaceGoalAsync(WriteScope s, PushQuery query, CancellationToken c)
    {
        var db = s.Db<MemoryDbContext>();
        ReplaceGoal(await TurnAsync(db, query.SessionKey, c).ConfigureAwait(false), query);
        return await db.SaveChangesAsync(c).ConfigureAwait(false);
    }

    /// <summary>
    /// A fired rule first (it governs the call about to run), then linked facts; on the turn's first push the word fact takes the last
    /// slot and the meaning fact comes beyond the cap.
    /// </summary>
    private static (List<Candidate> Offered, Candidate? Close) Offered(Offer offer, HashSet<long> sent, int maxFacts,
        bool first)
    {
        var offered = offer.Triggered.Concat(offer.Linked).Where(x => !sent.Contains(x.Fact.Id)).ToList();
        if (!first)
            return (offered, null);
        var slot = Math.Clamp(maxFacts - 1, 0, offered.Count);
        if (offer.Worded.FirstOrDefault(x => !sent.Contains(x.Fact.Id)) is { } word)
            offered.Insert(slot, word);
        var close = offer.Meant.FirstOrDefault(x =>
            !sent.Contains(x.Fact.Id) && offered.All(o => o.Fact.Id != x.Fact.Id));
        if (close is not null)
            offered.Add(close);
        return (offered, close);
    }

    /// <summary>The rows that fit, reserving room for the note that names what was cut or left out.</summary>
    private static Filled Fill(List<Candidate> offered, Candidate? close, int maxFacts, int maxChars)
    {
        var f = new Filled();
        var widest = offered.Count == 0 ? "" : offered.MaxBy(x => x.Fact.DisplayId.Length)!.Fact.DisplayId;
        for (var i = 0; i < offered.Count; i++)
        {
            var x = offered[i];
            if (f.Rows.Count >= maxFacts && x != close)
            {
                f.Left.Add(x.Fact.DisplayId);
                continue;
            }

            IReadOnlyList<string> more = f.Left.Count > 0 || i == offered.Count - 1 ? f.Left : [widest];
            if (Fit(f, x, more, maxChars) is not { } fit)
            {
                f.Left.Add(x.Fact.DisplayId);
                continue;
            }

            f.Rows.Add(fit.Row);
            f.Chosen.Add(x);
            f.Table = fit.Table;
            if (fit.Cut)
                f.Cut.Add(x.Fact.DisplayId);
        }

        return f;
    }

    /// <summary>The row whole or without its why; null when neither fits.</summary>
    private static (IReadOnlyList<object?> Row, bool Cut, string Table)? Fit(Filled f, Candidate x,
        IReadOnlyList<string> more, int maxChars)
    {
        IReadOnlyList<object?> row = [x.Fact.DisplayId, x.Text, x.Why];
        var rowCut = x.Cut;
        var next = Toon.Table(FactsTable, Fields, [.. f.Rows, row]);
        if (TooLong(next, f.Cut, x, rowCut, more, maxChars) && x.Why is not null)
        {
            row = [x.Fact.DisplayId, x.Text, null];
            rowCut = true;
            next = Toon.Table(FactsTable, Fields, [.. f.Rows, row]);
        }

        return TooLong(next, f.Cut, x, rowCut, more, maxChars) ? null : (row, rowCut, next);
    }

    private static bool TooLong(string table, List<string> cut, Candidate x, bool rowCut, IReadOnlyList<string> more,
        int maxChars)
    {
        return table.Length + Note(rowCut ? [.. cut, x.Fact.DisplayId] : cut, more).Length > maxChars;
    }

    /// <summary>Both titles, or the best one when only that fits.</summary>
    private static async Task<(List<Candidate> Told, string Line)> HintAsync(MemoryDbContext db, string sessionKey,
        int epoch, List<HeldPush> held, Offer offer, HashSet<long> sent, List<Candidate> chosen, int room,
        CancellationToken c)
    {
        var known = (await db.HintedFacts.Where(h => h.SessionKey == sessionKey && h.Epoch == epoch)
            .Select(h => h.FactId).ToListAsync(c).ConfigureAwait(false)).ToHashSet();
        known.UnionWith(held.SelectMany(h => h.Hints));
        var pick = offer.Hints.Where(h =>
                !sent.Contains(h.Fact.Id) && !known.Contains(h.Fact.Id) && chosen.All(x => x.Fact.Id != h.Fact.Id))
            .ToList();
        var fit = Enumerable.Range(1, pick.Count).Reverse()
            .Select(n => (N: n, Line: Hint([.. pick.Take(n)], offer.Words.Telling)))
            .FirstOrDefault(x => x.Line.Length <= room);
        return fit.Line is null ? ([], "") : ([.. pick.Take(fit.N)], fit.Line);
    }

    /// <summary>A push that sends nothing starts no turn unless asked; a turn the hook gave up on is kept but records no unprinted fact.</summary>
    private async Task<PushResult> EmptyPushAsync(MemoryDbContext db, PushQuery query, PushTurn turn, Sending send,
        CancellationToken c)
    {
        var goal = send.Goal;
        long goalPush = 0;
        if (query.StartsTurn)
        {
            // the goal of a turn the hook gave up on was not printed: it stays owed
            if (c.IsCancellationRequested)
            {
                goal = null;
            }
            else if (goal is not null && !query.Acks)
            {
                turn.GoalOwed = false;
                turn.CharsSent += send.GoalLength;
            }

            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            // a goal line alone is acknowledged like facts
            if (goal is not null && query.Acks)
                goalPush = Hold(query.SessionKey, turn.Turn, turn.Epoch, [], [], send.GoalLength, true);
        }

        return new PushResult("", [], send.Taken.Truncated) { Goal = goal, PushId = goalPush };
    }

    /// <summary>Records the push now, or holds it until the caller confirms.</summary>
    private async Task<PushResult> SendAsync(MemoryDbContext db, DateTimeOffset now, PushQuery query, PushTurn turn,
        Sending send, CancellationToken c)
    {
        var chosen = send.Taken.Chosen;
        var facts = chosen.Select(x => (x.Fact.Id, x.Anchor, send.Taken.Cut.Contains(x.Fact.DisplayId), x.Check))
            .ToList();
        var hintIds = send.Told.Select(x => x.Fact.Id).ToList();
        long pushId = 0;
        c.ThrowIfCancellationRequested(); // the hook gave up: record nothing it did not print
        if (query.Acks)
        {
            // turn, goal and named facts are written now; sent facts and the goal line wait for the caller's confirmation
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            pushId = Hold(query.SessionKey, turn.Turn, turn.Epoch, facts, hintIds, send.Text.Length + send.GoalLength,
                send.Goal is not null);
        }
        else
        {
            await AddRowsAsync(db, query.SessionKey, turn.Turn, turn.Epoch, facts, hintIds, now, c)
                .ConfigureAwait(false);
            turn.FactsSent += chosen.Count;
            turn.CharsSent += send.Text.Length + send.GoalLength;
            if (send.Goal is not null)
                turn.GoalOwed = false;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
        }

        return new PushResult(send.Text, [.. chosen.Select(x => x.Fact.Id)], send.Taken.Truncated)
        { HintIds = hintIds, PushId = pushId, Goal = send.Goal };
    }

    private sealed record Offer(
        List<Candidate> Triggered,
        List<Candidate> Linked,
        List<Candidate> Worded,
        List<Candidate> Hints,
        List<Candidate> Meant,
        WordHits Words)
    {
        public bool IsEmpty => Triggered.Count == 0 && Linked.Count == 0 && Worded.Count == 0 && Hints.Count == 0 &&
                               Meant.Count == 0;
    }

    private sealed record Sending(string? Goal, int GoalLength, Filled Taken, List<Candidate> Told, string Text);

    private sealed class Filled
    {
        public List<IReadOnlyList<object?>> Rows { get; } = [];
        public List<Candidate> Chosen { get; } = [];
        public List<string> Cut { get; } = [];
        public List<string> Left { get; } = [];
        public string Table { get; set; } = "";
        public bool Truncated => Cut.Count > 0 || Left.Count > 0;

        /// <summary>The table and its note.</summary>
        public string Text(int maxChars)
        {
            if (Chosen.Count == 0)
                return "";
            var note = Note(Cut, Left);
            for (var n = Math.Min(Left.Count, MoreIds) - 1; n > 0 && Table.Length + note.Length > maxChars; n--)
                note = Note(Cut, [.. Left.Take(n)]);
            return Table + note;
        }
    }
}
