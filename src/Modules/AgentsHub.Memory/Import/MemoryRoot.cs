namespace AgentsHub.Memory.Import;

/// <summary>A configured memory directory: its path, the organisation whose data it holds and the project that reads it.</summary>
/// <param name="ArchiveMarkers">Directory names under which a card is archived (D94); default <c>archive</c>.</param>
/// <param name="RepoPath">The project's repository, for commit and relative-path citations; null = none.</param>
public sealed record MemoryRoot(
    string Path,
    string Org,
    string? ProjectKey,
    IReadOnlyList<string>? ArchiveMarkers = null,
    string? RepoPath = null);

public sealed record MemoryImportOptions(IReadOnlyList<MemoryRoot> Roots, bool DryRun)
{
    /// <summary>
    ///     Told after each committed batch of a writing import, in order and outside every writer transaction, so whoever
    ///     listens
    ///     may read or write the hub; a dry run commits nothing and reports nothing.
    /// </summary>
    public Func<MemoryImportProgress, CancellationToken, Task>? Progress { get; init; }

    /// <summary>Every configured root, even when only some are imported: an unread one may show any card, so nothing is lowered.</summary>
    public required IReadOnlyList<MemoryRoot> Configured { get; init; }

    /// <summary>Classes nothing lower than the hub holds it (the back-flow).</summary>
    /// <remarks>Except a card held for an unread input once every root is read, and a work-term raise the card no longer earns.</remarks>
    public bool HoldOrganisations { get; init; }
}

/// <summary>Progress of a writing import; <paramref name="RootDone"/> also covers the index and vanished files.</summary>
public sealed record MemoryImportProgress(
    string Root,
    int RootNumber,
    int Roots,
    int CardsDone,
    int Cards,
    bool RootDone);

/// <summary>A work term found in a text.</summary>
/// <param name="Org">The organisation the term belongs to.</param>
/// <param name="TimedOut">A term's search ran out of time and was counted as found (fail closed).</param>
public sealed record WorkTermHit(string Org, bool TimedOut);

/// <summary>Matches the configured work terms in a text: a hit anywhere in a card makes the whole card work-class.</summary>
public interface IWorkTermMatcher
{
    /// <summary>True when the term list can say a text names no term. False when none is configured or it failed to load, so nothing is lowered.</summary>
    bool Loaded => false;

    /// <summary>True when a configured list failed to load: an import then lowers no further than what was held (fail closed).</summary>
    bool LoadFailed => !Loaded;

    string? MatchedOrg(string text);

    /// <summary><see cref="MatchedOrg"/>, saying whether the answer is a timed-out search.</summary>
    WorkTermHit? Match(string text)
    {
        return MatchedOrg(text) is { } org ? new WorkTermHit(org, false) : null;
    }
}