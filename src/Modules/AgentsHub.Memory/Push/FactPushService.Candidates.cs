using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Persistence;
using AgentsHub.Ubt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Memory.Push;

public sealed partial class FactPushService
{
    /// <summary>The facts linked to the query's paths and task ids, in push order, scoped, each with its anchor kind.</summary>
    private async Task<(IReadOnlyList<FactHit> Hits, Dictionary<long, string> Anchors)> LinkedAsync(PushQuery query,
        long? projectId, CancellationToken ct)
    {
        var starts = Starts(query);
        var hops = new Dictionary<long, int>();
        var anchors = new Dictionary<long, string>();
        // one walk for all paths and one for all task ids: a read per anchor would eat the hook's time budget. A path wins a tie
        var kinds = new[] { (NodeKinds.File, AnchorPath), (NodeKinds.Task, AnchorTask) };
        var walks = await Task.WhenAll(kinds.Select(k => Task.Run(async () =>
        {
            var from = starts.Where(s => string.Equals(s.Kind, k.Item1, StringComparison.Ordinal)).Distinct().ToList();
            return from.Count == 0
                ? []
                : await graph.NeighborsOfAnyAsync(from, Hops, Walk, NeighborLimit, ct).ConfigureAwait(false);
        }, ct))).ConfigureAwait(false);
        for (var i = 0; i < kinds.Length; i++)
            foreach (var n in walks[i])
                if (string.Equals(n.Node.Ref.Kind, NodeKinds.Fact, StringComparison.Ordinal) && FactRef.TryParse(n.Node.Ref.Key, out var f) &&
                    n.Hops < hops.GetValueOrDefault(f.Id, int.MaxValue))
                {
                    hops[f.Id] = n.Hops;
                    anchors[f.Id] = kinds[i].Item2;
                }

        var hits = new List<FactHit>();
        foreach (var chunk in hops.Keys.Order().Chunk(ChunkSize))
            hits.AddRange(await memory.FactsInScopeAsync(chunk, OrgScope.ForProject(projectId), ct)
                .ConfigureAwait(false));
        var usage = await UsageAsync([.. hits.Select(h => h.Id)], ct).ConfigureAwait(false);
        return ([
            .. hits.OrderBy(h => hops[h.Id]).ThenBy(h => h.IsStale).ThenBy(h => Ignored(usage.GetValueOrDefault(h.Id)))
                .ThenByDescending(h => LastUsed(usage.GetValueOrDefault(h.Id)))
                .ThenByDescending(h => h.ValidFrom).ThenBy(h => h.Id)
        ], anchors);
    }

    private static List<NodeRef> Starts(PushQuery query)
    {
        return
        [
            .. (query.Paths ?? []).Select(p => FileKey(p, query.Cwd)).OfType<string>()
                .Select(key => new NodeRef(NodeKinds.File, key)),
            .. (query.TaskIds ?? []).Select(TaskKey).OfType<string>().Select(key => new NodeRef(NodeKinds.Task, key))
        ];
    }
    /// <summary>A push that asks for nothing but the tool call's triggers (the PreToolUse hook).</summary>
    private static bool ToolOnly(PushQuery q)
    {
        return !q.StartsTurn && (q.Paths ?? []).Count == 0 && (q.TaskIds ?? []).Count == 0 && (q.Words ?? []).Count == 0
               && string.IsNullOrWhiteSpace(q.Prompt) && (q.FactRefs ?? []).Count == 0;
    }

    /// <summary>The live facts whose rule trigger fires, by id, not yet scoped; for a subagent only the rules marked for subagents.</summary>
    private async Task<IReadOnlyList<long>> FiredAsync(string tool, string input, bool subagent, CancellationToken ct)
    {
        var rules = await reader.ReadAsync<MemoryDbContext, List<(long Id, string? Tool, string? Match)>>(
            async (db, c) =>
            [
                .. (await db.Facts.AsNoTracking().Where(f =>
                        f.TriggerTool != null && f.ValidTo == null && (!subagent || f.TriggerSubagents))
                    .Select(f => new { f.Id, f.TriggerTool, f.TriggerMatch }).ToListAsync(c).ConfigureAwait(false))
                .Select(x => (x.Id, x.TriggerTool, x.TriggerMatch))
            ], ct).ConfigureAwait(false);
        var (fired, skipped) = _triggers.FiredBy(tool, input,
        [
            .. rules.Where(r => r is { Tool: not null, Match: not null }).OrderBy(r => r.Id)
                .Select(r => (r.Id, r.Tool!, r.Match!))
        ], _triggerLimits.CallBudget);
        if (skipped > 0)
            LogTriggerBudget(_triggerLimits.CallBudget.TotalMilliseconds, skipped, tool);
        return fired;
    }

    /// <summary>The fired facts the session's scope sees, oldest rule first, as many as one call can show or name.</summary>
    private async Task<List<Candidate>> TriggeredAsync(IReadOnlyList<long> fired, long? projectId,
        HashSet<long>? personal, CancellationToken ct)
    {
        if (fired.Count == 0)
            return [];
        var hits = new List<FactHit>();
        foreach (var chunk in fired.Chunk(ChunkSize))
            hits.AddRange(await memory.FactsInScopeAsync(chunk, OrgScope.ForProject(projectId), ct)
                .ConfigureAwait(false));
        return await CandidatesAsync([.. hits.OrderBy(h => h.Id)], personal, _budget.FactsPerCall + MoreIds + 1,
            _ => AnchorTrigger, ct).ConfigureAwait(false);
    }

    /// <summary>A touched path as the graph keys file nodes: full, <c>/</c> separators, case kept.</summary>
    private static string? FileKey(string? path, string? cwd)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        string full;
        try
        {
            full = Path.IsPathFullyQualified(path) || string.IsNullOrWhiteSpace(cwd) || !Path.IsPathFullyQualified(cwd)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(path, cwd);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        return TextRefScan.NormalizePath(full);
    }

    /// <summary><c>KEY-n</c> as the task-id parser keys a task node (leading zeros dropped); null for any other form.</summary>
    private static string? TaskKey(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        var m = TaskId().Match(id.Trim());
        if (!m.Success)
            return null;
        var n = m.Groups["n"].Value.TrimStart('0');
        return n.Length == 0
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{m.Groups["key"].Value.ToUpperInvariant()}-{n}");
    }

    [GeneratedRegex(@"^(?<key>[A-Za-z][A-Za-z0-9]*)-(?<n>[0-9]+)\z", RegexOptions.NonBacktracking)]
    private static partial Regex TaskId();

    /// <summary>Facts holding at least <see cref="MatchWords"/> of the prompt's words; a word with too many hits is dropped as common.</summary>
    private async Task<WordHits> WordHitsAsync(IReadOnlyList<string> words, long? projectId, CancellationToken ct)
    {
        var terms = words.SelectMany(w => (w ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Select(w => w.Trim(Punctuation)).Where(w => w.Count(char.IsLetter) >= MinWordLength)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxWords).ToList();
        if (terms.Count < MatchWords)
            return WordHits.None;
        var counts = new Dictionary<long, (FactHit Hit, int Words, double Rank)>();
        var telling = new List<(string Term, int Hits)>();
        foreach (var term in terms)
        {
            var hits = await memory.SearchFactsAsync(term, OrgScope.ForProject(projectId), ChunkSize, ct)
                .ConfigureAwait(false);
            if (hits.Count >= ChunkSize)
                continue;
            if (hits.Count > 0)
                telling.Add((term, hits.Count));
            foreach (var h in hits)
            {
                var (_, n, rank) = counts.GetValueOrDefault(h.Id);
                counts[h.Id] = (h, n + 1, rank + h.Rank);
            }
        }

        var matched = counts.Values.Where(x => x.Words >= MatchWords).ToList();
        var usage = await UsageAsync([.. matched.Select(x => x.Hit.Id)], ct).ConfigureAwait(false);
        return new WordHits([
            .. matched.OrderByDescending(x => x.Words).ThenBy(x => Ignored(usage.GetValueOrDefault(x.Hit.Id)))
                .ThenByDescending(x => LastUsed(usage.GetValueOrDefault(x.Hit.Id))).ThenBy(x => x.Rank)
                .ThenBy(x => x.Hit.IsStale).ThenByDescending(x => x.Hit.ValidFrom).ThenBy(x => x.Hit.Id)
                .Select(x => (x.Hit, x.Words))
        ], terms.Count, [.. telling.OrderBy(t => t.Hits).Select(t => t.Term)]);
    }

    /// <summary>The prompt's nearest fact at or above the threshold; null without vectors or after <see cref="MeaningWait"/>.</summary>
    private async Task<long?> NearestAsync(PushQuery query, ProjectView? project, CancellationToken ct)
    {
        if (meaning is null || string.IsNullOrWhiteSpace(query.Prompt))
            return null;
        var prompt = query.Prompt.Length > MaxPromptChars ? query.Prompt[..MaxPromptChars] : query.Prompt;
        // the timer starts before the call; WaitAsync gives up on a model that does not watch its token
        using var slow = new CancellationTokenSource(MeaningWait, _time);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct, slow.Token);
        try
        {
            return await meaning.NearestAsync(prompt, project, wait.Token).WaitAsync(wait.Token)
                       .ConfigureAwait(false) is { } n
                   && n.Score >= meaningThreshold
                ? n.FactId
                : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // any other fault of the lookup (the index, the database) costs the meaning fact only
            LogMeaningFailed(ex);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message =
            "rule triggers: matching ran past its {BudgetMs} ms; {Skipped} rules for {Tool} were not matched (they do not fire)")]
    partial void LogTriggerBudget(double budgetMs, int skipped, string tool);

    [LoggerMessage(Level = LogLevel.Warning, Message = "the push by meaning failed; the push goes out without it")]
    partial void LogMeaningFailed(Exception ex);

    /// <summary>The hits with their texts, in order, minus retired ones; a stale or aged text starts <c>check: </c>.</summary>
    private async Task<List<Candidate>> CandidatesAsync(IReadOnlyList<FactHit> hits, HashSet<long>? personal, int take,
        Func<long, string> anchor, CancellationToken ct)
    {
        var views = new List<(long Hit, FactView Fact)>();
        foreach (var id in hits.Select(h => h.Id))
        {
            if (views.Count >= take)
                break;
            var f = await memory.GetFactAsync(new FactRef(id), ct).ConfigureAwait(false);
            if (f.ValidTo is not null || (personal is not null && !personal.Contains(f.OrgId)))
                continue;
            views.Add((id, f));
        }

        var aged = views.Count == 0
            ? null
            : await memory.AgedAsync([.. views.Select(v => v.Fact.Id)], ct).ConfigureAwait(false);
        return
        [
            .. views.Select(v =>
            {
                var f = v.Fact;
                var check = f.IsStale || aged!.ContainsKey(f.Id);
                var whole = (check ? StalePrefix : "") + f.Text;
                return new Candidate(f, Clip(whole, CutAt), f.Why is null ? null : Clip(f.Why, CutAt), anchor(v.Hit),
                    whole.Length > CutAt || f.Why is { Length: > CutAt }, check);
            })
        ];
    }

    /// <summary>Cut to <paramref name="at"/> characters with <c>…</c>, never splitting a text element.</summary>
    private static string Clip(string s, int at)
    {
        if (s.Length <= at)
            return s;
        var keep = 0;
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext() && e.ElementIndex + ((string)e.Current).Length <= at - Ellipsis.Length)
            keep = e.ElementIndex + ((string)e.Current).Length;
        return string.Concat(s.AsSpan(0, keep), Ellipsis);
    }
}
