using AgentsHub.Storage;

namespace AgentsHub.Memory.BackFlow;

/// <summary>What a file change did.</summary>
/// <param name="OwnWrite">The change was the hub's own generation (hash match): nothing applied.</param>
/// <param name="Conflicts">Facts the database changed since the file was generated; the file edit won for each.</param>
public sealed record BackFlowResult(
    string Path,
    bool OwnWrite,
    int Kept,
    int Updated,
    int Inserted,
    int Retired,
    IReadOnlyList<string> Conflicts);

/// <summary>Memory file changes into the database (D32, D92). The file wins over a hub edit of the same card, which is recorded as a conflict.</summary>
public interface IBackFlow
{
    /// <summary>Takes in whatever changed in the memory directory that holds <paramref name="path"/>.</summary>
    /// <exception cref="Storage.RefusedException">The path is under no configured memory root, or is not a markdown file.</exception>
    /// <param name="force">Run the pass even when the file is as the hub last read it.</param>
    Task<BackFlowResult> FileChangedAsync(string path, ChangeContext ctx, CancellationToken ct, bool force = false);

    /// <summary>The catch-up over every configured memory root: one result per file that had changed.</summary>
    Task<IReadOnlyList<BackFlowResult>> RescanAsync(ChangeContext ctx, CancellationToken ct);
}