using AgentsHub.Storage;

namespace AgentsHub.Memory.Import;

/// <summary>A card the cut could not cover: the import writes nothing for it (D91).</summary>
public sealed record CoverageFailure(string RealPath, IReadOnlyList<int> LostLines);

/// <summary>A <c>[[slug]]</c> that names no card: it stays an unresolved graph node (D94), never matched by similarity.</summary>
public sealed record DanglingLink(string FromCard, string Slug, int Line);

/// <summary>A <c>[[slug]]</c> several cards could answer: unresolved too, with the candidates listed.</summary>
public sealed record AmbiguousLink(string FromCard, string Slug, IReadOnlyList<string> Candidates);

/// <summary>A file or directory the run could not read; nothing is written for it. A card counts as gone only when its directory was listed without it.</summary>
public sealed record UnreadableCard(string Path, string Reason);

/// <summary>Facts equal after normalisation, merged into one (D96).</summary>
public sealed record MergedFact(string NormalizedHash, IReadOnlyList<string> Cards, int Count);

/// <summary>A card file the directory's <c>MEMORY.md</c> does not list (it stays unlisted: D93 keeps the index's lines).</summary>
public sealed record UnindexedCard(string Directory, string File);

/// <summary>The import's evidence: counts and the lists to review before the shadow phase (D92, D94, D96, D99).</summary>
/// <param name="Cards">Each card once by real path.</param>
/// <param name="SeenThroughJunctions">Entries that reached an already counted file (D100).</param>
/// <param name="LongFacts">Facts over 3 lines kept whole, as <c>path:line</c>.</param>
/// <param name="RoundTripFailures">Cards whose rendering differs from the file.</param>
/// <param name="UntypedCards">No known type; their facts are <c>reference</c>.</param>
/// <param name="CardsPerOrg">By the strictest organisation each card ends with.</param>
/// <param name="GoneCards">Cards no configured directory shows any more.</param>
public sealed record MemoryImportReport(
    bool DryRun,
    int Directories,
    int DirectoriesWithoutIndex,
    int Cards,
    int SeenThroughJunctions,
    int ArchivedCards,
    int Facts,
    int FactsClosed,
    IReadOnlyList<CoverageFailure> CoverageFailures,
    IReadOnlyList<DanglingLink> Dangling,
    IReadOnlyList<AmbiguousLink> Ambiguous,
    IReadOnlyList<MergedFact> Merged,
    IReadOnlyList<UnindexedCard> Unindexed,
    IReadOnlyList<string> LongFacts,
    IReadOnlyList<string> RoundTripFailures,
    IReadOnlyList<string> UntypedCards,
    IReadOnlyDictionary<string, int> CardsPerOrg,
    IReadOnlyList<UnreadableCard> Unreadable,
    IReadOnlyList<string> GoneCards)
{
    /// <summary>Cards whose work-term search ran out of time: they were classed work (fail closed), by real path.</summary>
    public IReadOnlyList<string> WorkTermTimeouts { get; init; } = [];

    /// <summary>
    ///     Cards whose link or citation parse ran out of its match timeout, by real path: the links or citations of that
    ///     text were left out this run.
    /// </summary>
    public IReadOnlyList<string> ParseTimeouts { get; init; } = [];

    /// <summary>Real files one directory shows under an archive marker and another shows live: the card is live (live wins).</summary>
    public IReadOnlyList<string> ArchiveConflicts { get; init; } = [];

    /// <summary>Cards held at a stricter organisation because an input of the class decision was unread. By real path.</summary>
    public IReadOnlyList<string> OrgsHeld { get; init; } = [];

    /// <summary>Hub changes a file's version replaced, by real path with <c>F-id: notice</c> (no card words).</summary>
    public IReadOnlyList<CardConflict> Conflicts { get; init; } = [];

    /// <summary>Not every configured root was read, so <see cref="Unindexed"/> was not computed.</summary>
    public bool UnindexedNotComputed { get; init; }

    /// <summary>Cards of an earlier import that are index files now; their facts were retired.</summary>
    public IReadOnlyList<string> NowIndexes { get; init; } = [];

    /// <summary>Lines of every card file read, each real file once.</summary>
    public int SourceLines { get; init; }

    /// <summary>
    ///     Of <see cref="SourceLines" />, the lines that landed in the cut: all of them less the lost lines of
    ///     <see cref="CoverageFailures" />.
    /// </summary>
    public int LinesLanded { get; init; }
}

/// <summary>A conflict recorded on a card; the notice names the fact by id, never by its words.</summary>
public sealed record CardConflict(string Card, string Notice);

/// <summary>Imports memory directories into facts (D91-D100). Never edits a source file; a rerun over unchanged files writes nothing.</summary>
public interface IMemoryImporter
{
    /// <remarks>Idempotent by content, so the idempotency key is ignored. Unreadable files are reported; a failed write throws and the next run completes it.</remarks>
    /// <exception cref="Storage.RefusedException">A root that is a file, configured twice, or names an unknown organisation or project.</exception>
    Task<MemoryImportReport> ImportAsync(MemoryImportOptions request, ChangeContext ctx, CancellationToken ct);

    /// <summary>Compares the database with the files field by field. Writes nothing.</summary>
    Task<MemoryImportReport> VerifyAsync(MemoryImportOptions request, CancellationToken ct);
}