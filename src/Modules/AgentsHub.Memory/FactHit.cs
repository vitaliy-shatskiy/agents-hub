namespace AgentsHub.Memory;

/// <summary>A full-text hit; <c>Rank</c> is bm25, lower is better. <c>ValidFrom</c> is when this wording began, <c>UpdatedAt</c> moves with any change.</summary>
public sealed record FactHit(
    long Id,
    string DisplayId,
    string Snippet,
    double Rank,
    bool IsStale,
    DateTimeOffset UpdatedAt,
    string Text,
    DateTimeOffset ValidFrom);
