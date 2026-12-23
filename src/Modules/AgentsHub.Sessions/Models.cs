namespace AgentsHub.Sessions;

public sealed record WorktreeInfo(string Path, string Branch);

/// <summary>What a session start knows: its session id, its directory and the worktrees there.</summary>
public sealed record CapsuleRequest(string? SessionKey, string Cwd, IReadOnlyList<WorktreeInfo> Worktrees)
{
    /// <summary>The session-start event's source (startup, resume, clear, compact); null when unknown.</summary>
    public string? Source { get; init; }

    /// <summary>The directory the project is found from (the main checkout of a linked worktree); null = Cwd.</summary>
    public string? ProjectDir { get; init; }

    public string ProjectDirectory => string.IsNullOrWhiteSpace(ProjectDir) ? Cwd : ProjectDir;
}

/// <summary>
/// A rendered capsule. LastSeq is the change-log position its changed section covers (0 without a project).
/// </summary>
public sealed record CapsuleResult(string Text, string? ProjectKey, long LastSeq, bool Truncated)
{
    /// <summary>
    /// The session's goal when this start prints it again (after a compaction or resume).
    /// Never part of Text: the hook caches that per project for other sessions.
    /// </summary>
    public string? Goal { get; init; }
}