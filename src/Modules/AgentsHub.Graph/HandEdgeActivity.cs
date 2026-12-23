namespace AgentsHub.Graph;

/// <summary>One hand-made edge change; By is "s:" plus the session's first 8 characters, else the agent.</summary>
public sealed record HandEdgeActivity(
    long Seq,
    string What,
    NodeRef From,
    string Kind,
    NodeRef To,
    string? By,
    DateTimeOffset At);
