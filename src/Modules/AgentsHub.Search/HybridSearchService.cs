using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Memory.Push;
using AgentsHub.Search.Embeddings;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Search;

/// <summary>
/// <see cref="VectorFloor"/>: the cosine below which a vector hit does not count (the index always returns its best k).
/// <see cref="NoAnswerFloor"/>: with no full-text hit and the best vector below it, find returns nothing.
/// </summary>
/// <remarks>Both floors depend on the embedding model.</remarks>
public sealed record HybridSearchOptions(double VectorFloor = 0.3, int RecentDays = 30, double NoAnswerFloor = 0.35)
{
    /// <exception cref="ArgumentOutOfRangeException">A floor outside -1..1 or a negative window.</exception>
    public void Validate()
    {
        if (VectorFloor is < -1 or > 1 || double.IsNaN(VectorFloor))
            throw new ArgumentOutOfRangeException(nameof(VectorFloor), "the vector floor is a cosine in -1..1");
        if (NoAnswerFloor is < -1 or > 1 || double.IsNaN(NoAnswerFloor))
            throw new ArgumentOutOfRangeException(nameof(NoAnswerFloor), "the no-answer floor is a cosine in -1..1");
        ArgumentOutOfRangeException.ThrowIfNegative(RecentDays);
    }
}

/// <summary>
/// Hybrid find (D34): tasks FTS, facts FTS, the vector index, the graph and the session summaries, fused by reciprocal rank.
/// </summary>
/// <remarks>
/// Recency casts no vote (as a ranking it outvoted the vectors): it only breaks ties, by a task's <c>UpdatedAt</c> and a fact's
/// <c>ValidFrom</c>, so a stale mark does not move a fact. The vector index and graph know no project, so their hits are scoped
/// here. Each ranking reads at most 50, which makes <see cref="HybridPage.Remaining"/> approximate.
/// </remarks>
public sealed class HybridSearchService(
    IUbtService ubt,
    IMemoryService memory,
    IGraphService graph,
    IRankFusion fusion,
    TimeProvider time,
    IVectorIndex? vectors = null,
    IEmbeddingModel? model = null,
    HybridSearchOptions? options = null) : IHybridSearch, IFactMeaning
{
    private const int Pool = 50;
    private const int GraphSeeds = 5;
    private const int NeighborLimit = 200;
    private const string TaskPrefix = "task:";
    private const string FactPrefix = "fact:";
    private const string SessionPrefix = "session:";

    private static readonly string[] SourceOrder =
        [HitSources.Fts, HitSources.Vector, HitSources.Graph, HitSources.Recency];

    private readonly HybridSearchOptions _options = Validated(options ?? new HybridSearchOptions());

    // tokenizing every summary on every find is too slow, so words are cached per row revision
    private readonly SessionWords _sessionWords = new();

    /// <summary>The index's best live fact of the project's scope, with find's fallbacks; null when there is none.</summary>
    public async Task<(long FactId, double Score)?> NearestAsync(string text, ProjectView? project,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var scope = OrgScope.ForProject(project?.Id);
        var (hits, _) = await VectorHitsAsync(text, scope, project?.OrgId, null, ct).ConfigureAwait(false);
        foreach (var chunk in (hits ?? []).Chunk(Pool))
        {
            var inScope =
                (await memory.FactsInScopeAsync([.. chunk.Select(v => v.FactId)], scope, ct).ConfigureAwait(false))
                .Select(f => f.Id).ToHashSet();
            if (chunk.FirstOrDefault(v => inScope.Contains(v.FactId)) is { } best)
                return (best.FactId, best.Score);
        }

        return null;
    }

    public async Task<HybridPage> FindAsync(HybridQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (string.IsNullOrWhiteSpace(query.Text))
            throw new RefusedException("query is required");
        if (query.Limit is < 1 or > Pool)
            throw new RefusedException($"limit {query.Limit} is outside 1..{Pool}");
        if (query.Kinds is { Count: 0 })
            throw new RefusedException("an empty list of kinds finds nothing; give none for both");
        var wantTasks = query.Kinds?.Contains(HitKind.Task) ?? true;
        var wantFacts = query.Kinds?.Contains(HitKind.Fact) ?? true;
        var wantSessions = query.Kinds?.Contains(HitKind.Session) ?? true;

        string? projectKey = null;
        long? projectId = null;
        long? projectOrg = null;
        if (!query.AllProjects && query.ProjectKey is { } key)
        {
            var project =
                (await ubt.ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p =>
                    string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                ?? throw new NotFoundException($"project {key} does not exist");
            (projectKey, projectId, projectOrg) = (project.Key, project.Id, project.OrgId);
        }

        if (query.OrgId is not null && projectId is not null)
            throw new RefusedException("name a project or an organisation, not both");
        var scope = query.OrgId is { } named ? OrgScope.Organisation(named) : OrgScope.ForProject(projectId);
        if (projectKey is null && !query.AllProjects && query.TaskProjectKey is { } tasksOf)
            projectKey = (await ubt.ProjectsAsync(ct).ConfigureAwait(false))
                         .FirstOrDefault(p => string.Equals(p.Key, tasksOf, StringComparison.OrdinalIgnoreCase))?.Key
                         ?? throw new NotFoundException($"project {tasksOf} does not exist");

        var found = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        var rankings = new List<IReadOnlyList<string>>();

        string Add(Candidate c, string source)
        {
            var k = Prefix(c.Kind) + c.Id;
            if (!found.TryGetValue(k, out var known))
                found[k] = known = c;
            known.Snippet ??= c.Snippet;
            if (!known.Sources.Contains(source))
                known.Sources.Add(source);
            return k;
        }

        List<string> taskRanking = [];
        var tasksLeft = 0;
        if (wantTasks)
        {
            var page = await ubt.FindPageAsync(query.Text, projectKey, Pool, ct).ConfigureAwait(false);
            taskRanking =
            [
                .. page.Hits.Select(h =>
                    Add(new Candidate(HitKind.Task, h.DisplayId, h.Title, h.Snippet, false, h.UpdatedAt),
                        HitSources.Fts))
            ];
            tasksLeft = page.Remaining;
        }

        List<string> factRanking = [];
        var factsLeft = 0;
        if (wantFacts)
        {
            var page = await memory.SearchFactsPageAsync(query.Text, scope, Pool, ct).ConfigureAwait(false);
            factRanking = [.. page.Hits.Select(h => Add(FactCandidate(h, h.Snippet), HitSources.Fts))];
            factsLeft = page.Remaining;
        }

        rankings.Add(taskRanking);
        rankings.Add(factRanking);
        List<string> sessionRanking = [];
        var sessionsLeft = 0;
        if (wantSessions)
        {
            // the facts' scope: the named organisation, the project's, or the personal ones; a work summary is never found without
            // its project or organisation named
            IReadOnlyCollection<long> orgs = query.OrgId is { } o ? [o]
                : projectOrg is { } p ? [p]
                :
                [
                    .. (await ubt.OrgsAsync(ct).ConfigureAwait(false)).Where(x => x.DataClass == DataClass.Personal)
                    .Select(x => x.Id)
                ];
            var texts = await graph.SessionTextsAsync(orgs, GraphService.MaxSessionTexts, ct, _sessionWords.Known)
                .ConfigureAwait(false);
            var hits = SessionRanking.Rank(query.Text, texts, Pool, out var matched, _sessionWords);
            sessionRanking =
            [
                .. hits.Select(s =>
                    Add(
                        new Candidate(HitKind.Session, s.Session.Ref.Key, s.Session.Label, s.Snippet, false,
                            s.ChangedAt), HitSources.Fts))
            ];
            sessionsLeft = matched - hits.Count;
        }

        rankings.Add(sessionRanking);

        var vectorsUsed = false;
        // the computed cosines, under the floor too, so nothing is embedded twice
        var cosines = new Dictionary<string, double>(StringComparer.Ordinal);
        var (vectorHits, noVectors) = wantFacts
            ? await VectorHitsAsync(query.Text, scope, projectOrg, query.VectorDeadline, ct).ConfigureAwait(false)
            : (null, "only tasks were asked for, and vectors hold facts");
        if (vectorHits is not null)
        {
            vectorsUsed = true;
            var inScope = new Dictionary<long, FactHit>();
            foreach (var chunk in vectorHits.Select(v => v.FactId).Chunk(Pool))
                foreach (var f in await memory.FactsInScopeAsync(chunk, scope, ct).ConfigureAwait(false))
                    inScope[f.Id] = f;
            var scoped = vectorHits.Where(v => inScope.ContainsKey(v.FactId)).ToList();
            foreach (var v in scoped)
                cosines[inScope[v.FactId].DisplayId] = v.Score;
            // no full-text hit and even the nearest vector is far = no answer
            var noAnswer = taskRanking.Count == 0 && factRanking.Count == 0 &&
                           (scoped.Count == 0 || scoped[0].Score < _options.NoAnswerFloor);
            var close = noAnswer ? [] : scoped.Where(v => v.Score >= _options.VectorFloor);
            rankings.Add([
                .. close.Take(Pool).Select(v => Add(FactCandidate(inScope[v.FactId], null), HitSources.Vector))
            ]);
        }

        // session summaries seed nothing: one section names many tasks, whose graph ranking would tie its own
        var seeds = fusion.Fuse([taskRanking, factRanking]).Take(GraphSeeds).Select(s => s.Key).ToList();
        rankings.Add(await GraphRankingAsync(seeds, wantTasks, wantFacts, projectKey, scope, Add, ct)
            .ConfigureAwait(false));

        var since = time.GetUtcNow().AddDays(-_options.RecentDays);
        foreach (var c in found.Values.Where(c => c.ChangedAt >= since))
            c.Sources.Add(HitSources.Recency);

        // recency only orders candidates the relevance rankings left level
        var fused = fusion.Fuse(rankings)
            .OrderByDescending(f => f.Score)
            .ThenByDescending(f => found[f.Key].ChangedAt >= since ? found[f.Key].ChangedAt : DateTimeOffset.MinValue)
            .ThenBy(f => f.Key, StringComparer.Ordinal)
            .ToList();
        var hitsOut = fused.Take(query.Limit).Select(f =>
        {
            var c = found[f.Key];
            double? cosine = c.Kind == HitKind.Fact && cosines.TryGetValue(c.Id, out var cos) ? cos : null;
            return new HybridHit(c.Kind, c.Id, c.Title, c.Snippet, f.Score, [.. SourceOrder.Where(c.Sources.Contains)],
                c.Stale, cosine);
        }).ToList();
        return new HybridPage(hitsOut, fused.Count - hitsOut.Count + tasksLeft + factsLeft + sessionsLeft, vectorsUsed,
            vectorsUsed ? null : noVectors);
    }

    private static HybridSearchOptions Validated(HybridSearchOptions o)
    {
        o.Validate();
        return o;
    }

    private static string Prefix(HitKind kind)
    {
        return kind switch
        {
            HitKind.Task => TaskPrefix,
            HitKind.Fact => FactPrefix,
            _ => SessionPrefix
        };
    }

    private static Candidate FactCandidate(FactHit h, string? snippet)
    {
        return new Candidate(HitKind.Fact, h.DisplayId, h.Text, snippet, h.IsStale, h.ValidFrom);
    }

    /// <summary>The index's best hits, or null with the reason: find then goes on without vectors.</summary>
    /// <remarks>
    /// An empty index is detected before the query is embedded, so it wakes no worker. In a project its organisation's best come first,
    /// so another organisation's facts cannot crowd them out, then the best of all (cards shown across organisations, D100).
    /// </remarks>
    private async Task<(IReadOnlyList<VectorHit>? Hits, string? Reason)> VectorHitsAsync(string text, OrgScope scope,
        long? projectOrg, DateTimeOffset? vectorDeadline,
        CancellationToken ct)
    {
        if (vectors is null || model is null)
            return (null, "no embedding model is configured");
        try
        {
            if (await vectors.CountAsync(ct).ConfigureAwait(false) == 0)
                return (null, "none exist yet for the configured model");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                       or ArgumentException)
        {
            return (null, $"the vector index cannot be read: {ex.Message}");
        }

        ReadOnlyMemory<float> q;
        // a deadline a day or more away counts as none: a timer takes at most ~49 days
        var left = vectorDeadline is { } at ? at - time.GetUtcNow() : TimeSpan.MaxValue;
        using var late = new CancellationTokenSource(
            left >= TimeSpan.FromDays(1) ? Timeout.InfiniteTimeSpan : left > TimeSpan.Zero ? left : TimeSpan.Zero,
            time);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct, late.Token);
        try
        {
            q = (await model.EmbedAsync([text], EmbedRole.Query, wait.Token).ConfigureAwait(false))[0];
        }
        catch (EmbeddingUnavailableException ex)
        {
            return (null, ex.Message);
        }
        catch (OperationCanceledException) when (late.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return (null, "the query's vector did not come by the caller's deadline");
        }

        List<VectorHit> hits;
        try
        {
            if (projectOrg is { } org)
            {
                hits = [.. await vectors.SearchAsync(q, Pool, [org], ct).ConfigureAwait(false)];
                hits.AddRange(await vectors.SearchAsync(q, Pool, null, ct).ConfigureAwait(false));
            }
            else
            {
                IReadOnlyCollection<long> orgs = scope.OrgId is { } named
                    ? [named]
                    :
                    [
                        .. (await ubt.OrgsAsync(ct).ConfigureAwait(false)).Where(o => o.DataClass == DataClass.Personal)
                        .Select(o => o.Id)
                    ];
                hits = [.. await vectors.SearchAsync(q, Pool, orgs, ct).ConfigureAwait(false)];
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                       or ArgumentException)
        {
            return (null, $"the vector index cannot be read: {ex.Message}");
        }

        return hits.Count == 0
            ? (null, "none exist yet for the searched organisations")
            : ([.. hits.DistinctBy(h => h.FactId).OrderByDescending(h => h.Score).ThenBy(h => h.FactId)], null);
    }

    /// <summary>Task and fact nodes one hop from the seeds, in seed order, each once, scoped like the full-text rankings.</summary>
    private async Task<List<string>> GraphRankingAsync(List<string> seeds, bool wantTasks, bool wantFacts,
        string? projectKey, OrgScope scope,
        Func<Candidate, string, string> add, CancellationToken ct)
    {
        var reached = new List<NodeRef>();
        foreach (var seed in seeds)
        {
            var start = seed.StartsWith(TaskPrefix, StringComparison.Ordinal)
                ? new NodeRef(NodeKinds.Task, seed[TaskPrefix.Length..])
                : new NodeRef(NodeKinds.Fact, seed[FactPrefix.Length..]);
            IReadOnlyList<NeighborView> near;
            try
            {
                // a task cited by many files has many file neighbours: read enough to reach its facts and tasks
                near = await graph.NeighborsAsync(start, 1, null, NeighborLimit, ct).ConfigureAwait(false);
            }
            catch (NotFoundException)
            {
                continue;
            }

            foreach (var n in near)
                if (((n.Node.Ref.Kind == NodeKinds.Task && wantTasks && OfProject(n.Node.Ref.Key, projectKey)) ||
                     (n.Node.Ref.Kind == NodeKinds.Fact && wantFacts))
                    && !reached.Contains(n.Node.Ref))
                    reached.Add(n.Node.Ref);
        }

        var factIds = reached.Where(r => r.Kind == NodeKinds.Fact)
            .Select(r => FactRef.TryParse(r.Key, out var f) ? f.Id : 0).Where(id => id > 0)
            .Take(Pool).ToList();
        var facts =
            (await memory.FactsInScopeAsync(factIds, scope, ct).ConfigureAwait(false)).ToDictionary(f => f.DisplayId,
                StringComparer.Ordinal);
        var ranking = new List<string>();
        foreach (var r in reached)
        {
            if (r.Kind == NodeKinds.Fact)
            {
                if (facts.TryGetValue(r.Key, out var f))
                    ranking.Add(add(FactCandidate(f, null), HitSources.Graph));
                continue;
            }

            TaskView task;
            try
            {
                task = await ubt.GetTaskAsync(TaskRef.Parse(r.Key), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NotFoundException or RefusedException)
            {
                continue;
            }

            if (projectKey is null || string.Equals(task.ProjectKey, projectKey, StringComparison.Ordinal))
                ranking.Add(add(new Candidate(HitKind.Task, task.DisplayId, task.Title, null, false, task.UpdatedAt),
                    HitSources.Graph));
        }

        return ranking;
    }

    /// <summary>Judged by the key prefix (the read after it checks again); true without a project.</summary>
    private static bool OfProject(string taskId, string? projectKey)
    {
        return projectKey is null || taskId.StartsWith(projectKey + "-", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Candidate(
        HitKind kind,
        string id,
        string title,
        string? snippet,
        bool stale,
        DateTimeOffset changedAt)
    {
        public HitKind Kind { get; } = kind;
        public string Id { get; } = id;
        public string Title { get; } = title;
        public string? Snippet { get; set; } = snippet;
        public bool Stale { get; } = stale;
        public DateTimeOffset ChangedAt { get; } = changedAt;
        public List<string> Sources { get; } = [];
    }
}