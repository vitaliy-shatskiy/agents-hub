namespace AgentsHub.Search;

public enum HitKind
{
    Task,
    Fact,

    /// <summary>A section of a past session's text; its id is the <c>session-summary</c> node's key, the source path then <c>#n</c>.</summary>
    Session
}

/// <summary>
/// A search over tasks, facts and session summaries (D34). <see cref="Kinds"/> null = all three.
/// </summary>
/// <remarks>
/// Facts and summaries are scoped to the project's organisation, else the one <see cref="OrgId"/> names (never beside a project),
/// else personal ones only. <see cref="TaskProjectKey"/> scopes tasks when <see cref="ProjectKey"/> is null and not <see cref="AllProjects"/>.
/// </remarks>
public sealed record HybridQuery(
    string Text,
    string? ProjectKey,
    bool AllProjects,
    int Limit = 10,
    IReadOnlyList<HitKind>? Kinds = null,
    long? OrgId = null,
    string? TaskProjectKey = null)
{
    /// <summary>The latest time the query's vector may arrive; later, find goes on without vectors. Null: the model's own limit only.</summary>
    public DateTimeOffset? VectorDeadline { get; init; }
}

/// <summary>The names of the rankings in <see cref="HybridHit.Sources"/>.</summary>
public static class HitSources
{
    /// <summary>Full text: tasks, facts and session summaries each by their own ranking.</summary>
    public const string Fts = "fts";

    public const string Vector = "vector";
    public const string Graph = "graph";
    public const string Recency = "recency";
}

/// <summary>
/// A hit after fusion. <see cref="Sources"/> lists its rankings (<see cref="HitSources"/>), then <c>recency</c> for a recent change
/// (a mark and tie-break, never part of <see cref="Score"/>). <see cref="Cosine"/> is null when the vector search scored none.
/// </summary>
public sealed record HybridHit(
    HitKind Kind,
    string Id,
    string Title,
    string? Snippet,
    double Score,
    IReadOnlyList<string> Sources,
    bool Stale,
    double? Cosine = null);

/// <summary>
/// The hits and how many more the limit left out. <see cref="VectorsUsed"/> is false when the search went on without vectors (D97),
/// and for a tasks-only query; <see cref="NoVectorsReason"/> says why.
/// </summary>
public sealed record HybridPage(
    IReadOnlyList<HybridHit> Hits,
    int Remaining,
    bool VectorsUsed,
    string? NoVectorsReason = null);

/// <summary><c>aghub find</c>: full text, vectors and graph merged by reciprocal-rank fusion, recency breaking ties.</summary>
public interface IHybridSearch
{
    Task<HybridPage> FindAsync(HybridQuery query, CancellationToken ct);
}

/// <summary>Reciprocal-rank fusion: a key scores the sum of <c>1 / (k + rank)</c> over the rankings it appears in, rank from 1.</summary>
public interface IRankFusion
{
    IReadOnlyList<(string Key, double Score)> Fuse(IReadOnlyList<IReadOnlyList<string>> rankings, int k = 60);
}