using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Sessions;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Atlas;

/// <summary>
/// The Atlas's sources read by the owner's process, for a hub whose account can read no repository.
/// A file that cannot be read or parsed keeps its edges (AtlasSlot.Keep), and a missing tree keeps its slots (Kept).
/// </summary>
public sealed record AtlasSnapshot(
    IReadOnlyList<IndexRoot> Trees,
    IReadOnlyList<AtlasSlot> Slots,
    int Files,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Notes,
    IReadOnlyList<IndexRoot>? Kept = null,
    long HarnessOrgId = 0)
{
    public static AtlasSnapshot Build(AtlasSources sources, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sources);
        using var
            casing = PathKeys
                .CacheDiskCasing(); // the catalogs and file reads resolve the disk's casing once
        var c = new Collector(sources, ct);
        c.Problems.AddRange(sources.Options.ConfigProblems ?? []);
        foreach (var s in sources.Snapshots)
            try
            {
                c.Problems.AddRange(s.Refresh().Select(p => $"{s.Name}: {p}"));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                c.Errors.Add(
                    $"{s.Name}: {ex.Message}");
            }

        var trees = sources.Roots.Where(r => Directory.Exists(r.Path)).ToList();
        foreach (var root in trees)
            foreach (var path in TreeFiles(root, sources, c.Problems))
                c.Read(path, root);
        if (sources.Files is { Paths: { } paths } batch)
            foreach (var path in paths)
                c.Read(path,
                    batch.Roots.Where(r => HarnessText.IsUnder(path, r.Path)).MaxBy(r => r.Path.Length) ??
                    batch.Roots[0]);
        foreach (var s in sources.Snapshots)
            c.Notes.AddRange(s.TakeRunNotes().Select(n => $"{s.Name}: {n}"));
        // read here, where the trees' casing can be looked up: the hub compares them as they come
        var kept = sources.Roots.Where(r => !Directory.Exists(r.Path))
            .Select(r => r with { Path = PathKeys.Canonical(r.Path) ?? r.Path }).ToList();
        return new AtlasSnapshot(trees, c.Slots, c.Files, c.Problems, c.Errors, c.Notes, kept,
            sources.Options.HarnessOrgId);
    }

    private sealed class Collector(AtlasSources sources, CancellationToken ct)
    {
        public List<AtlasSlot> Slots { get; } = [];
        public List<string> Problems { get; } = [];
        public List<string> Errors { get; } = [];
        public List<string> Notes { get; } = [];
        public int Files { get; private set; }

        public void Read(string path, IndexRoot root)
        {
            ct.ThrowIfCancellationRequested();
            var key = TextRefScan.NormalizePath(path) ?? path;
            var accepting = sources.Parsers.Where(p => p.Accepts(path)).ToList();
            if (accepting.Count == 0)
                return;
            string? text = null;
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > Indexer.MaxFileBytes)
                    Notes.Add($"{key}: {info.Length} bytes, over the {Indexer.MaxFileBytes} byte cap; not read");
                else if (info.Exists)
                    text = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Errors.Add($"{key}: {ex.Message}");
                Slots.AddRange(
                    accepting.Select(p => new AtlasSlot(root.OrgId, AtlasIngest.Origin(p), key, [], [], true)));
                return;
            }

            Files++;
            var repo = TextRefScan.NormalizePath(root.Path);
            foreach (var parser in accepting)
                Parse(parser, key, text, root, repo);
        }

        private void Parse(IGraphParser parser, string key, string? text, IndexRoot root, string? repo)
        {
            ParseResult result;
            try
            {
                result = text is null
                    ? ParseResult.Empty
                    : parser.Parse(new ParseInput(key, text, root.OrgId, sources.Options.ProjectKeys, repo));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // whatever the parser throws is an error of the push, not a crash
                Errors.Add($"{key}: parser {parser.Name}: {ex.Message}");
                Slots.Add(new AtlasSlot(root.OrgId, AtlasIngest.Origin(parser), key, [], [], true));
                return;
            }

            var opinions = result.Nodes.Where(n =>
                    !string.Equals(n.Label, n.Ref.Key, StringComparison.Ordinal) || n.IsUnresolved is not null)
                .ToList();
            if (parser is SessionSummaryParser)
                Slots.AddRange(AtlasSessions.Slots(root.OrgId, result.Edges, opinions, result.Attrs ?? []));
            else
                Slots.Add(new AtlasSlot(root.OrgId, AtlasIngest.Origin(parser), key, result.Edges, opinions,
                    Attrs: result.Attrs ?? []));
        }
    }

    /// <summary>
    /// Falls back to the walk on a failed or empty listing: an empty tree would have the hub drop every slot under it.
    /// </summary>
    private static IEnumerable<string> TreeFiles(IndexRoot root, AtlasSources sources, List<string> problems)
    {
        var listing = sources.Listing;
        if (listing is null)
            return Indexer.FilesUnder(root.Path, root);
        try
        {
            if (listing.List(root.Path) is not { } listed)
                return Indexer.FilesUnder(root.Path, root); // no work tree: the walk
            if (listed.Files.Count > 0 || !Indexer.FilesUnder(root.Path, root).Any())
            {
                problems.AddRange(listed.Problems);
                return Indexer.ListedUnder(root, listed.Files.Concat(sources.Configured));
            }

            problems.Add(
                $"{root.Path}: git lists no file of a tree that holds files: the tree is walked, ignored files included");
        }
        catch (InvalidOperationException ex)
        {
            problems.Add($"{root.Path}: {ex.Message}: the tree is walked, ignored files included");
        }

        return Indexer.FilesUnder(root.Path, root);
    }
}
