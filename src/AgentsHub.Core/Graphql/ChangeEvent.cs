namespace AgentsHub.Core.Graphql;

/// <summary>
///     A change-log row as the site sees it; <see cref="Truncated" /> marks the end of a capped backlog (the client
///     refetches), with
///     the last Seq sent and no row.
/// </summary>
public sealed record ChangeEvent(
    long Seq,
    string? Entity,
    long? EntityId,
    string? Op,
    DateTimeOffset? At,
    string? Agent,
    string? Session,
    bool Truncated);
