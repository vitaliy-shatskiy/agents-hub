using AgentsHub.Storage;

namespace AgentsHub.Graph.Indexing;

/// <summary>A tree the Indexer walks: a repository, the Claude Code setup, a memory root.</summary>
public sealed record IndexRoot(string Path, long OrgId, IReadOnlyList<string>? Exclude = null);

/// <summary>
/// One indexer run. Paths null = every file under the roots, else only these. Force empties every skip cache, the
/// repair for a change no cache key sees. Progress is told when the run first changes the store.
/// </summary>
public sealed record IndexRequest(
    IReadOnlyList<IndexRoot> Roots,
    IReadOnlyList<string>? Paths = null,
    bool Force = false,
    IndexProgress? Progress = null);

public sealed class IndexProgress
{
    /// <summary>
    ///     The run changed the store (an edge, an attribute row or a fingerprint), whatever happens to the run after.
    /// </summary>
    public bool Wrote { get; private set; }

    internal void MarkWrote()
    {
        Wrote = true;
    }
}

/// <summary>
/// The Indexer's settings. A source unreadable in UnknownRunsBeforeError full runs in a row is an error, never
/// stale. Edges of KeptOrigins are never dropped by a full run: their writer sees files the hub's account cannot.
/// </summary>
public sealed record IndexerOptions(int UnknownRunsBeforeError = 24, IReadOnlySet<string>? KeptOrigins = null);

/// <summary>A component with an in-memory skip cache: a forced run empties it first.</summary>
public interface ISkipCache
{
    void Forget();
}

/// <summary>
/// What a run did. Notes are skips that are not errors; UnknownSources could not be looked at and keep their
/// fingerprints; DeferredSources were left for the next run by the per-run cap.
/// </summary>
public sealed record IndexRun(
    int Files,
    int EdgesAdded,
    int EdgesRemoved,
    IReadOnlyList<NodeRef> ChangedSources,
    IReadOnlyList<string> Errors,
    int DriftedEdges = 0,
    IReadOnlyList<string>? Notes = null,
    int UnknownSources = 0,
    int DeferredSources = 0);

/// <summary>
/// Computes a source's fingerprint (D95) for the node kinds in Kinds. Null = the source is gone; when it cannot
/// tell, it throws: null is never a guess. One implementation per module.
/// </summary>
public interface IFingerprinter
{
    IReadOnlyList<string> Kinds { get; }

    Task<string?> FingerprintAsync(NodeRef source, CancellationToken ct);
}

/// <summary>
/// Runs the parsers over files, replaces each parser's edges per file, updates fingerprints and tells the observers
/// the drifted edges. A file a parser fails on is an error in the run, never a stop.
/// </summary>
public interface IIndexer
{
    Task<IndexRun> IndexAsync(IndexRequest request, ChangeContext ctx, CancellationToken ct);
}

/// <summary>
/// Told after every run which cites edges drifted, first sightings included. What was compared is recorded only
/// after every observer returned, so a failure is told again: an observer must be idempotent and must not record
/// the edges itself.
/// </summary>
public interface IFingerprintObserver
{
    Task<DriftOutcome> EdgesDriftedAsync(IReadOnlyList<CitingEdge> drifted, ChangeContext ctx, CancellationToken ct);
}

/// <summary>What an observer did with drifted edges: items marked, and errors that do not stop the recording.</summary>
public sealed record DriftOutcome(int Marked, IReadOnlyList<string> Errors);