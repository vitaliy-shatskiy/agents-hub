using System.Numerics.Tensors;
using AgentsHub.Memory;
using AgentsHub.Search.Embeddings;
using AgentsHub.Storage;

namespace AgentsHub.Search;

/// <summary><c>SkippedVectors</c> counts stored vectors whose length differs from the model's; they are left out.</summary>
public sealed record SimilarReport(IReadOnlyList<SimilarPair> Pairs, bool VectorsUsed, int SkippedVectors = 0)
{
    /// <summary>The report without the pairs the owner keeps apart, named either way round.</summary>
    public SimilarReport Without(IEnumerable<(long A, long B)> keptApart)
    {
        var kept = keptApart.Select(p => (Math.Min(p.A, p.B), Math.Max(p.A, p.B))).ToHashSet();
        return this with
        {
            Pairs = [.. Pairs.Where(p => !kept.Contains((Math.Min(p.FactA, p.FactB), Math.Max(p.FactA, p.FactB))))]
        };
    }
}

/// <summary>
/// Similar facts (D96): pairs of live facts of one organisation, type and project at or above the cosine threshold, best first.
/// Pairs are only listed; merging is an explicit command (<see cref="MergeAsync"/>).
/// </summary>
/// <remarks>Quadratic per organisation. Without a project, personal facts only.</remarks>
public sealed class SimilarFacts
{
    public const double DefaultThreshold = 0.92;
    private const int ScopeChunk = 50; // FactsInScopeAsync takes at most 50 ids
    private readonly IMemoryService _memory;
    private readonly string? _model;

    private readonly IFactEmbeddingStore _store;
    private readonly double _threshold;

    /// <param name="model">The embedding model's name; null while none is configured.</param>
    public SimilarFacts(IFactEmbeddingStore store, IMemoryService memory, string? model,
        double threshold = DefaultThreshold)
    {
        if (threshold is <= 0 or > 1 || double.IsNaN(threshold))
            throw new ArgumentOutOfRangeException(nameof(threshold), "the threshold is a cosine in (0, 1]");
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(memory);
        _store = store;
        _memory = memory;
        _model = model;
        _threshold = threshold;
    }

    public async Task<SimilarReport> PairsAsync(OrgScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (_model is null)
            return new SimilarReport([], false);
        var stored = await _store.AllAsync(_model, ct).ConfigureAwait(false);
        if (stored.Count == 0)
            return new SimilarReport([], false);
        // a row of another length (a stale vector of an earlier model build) cannot be compared: skipped and counted, never a failure
        var length = stored.GroupBy(v => v.Vector.Length).MaxBy(g => g.Count())!.Key;
        var all = stored.Where(v => v.Vector.Length == length).ToList();
        var pairs = new List<SimilarPair>();
        foreach (var org in all.GroupBy(v => v.OrgId))
        {
            var facts = org.OrderBy(v => v.FactId).ToList();
            for (var i = 0; i < facts.Count; i++)
                for (var j = i + 1; j < facts.Count; j++)
                {
                    ct.ThrowIfCancellationRequested();
                    var score = TensorPrimitives.Dot(facts[i].Vector.Span, facts[j].Vector.Span);
                    if (score >= _threshold)
                        pairs.Add(new SimilarPair(facts[i].FactId, facts[j].FactId, score));
                }
        }

        var paired = pairs.SelectMany(p => new[] { p.FactA, p.FactB }).Distinct().Order().ToList();
        var inScope = new HashSet<long>();
        foreach (var chunk in paired.Chunk(ScopeChunk))
            inScope.UnionWith(
                (await _memory.FactsInScopeAsync(chunk, scope, ct).ConfigureAwait(false)).Select(f => f.Id));
        pairs.RemoveAll(p => !inScope.Contains(p.FactA) || !inScope.Contains(p.FactB));
        var views = new Dictionary<long, FactView>();
        foreach (var id in pairs.SelectMany(p => new[] { p.FactA, p.FactB }).Distinct())
            views[id] = await _memory.GetFactAsync(new FactRef(id), ct).ConfigureAwait(false);
        return new SimilarReport([
            .. pairs.Where(p => Mergeable(views[p.FactA], views[p.FactB]))
                .OrderByDescending(p => p.Score).ThenBy(p => p.FactA).ThenBy(p => p.FactB)
        ], true, stored.Count - all.Count);
    }

    private static bool Mergeable(FactView a, FactView b)
    {
        return a.ValidTo is null && b.ValidTo is null && a.Type == b.Type && a.ProjectId == b.ProjectId
               && (a.Cards.Intersect(b.Cards, StringComparer.OrdinalIgnoreCase).Any() ||
                   !a.Cards.Any(x => b.Cards.Any(y => DetailsTwin(x, y) || DetailsTwin(y, x))));
    }

    /// <summary>
    /// True when <paramref name="details"/> is <c>&lt;name&gt;-DETAILS.md</c> beside <paramref name="card"/>'s <c>&lt;name&gt;.md</c>: the summary card repeats
    /// those facts on purpose, so they are never merge candidates.
    /// </summary>
    private static bool DetailsTwin(string card, string details)
    {
        return card.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
               && string.Equals(details.Replace('\\', '/'),
                   string.Concat(card.Replace('\\', '/').AsSpan(0, card.Length - 3), "-DETAILS.md"),
                   StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Keeps the older id and retires the newer into it; refused for anyone but the <c>owner</c> agent.</summary>
    public async Task<FactView> MergeAsync(FactRef a, FactRef b, ChangeContext ctx, CancellationToken ct)
    {
        var (keep, drop) = a.Id <= b.Id ? (a, b) : (b, a);
        await _memory.MergeFactsAsync(keep, drop, ctx, ct).ConfigureAwait(false);
        return await _memory.GetFactAsync(keep, ct).ConfigureAwait(false);
    }
}