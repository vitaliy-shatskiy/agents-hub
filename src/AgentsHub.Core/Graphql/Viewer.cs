namespace AgentsHub.Core.Graphql;

/// <param name="ReadOnlyUntil">When this read-only agent session ends; null for the owner's own session.</param>
/// <param name="Agent">
///     The agent that asked for the session's link; null for the owner's own session or a link that named
///     none.
/// </param>
/// <param name="AgentSession">That agent's Claude Code session id; null likewise.</param>
/// <param name="LinkMadeAt">When the session's link was made; null for the owner's own session.</param>
/// <param name="LinkMadeBy">Who made the link (<c>owner</c>); null for the owner's own session.</param>
public sealed record Viewer(
    string Name,
    DateTimeOffset? ReadOnlyUntil = null,
    string? Agent = null,
    string? AgentSession = null,
    DateTimeOffset? LinkMadeAt = null,
    string? LinkMadeBy = null);
