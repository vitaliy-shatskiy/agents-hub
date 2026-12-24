namespace AgentsHub.Graph.Indexing;

public enum SourceState
{
    /// <summary>There; Fingerprint is null for a source that has none (a directory).</summary>
    Present,

    /// <summary>Certainly not there: a change.</summary>
    Gone,

    /// <summary>Nobody can tell (access, unmounted drive, IO, git): never a change.</summary>
    Unknown,

    /// <summary>Not looked at in this run (the per-run cap).</summary>
    Deferred
}

/// <summary>
///     One source's outcome. Fault marks an unknown caused by the probe itself: listed among the run's errors.
/// </summary>
public sealed record SourceProbe(SourceState State, string? Fingerprint = null, string? Why = null, bool Fault = false)
{
    public static SourceProbe Gone { get; } = new(SourceState.Gone);

    public static SourceProbe Deferred { get; } = new(SourceState.Deferred);

    public static SourceProbe Present(string? fingerprint)
    {
        return new SourceProbe(SourceState.Present, fingerprint);
    }

    public static SourceProbe Unknown(string why, bool fault = false)
    {
        return new SourceProbe(SourceState.Unknown, Why: why, Fault: fault);
    }
}

public sealed record ProbeRequest(NodeRef Source, string? Fingerprint);

/// <summary>
///     A fingerprinter that tells gone from unknown and sees a run's sources together, to batch and cap them.
/// </summary>
public interface ISourceProber : IFingerprinter
{
    Task<IReadOnlyList<SourceProbe>> ProbeAsync(IReadOnlyList<ProbeRequest> sources, CancellationToken ct);
}

/// <summary>One repository's commits in one call, an outcome per hash in order; never throws.</summary>
public interface ICommitStates
{
    Task<IReadOnlyList<SourceProbe>> StatesAsync(string repoPath, IReadOnlyList<string> hashes, CancellationToken ct);
}

/// <summary>Bounds of a run's fingerprint work.</summary>
/// <param name="MaxHashBytes">A larger file is fingerprinted by size and write time (stat:).</param>
/// <param name="MaxCommitsPerRun">Commits probed per run; the rest carry over in turn.</param>
public sealed record FingerprintOptions(
    long MaxHashBytes = FingerprintOptions.DefaultMaxHashBytes,
    int MaxCommitsPerRun = 2000)
{
    public const long DefaultMaxHashBytes = 16L * 1024 * 1024;
}

/// <summary>Where git is and where its scratch goes. No default and no PATH lookup.</summary>
/// <param name="Path">The full path of the git executable.</param>
/// <param name="ScratchRoot">The hub's own folder for per-call hooks and diff folders; without it no git is
///     started.</param>
public sealed record GitOptions(string? Path, string? ScratchRoot = null)
{
    /// <summary>
    /// Why this git cannot be used; null when it can. Write access to it is not checked: install git where only
    /// administrators write.
    /// </summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Path))
            return "no git path is configured: commits are not probed (git is never looked up on PATH)";
        if (!System.IO.Path.IsPathFullyQualified(Path))
            return $"git path '{Path}' is not a full path: git is never looked up on PATH";
        if (Directory.Exists(Path))
            return $"git path '{Path}' is a directory, not the executable";
        if (!File.Exists(Path))
            return $"git path '{Path}' does not exist";
        return string.IsNullOrWhiteSpace(ScratchRoot) || !System.IO.Path.IsPathFullyQualified(ScratchRoot)
            ? $"no scratch folder for git is configured (a full path; '{ScratchRoot}' is not one): git is not started"
            : null;
    }
}