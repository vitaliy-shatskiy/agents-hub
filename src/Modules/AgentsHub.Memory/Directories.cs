using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;

namespace AgentsHub.Memory;

public sealed record DirectoryView(
    long Id,
    string Path,
    string RealPath,
    DirectoryState State,
    int Cards,
    DateTimeOffset? FlippedAt)
{
    /// <summary>The organisation of the root it is (the scope of a listing).</summary>
    public long OrgId { get; init; }

    /// <summary>The project whose sessions read it; null for a directory of no project.</summary>
    public long? ProjectId { get; init; }

    /// <summary>After a flip: the card files the write pass left as they were; the directory is flipped all the same. Empty otherwise.</summary>
    public IReadOnlyList<SkippedWrite> NotWritten { get; init; } = [];
}

/// <summary>A directory's round trip from the database (D92): each file rendered from the stored facts and compared byte for byte.</summary>
/// <param name="Files">Card files the directory shows, plus its index.</param>
/// <param name="Equal">Files whose rendering equals the file.</param>
/// <param name="Differences">The first difference per differing file; line 0 means the whole file.</param>
public sealed record DirectoryRoundTrip(
    string Directory,
    int Files,
    int Equal,
    IReadOnlyList<RoundTripResult> Differences)
{
    /// <summary>What could not be read, with reasons. The flip gate stays closed while any is listed.</summary>
    public IReadOnlyList<string> Unreadable { get; init; } = [];

    public bool IsClean => Differences.Count == 0 && Unreadable.Count == 0;
}

/// <summary>The steps of a flip (D146), in order.</summary>
[SuppressMessage("Design", "CA1008", Justification = "the steps are numbered 1-4 as the screen shows them; no step 0")]
public enum FlipStep
{
    Compare = 1,
    Hold = 2,
    MarkOwned = 3,
    Write = 4
}

/// <summary>Whether a flip or unflip would run now, and why not.</summary>
/// <param name="CardFiles">Card file names, capped.</param>
/// <param name="CardFileCount">All of them.</param>
public sealed record FlipReadiness(
    string Directory,
    bool Ready,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> CardFiles,
    int CardFileCount);

public sealed record SkippedWrite(string Path, string Reason);

/// <summary>
///     What a write pass over a directory did: the card files written from the database and the ones left alone. A shadow
///     directory is never written (<paramref name="Flipped" /> false, nothing done).
/// </summary>
public sealed record WritePass(string Directory, bool Flipped, int Written, IReadOnlyList<SkippedWrite> Skipped);

/// <summary>A hub edit that a file edit overrode (<see cref="FileConflict" />), as callers see it.</summary>
public sealed record ConflictView(
    long Id,
    long OrgId,
    string Card,
    string? HubFact,
    string? FileFact,
    string HubText,
    string FileText,
    string Notice,
    DateTimeOffset DetectedAt);

/// <summary>Memory directories and the flip (D92).</summary>
/// <remarks>
/// A directory starts shadow: its files are the truth and are never written. Only a flipped directory's card files are written.
/// One flip or unflip runs at a time.
/// </remarks>
public interface IMemoryDirectories
{
    /// <summary>The path of the flip or unflip running now; null when none.</summary>
    string? InProgress { get; }

    Task<IReadOnlyList<DirectoryView>> ListAsync(CancellationToken ct);

    /// <exception cref="Storage.NotFoundException">The hub has no such directory.</exception>
    Task<DirectoryRoundTrip> RoundTripAsync(string directory, CancellationToken ct);

    /// <summary>Flips a directory whose round trip is clean and that the hub can write, then writes its card files.</summary>
    /// <exception cref="Storage.RefusedException">A file differs or is unreadable or unwritable, already flipped, or a flip is in progress.</exception>
    Task<DirectoryView> FlipAsync(string directory, ChangeContext ctx, CancellationToken ct,
        Action<FlipStep>? progress = null);

    /// <summary>The gate of <see cref="FlipAsync"/> without the state change; it runs the write probe and writes nothing else.</summary>
    /// <exception cref="Storage.NotFoundException">The hub has no such directory.</exception>
    Task<FlipReadiness> FlipReadinessAsync(string directory, CancellationToken ct);

    /// <summary>Whether <see cref="UnflipAsync"/> would run; no file is touched.</summary>
    /// <exception cref="Storage.NotFoundException">The hub has no such directory.</exception>
    Task<FlipReadiness> UnflipReadinessAsync(string directory, CancellationToken ct);

    /// <summary>Back to shadow (the rollback); files stay as they are.</summary>
    /// <exception cref="Storage.RefusedException">Not flipped, or a flip or unflip is in progress.</exception>
    Task<DirectoryView> UnflipAsync(string directory, ChangeContext ctx, CancellationToken ct);

    /// <summary>Writes every card file of a flipped directory whose rendering from the database differs from the file.</summary>
    Task<WritePass> WriteAsync(string directory, ChangeContext ctx, CancellationToken ct);

    /// <summary>
    ///     The same for the named cards (real paths), after a fact of theirs changed through the hub; a card that a shadow
    ///     directory shows is left alone.
    /// </summary>
    Task<IReadOnlyList<SkippedWrite>> WriteCardsAsync(IReadOnlyCollection<string> cards, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>
    ///     The open conflicts of the organisations in <paramref name="orgs" />, newest first; of one directory's cards when
    ///     <paramref name="directory" /> is given.
    /// </summary>
    Task<IReadOnlyList<ConflictView>> ConflictsAsync(string? directory, IReadOnlyCollection<long> orgs,
        CancellationToken ct);
}