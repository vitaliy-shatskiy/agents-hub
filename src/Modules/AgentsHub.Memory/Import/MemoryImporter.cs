using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Persistence;
using AgentsHub.Paths;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Import;

/// <summary>The memory import (D91-D100). It only ever reads the card files.</summary>
/// <remarks>
/// Phase 1 writes the rows root by root in bounded writer transactions, so it never holds the writer for a whole run and a failure
/// keeps the earlier batches. In a changed card an unchanged fact keeps its row and id, an edited one is superseded, a removed one
/// retired. What cannot be read stays as it was. Phase 2 writes the graph: nodes and holds, then each card node's fingerprint as the
/// marker they are written, then links and citations. A dry run is rolled back and writes no graph. The idempotency key is not used:
/// the writer would replay later directories from the first one's result.
/// </remarks>
public sealed partial class MemoryImporter(
    HubWriter writer,
    HubReader reader,
    IUbtService ubt,
    IGraphService graph,
    IWorkTermMatcher workTerms,
    IEnumerable<IGraphParser> citationParsers,
    IFactCutter? cutter = null,
    DefaultChecks? defaults = null,
    FactCascade? cascade = null) : IMemoryImporter
{
    private const string IndexFile = "MEMORY.md";

    /// <summary>A folder's own index: never a card; its entries are relative to the folder.</summary>
    internal const string NestedIndexFile = "INDEX.md";

    /// <summary>Retire reason for the facts of a file that was read as a card and is now read as an index.</summary>
    internal const string NowAnIndex = "now an index";

    internal const string CardSource = "card";
    private const string HoldsOrigin = "parser:holds";
    private const string LinksOrigin = "parser:links";

    /// <summary>A fact's citations have their own parser origin, so they never replace the Indexer's edges over the same card file.</summary>
    private const string FactOriginPrefix = "parser:fact-";

    /// <summary>Card files per writer transaction: it bounds how long the import holds the writer.</summary>
    public const int BatchCards = 25;

    /// <summary>Minimum Dice coefficient of character bigrams for two texts to be one edited fact.</summary>
    internal const double SameFactSimilarity = 0.6;

    /// <summary>A pair must beat every other open candidate by this much, else it is ambiguous and not taken.</summary>
    internal const double SimilarityMargin = 0.1;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly IReadOnlyDictionary<long, DataClass> NoClasses = new Dictionary<long, DataClass>();

    private readonly FactCascade _cascade = cascade ?? new FactCascade();
    private readonly IReadOnlyList<IGraphParser> _citations = [.. citationParsers];

    private readonly IGraphParser _linkParser = LinkParserOf(citationParsers);

    private static IGraphParser LinkParserOf(IEnumerable<IGraphParser> parsers)
    {
        var real = new CardLinkParser();
        return parsers.FirstOrDefault(p => string.Equals(p.Name, real.Name, StringComparison.Ordinal)) ?? real;
    }
    private readonly IFactCutter _cutter = cutter ?? new FactCutter();

    /// <summary>The total time to list the roots a run leaves out; past it every new card is classed the strictest (fail closed).</summary>
    internal TimeSpan ReachBudget { get; init; } = TimeSpan.FromSeconds(2);

    public async Task<MemoryImportReport> ImportAsync(MemoryImportOptions request, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(ctx);
        ctx = ctx with { IdempotencyKey = null };
        using var
            casing = PathKeys.CacheDiskCasing(); // every card and citation key of the run reads the disk's casing once
        var scan = await ScanAsync(request, ct).ConfigureAwait(false);
        if (request.HoldOrganisations)
            scan = scan with { Hold = true };
        var run = new Run(scan.Unreadable);
        if (request.DryRun)
        {
            try
            {
                await writer.WriteAsync<int>(ctx, async (s, c) =>
                {
                    var db = s.Db<MemoryDbContext>();
                    run.Left.Clear();
                    foreach (var root in scan.Roots)
                        await ImportDirectoryAsync(db, s.Now, root, scan, run, c).ConfigureAwait(false);
                    await CascadeAsync(db, s.Now, run, c).ConfigureAwait(false);
                    var links = await ResolveAllAsync(db, run, c).ConfigureAwait(false);
                    run.Unindexed.AddRange(UnindexedOf(scan));
                    throw new DryRunRollback(Report(true, run, links, scan) with
                    {
                        UnindexedNotComputed = !scan.AllRead
                    });
                }, ct).ConfigureAwait(false);
            }
            catch (DryRunRollback rollback)
            {
                return rollback.Report;
            }

            throw new InvalidOperationException("the dry run's transaction returned instead of rolling back");
        }

        var number = 0;
        foreach (var root in scan.Roots)
        {
            // each batch is its own writer transaction, so others' writes run between; a failed batch leaves the earlier ones, and the next
            // run completes the rest
            number++;
            var entries = EntriesOf(scan, root);
            await writer.WriteAsync(ctx, async (s, c) =>
            {
                await OpenDirectoryAsync(s.Db<MemoryDbContext>(), root, scan, run, c).ConfigureAwait(false);
                return 0;
            }, ct).ConfigureAwait(false);
            var done = 0;
            foreach (var batch in entries.Chunk(BatchCards))
            {
                await writer.WriteAsync(ctx, async (s, c) =>
                {
                    run.Left.Clear();
                    await ImportCardsAsync(s.Db<MemoryDbContext>(), s.Now, root, entries, batch, scan, run, c)
                        .ConfigureAwait(false);
                    await CascadeAsync(s.Db<MemoryDbContext>(), s.Now, run, c).ConfigureAwait(false);
                    return 0;
                }, ct).ConfigureAwait(false);
                done += batch.Length;
                if (request.Progress is { } batchDone)
                    await batchDone(
                            new MemoryImportProgress(root.Path, number, scan.Roots.Count, done, entries.Count, false),
                            ct)
                        .ConfigureAwait(false);
            }

            await writer.WriteAsync(ctx, async (s, c) =>
            {
                run.Left.Clear();
                await CloseDirectoryAsync(s.Db<MemoryDbContext>(), s.Now, root, entries, scan, run, c)
                    .ConfigureAwait(false);
                await CascadeAsync(s.Db<MemoryDbContext>(), s.Now, run, c).ConfigureAwait(false);
                return 0;
            }, ct).ConfigureAwait(false);
            if (request.Progress is { } rootDone)
                await rootDone(
                    new MemoryImportProgress(root.Path, number, scan.Roots.Count, entries.Count, entries.Count, true),
                    ct).ConfigureAwait(false);
        }

        await DefaultChecksAsync(run.Created, scan, ctx, ct).ConfigureAwait(false);
        var input = await reader.ReadAsync<MemoryDbContext, GraphInput>((db, c) => ReadGraphInputAsync(db, run, c), ct)
            .ConfigureAwait(false);
        await WriteGraphAsync(input, scan, run, ctx, ct).ConfigureAwait(false);
        run.Unindexed.AddRange(UnindexedOf(scan));
        return Report(false, run, input.Links, scan) with { UnindexedNotComputed = !scan.AllRead };
    }

    public async Task<MemoryImportReport> VerifyAsync(MemoryImportOptions request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scan = await ScanAsync(request, ct).ConfigureAwait(false);
        var run = new Run(scan.Unreadable);
        await reader.ReadAsync<MemoryDbContext, int>(async (db, c) =>
        {
            var directories =
                (await db.Directories.ToListAsync(c).ConfigureAwait(false)).ToDictionary(d => d.Path, PathComparer);
            foreach (var root in scan.Roots)
            {
                run.Directories++;
                if (!File.Exists(Path.Combine(root.Path, IndexFile)))
                    run.WithoutIndex++;
                if (!directories.ContainsKey(root.Path))
                    run.RoundTrip.Add($"{root.Path}: the directory is not in the hub");
            }

            // a nested index the hub does not hold (held ones are compared by the directory's round trip)
            var held = (await db.NestedIndexes.Where(n => !n.IsRemoved).Select(n => new { n.DirectoryId, n.Name })
                    .ToListAsync(c).ConfigureAwait(false))
                .Select(n => (n.DirectoryId, n.Name.ToUpperInvariant())).ToHashSet();
            foreach (var root in scan.Roots)
                foreach (var nested in scan.Nested[root.Path])
                    if (directories.GetValueOrDefault(root.Path) is { } d &&
                        held.Contains((d.Id, nested.Name.ToUpperInvariant())))
                        continue;
                    else if (nested.Read.Error is { } error)
                        run.Unreadable.Add(new UnreadableCard(nested.Path, error));
                    else
                        run.RoundTrip.Add($"{nested.Path}: the index is not in the hub");
            foreach (var group in scan.Entries.GroupBy(e => e.RealPath, PathComparer))
                await VerifyCardAsync(db, group.Key, [.. group], directories, run, c).ConfigureAwait(false);
            // hub cards a directory shows whose file is gone, only where the listing proves it
            var present = scan.Entries.Select(e => e.RealPath).ToHashSet(PathComparer);
            foreach (var root in scan.Roots)
            {
                if (directories.GetValueOrDefault(root.Path) is not { } directory)
                    continue;
                var shown = await (from v in db.CardVisibilities
                                   where !v.IsRemoved && v.DirectoryId == directory.Id
                                   join card in db.Cards on v.CardId equals card.Id
                                   select new { card.RealPath, v.FileName }).ToListAsync(c).ConfigureAwait(false);
                run.Gone.AddRange(shown.Where(x => !present.Contains(x.RealPath) &&
                                                   !scan.IndexesShown.ContainsKey(x.RealPath)
                                                   && scan.Listings[root.Path].ProvesGone(x.FileName))
                    .Select(x => x.RealPath));
            }

            return 0;
        }, ct).ConfigureAwait(false);
        // unindexed cards are listed from the files alone, the way the import lists them
        run.Unindexed.AddRange(UnindexedOf(scan));
        return Report(false, run, new Links([], [], []), scan) with { UnindexedNotComputed = !scan.AllRead };
    }

    /// <summary>The default check of each new live fact without one, computed outside writer transactions (it reads files and may run git).</summary>
    private async Task DefaultChecksAsync(IReadOnlyList<long> created, Scan scan, ChangeContext ctx,
        CancellationToken ct)
    {
        if (defaults is null || created.Count == 0)
            return;
        foreach (var chunk in created.Distinct().Chunk(500))
        {
            var ids = chunk.ToList();
            var facts = await reader
                .ReadAsync<MemoryDbContext, List<(long Id, string Text, string? Why, string? How, string? Card)>>(
                    async (db, c) =>
                    [
                        .. (await db.Facts.AsNoTracking()
                            .Where(f => ids.Contains(f.Id) && f.ValidTo == null && f.CheckId == null)
                            .Select(f => new { f.Id, f.Text, f.Why, f.HowToApply, f.SourceRef }).ToListAsync(c)
                            .ConfigureAwait(false))
                        .Select(f => (f.Id, f.Text, f.Why, f.HowToApply, f.SourceRef))
                    ], ct).ConfigureAwait(false);
            var checks = new Dictionary<long, CheckProposal>();
            foreach (var f in facts)
                if (await defaults.ProposeAsync(f.Text, f.Why, f.How,
                        f.Card is null ? null : scan.RepoOf.GetValueOrDefault(f.Card), ct).ConfigureAwait(false)
                    is { CheckId: not null } proposal)
                    checks[f.Id] = proposal;
            if (checks.Count == 0)
                continue;
            await writer.WriteAsync(ctx, async (s, c) =>
            {
                var db = s.Db<MemoryDbContext>();
                var keys = checks.Keys.ToList();
                foreach (var row in await db.Facts
                             .Where(f => keys.Contains(f.Id) && f.ValidTo == null && f.CheckId == null).ToListAsync(c)
                             .ConfigureAwait(false))
                    (row.CheckId, row.CheckArgs, row.UpdatedAt) =
                        (checks[row.Id].CheckId, checks[row.Id].CheckArgs, s.Now);
                await db.SaveChangesAsync(c).ConfigureAwait(false);
                return 0;
            }, ct).ConfigureAwait(false);
        }
    }

    private async Task VerifyCardAsync(MemoryDbContext db, string realPath, IReadOnlyList<Entry> entries,
        IReadOnlyDictionary<string, MemoryDirectory> directories,
        Run run, CancellationToken ct)
    {
        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(realPath, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsIo(ex))
        {
            run.Unreadable.Add(new UnreadableCard(entries[0].Path, ex.Message));
            return;
        }

        if (!CardParser.TryDecode(realPath, bytes, out var source))
        {
            run.Unreadable.Add(new UnreadableCard(entries[0].Path, "not UTF-8"));
            return;
        }

        var card = await db.Cards.FirstOrDefaultAsync(x => x.RealPath == realPath, ct).ConfigureAwait(false);
        if (card is null)
        {
            run.RoundTrip.Add($"{realPath}: not in the hub");
            return;
        }

        run.Cards[realPath] = (card.OrgId, source!.Text);
        if (card.ContentHash != Hash(bytes))
            run.RoundTrip.Add($"{realPath}: changed since the import");
        var cut = _cutter.Cut(new CardParser().Parse(source));
        run.Covered(realPath, cut.Document, Coverage.Of(cut.Document, cut.Facts, cut.Segments));
        var rendered = StoredCards.Render(card, await LiveAsync(db, card.Id, ct).ConfigureAwait(false));
        if (!bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(rendered)))
            run.RoundTrip.Add($"{realPath}: the rendering from the hub differs from the file");
        foreach (var (dirPath, name) in entries.GroupBy(e => e.Root.Path, PathComparer)
                     .Select(g => (g.Key, g.Select(e => e.FileName).Min(StringComparer.Ordinal)!)))
        {
            var directory = directories.GetValueOrDefault(dirPath);
            var shown = directory is not null && await db.CardVisibilities
                .AnyAsync(
                    v => v.CardId == card.Id && v.DirectoryId == directory.Id && !v.IsRemoved && v.FileName == name, ct)
                .ConfigureAwait(false);
            if (!shown)
                run.RoundTrip.Add($"{realPath}: not shown by {dirPath} as {name}");
        }
    }

    /// <summary>Lists every card file of the roots with its real path; a file reached by several takes the strictest organisation.</summary>
    private async Task<Scan> ScanAsync(MemoryImportOptions request, CancellationToken ct)
    {
        var orgs = await ubt.OrgsAsync(ct).ConfigureAwait(false);
        var projects = await ubt.ProjectsAsync(ct).ConfigureAwait(false);
        var classes = orgs.ToDictionary(o => o.Id, o => o.DataClass);
        var roots = new List<Root>();
        var configured = new HashSet<string>(PathComparer);
        var entries = new List<Entry>();
        var unreadable = new List<UnreadableCard>();
        var listings = new Dictionary<string, Listing>(PathComparer);
        var indexes = new Dictionary<string, IndexRead>(PathComparer);
        var nested = new Dictionary<string, IReadOnlyList<NestedRead>>(PathComparer);
        var absent = new List<long>();
        foreach (var config in request.Roots)
        {
            if (File.Exists(config.Path))
                throw new RefusedException($"memory root {config.Path} is not a directory");
            var org = orgs.FirstOrDefault(o => string.Equals(o.Name, config.Org, StringComparison.OrdinalIgnoreCase))
                      ?? throw new RefusedException(
                          $"memory root {config.Path}: organisation '{config.Org}' does not exist");
            long? projectId = null;
            if (config.ProjectKey is { } key)
                projectId = (projects.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                             ?? throw new RefusedException(
                                 $"memory root {config.Path}: project '{key}' does not exist")).Id;
            var root = new Root(config, DirectoryKey(config.Path), org.Id, projectId);
            if (!configured.Add(root.Path))
                throw new RefusedException($"memory root {root.Path} is configured twice");
            if (!Directory.Exists(root.Path))
            {
                // absent for this run (a missing drive, a link with no target): neither imported nor emptied
                unreadable.Add(new UnreadableCard(root.Path,
                    "the directory is missing or cannot be reached; what was imported from it stays as it was"));
                absent.Add(root.OrgId);
                continue;
            }

            roots.Add(root);
            var listing = listings[root.Path] = new Listing();
            var markers = config.ArchiveMarkers ?? ["archive"];
            var nestedFiles = new List<(string File, string Relative)>();
            foreach (var (file, relative) in Enumerate(root.Path, listing, unreadable, nestedFiles))
            {
                string real;
                try
                {
                    real = RealPaths.Resolve(file);
                }
                catch (Exception ex) when (IsIo(ex))
                {
                    listing.Unresolved.Add(relative);
                    unreadable.Add(new UnreadableCard(file, ex.Message));
                    continue;
                }

                var archived = relative.Split('/').SkipLast(1)
                    .Any(d => markers.Contains(d, StringComparer.OrdinalIgnoreCase));
                entries.Add(new Entry(root, org.Id, file, real, relative, archived));
            }

            indexes[root.Path] = ReadIndex(Path.Combine(root.Path, IndexFile));
            // a nested index gone between the listing and the read is not there
            nested[root.Path] =
            [
                .. nestedFiles.Select(n => new NestedRead(n.Relative, n.File, Real(n.File), ReadIndex(n.File)))
                    .Where(n => n.Read.Exists)
            ];
        }

        // a root that could not say everything about its files may show any card: none is classed lower than its organisation, or than
        // the hub holds it
        long? unseen = null;

        bool IndexBroken(string root)
        {
            return indexes[root].Error is not null || nested[root].Any(n => n.Read.Error is not null);
        }

        foreach (var org in roots.Where(r =>
                         IndexBroken(r.Path) || listings[r.Path].Failed.Count > 0 ||
                         listings[r.Path].Unresolved.Count > 0)
                     .Select(r => r.OrgId))
            unseen = unseen is { } u ? Stricter(u, org, classes) : org;
        // a configured root not read at all says nothing of what it shows or names, so no card is lowered
        var allRead = absent.Count == 0 && request.Configured.All(c => configured.Contains(DirectoryKey(c.Path)));
        var strictestOrg = orgs.OrderByDescending(o => o.DataClass).ThenBy(o => o.Id).First().Id;
        // a new card's floor: a left-out root is listed, not read, and a card it shows is the strictest; an absent or unlistable root may
        // show any card, so then every new card is the strictest
        var newCardFloor = absent.Count == 0 ? unseen : strictestOrg;
        var reachedUnread = new HashSet<string>(PathComparer);
        // one time budget for all left-out roots; a root not listed in time may show any card
        var started = Stopwatch.GetTimestamp();

        bool Over()
        {
            ct.ThrowIfCancellationRequested();
            return Stopwatch.GetElapsedTime(started) >= ReachBudget;
        }

        foreach (var config in request.Configured.Where(c => !configured.Contains(DirectoryKey(c.Path))))
        {
            if (newCardFloor == strictestOrg)
                break;
            if (Reach(DirectoryKey(config.Path), Over) is { } reach)
                reachedUnread.UnionWith(reach);
            else
                newCardFloor = strictestOrg;
        }

        if (!allRead)
            unseen = strictestOrg;
        // an index file takes the strictest root that shows it, as a card does
        var shownIndexes = new Dictionary<string, (long OrgId, List<string> Names)>(PathComparer);
        foreach (var root in roots)
        {
            IEnumerable<(string Real, string Name)> files = nested[root.Path].Select(n => (n.RealPath, n.Name));
            if (indexes[root.Path].Exists)
                files = files.Prepend((Real(Path.Combine(root.Path, IndexFile)), ""));
            foreach (var (real, name) in files)
            {
                var seen = shownIndexes.TryGetValue(real, out var s)
                    ? (Stricter(s.OrgId, root.OrgId, classes), s.Names)
                    : (root.OrgId, new List<string>());
                if (name.Length > 0 && !seen.Item2.Contains(name, StringComparer.Ordinal))
                    seen.Item2.Add(name);
                shownIndexes[real] = seen;
            }
        }

        var indexUnread = entries.Where(e => IndexBroken(e.Root.Path)).Select(e => e.RealPath).ToHashSet(PathComparer);
        indexUnread.UnionWith(reachedUnread);
        // per root, every name its indexes list, with the listing lines
        var listedBy = roots.ToDictionary(r => r.Path, r => ListedLines(indexes[r.Path], nested[r.Path]), PathComparer);
        var byReal = entries.GroupBy(e => e.RealPath, PathComparer).ToList();
        var strictest = byReal.ToDictionary(g => g.Key,
            g => g.Select(e => e.OrgId).Aggregate((a, b) => Stricter(a, b, classes)), PathComparer);
        var repoOf = byReal.ToDictionary(g => g.Key,
            g => g.Select(e => e.Root.Config.RepoPath).FirstOrDefault(r => r is not null), PathComparer);
        // archived in one place and live in another: live wins
        var archivedOf = byReal.ToDictionary(g => g.Key, g => g.All(e => e.Archived), PathComparer);
        var conflicts = byReal.Where(g => !archivedOf[g.Key] && g.Any(e => e.Archived)).Select(g => g.Key)
            .Order(StringComparer.Ordinal).ToList();
        var texts = byReal.ToDictionary(g => g.Key, g => (IReadOnlyList<string>)
        [
            .. g.SelectMany(e => (listedBy[e.Root.Path].GetValueOrDefault(e.FileName) ?? [])
                .Prepend(e.FileName)).Distinct(StringComparer.Ordinal)
        ], PathComparer);
        return new Scan(orgs, classes, roots,
            [.. entries.Select(e => e with { OrgId = strictest[e.RealPath], Archived = archivedOf[e.RealPath] })],
            projects.Select(p => p.Key).ToHashSet(StringComparer.Ordinal), repoOf, unreadable, listings, texts,
            conflicts, indexes, unseen, indexUnread,
            nested,
            listedBy.ToDictionary(x => x.Key,
                x => (IReadOnlySet<string>)x.Value.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), PathComparer))
        {
            AllRead = allRead,
            NewCardFloor = newCardFloor,
            IndexesShown = shownIndexes.ToDictionary(x => x.Key,
                x => (x.Value.OrgId, (IReadOnlyList<string>)x.Value.Names), PathComparer)
        };
    }

    /// <summary>Real paths of the card files of a root this run does not read; null when the listing cannot say (incomplete or over budget).</summary>
    private static HashSet<string>? Reach(string root, Func<bool> over)
    {
        if (!Directory.Exists(root))
            return null;
        var listing = new Listing();
        var files = Enumerate(root, listing, [], [], over);
        if (listing.Failed.Count > 0)
            return null;
        var reach = new HashSet<string>(PathComparer);
        foreach (var (file, _) in files)
        {
            if (over())
                return null;
            try
            {
                reach.Add(RealPaths.Resolve(file));
            }
            catch (Exception ex) when (IsIo(ex))
            {
                return null;
            }
        }

        return reach;
    }

    private static string Real(string path)
    {
        try
        {
            return RealPaths.Resolve(path);
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return path;
        }
    }

    private static Dictionary<string, List<string>> ListedLines(IndexRead index, IReadOnlyList<NestedRead> nested)
    {
        var listed = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<(string Folder, IndexDocument? Document)> documents =
            [("", index.Document), .. nested.Select(n => (n.Folder, n.Read.Document))];
        foreach (var (folder, document) in documents)
            foreach (var line in document?.Lines ?? [])
                foreach (var name in line.Entries.Select(x => Listed(folder, x.File)).OfType<string>()
                             .Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!listed.TryGetValue(name, out var lines))
                        listed[name] = lines = [];
                    lines.Add(line.Raw);
                }

        return listed;
    }

    /// <summary>The root-relative name an index entry lists, resolved against the index's folder; null when it leaves the root.</summary>
    internal static string? Listed(string folder, string file)
    {
        var name = file.Replace('\\', '/');
        var parts = new List<string>();
        foreach (var part in (folder + name).Split('/'))
        {
            if (part is "" or ".")
                continue;
            if (part == "..")
            {
                if (parts.Count == 0)
                    return null;
                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return string.Join('/', parts);
    }

    /// <summary>Absent only when the file is not there; any other failure is an error, never "no index": its lines decide card classes.</summary>
    private static IndexRead ReadIndex(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (FileNotFoundException)
        {
            return IndexRead.None;
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return Directory.Exists(path)
                ? IndexRead.None
                : new IndexRead(true, null, ex.Message); // a directory named MEMORY.md is no index
        }

        return CardParser.TryDecode(path, bytes, out var source)
            ? new IndexRead(true, new MemoryIndexFormat().Parse(source!), null)
            : new IndexRead(true, null, "not UTF-8");
    }

    /// <summary>
    /// The <c>*.md</c> files under a root, by relative name. Directory links are followed, each real directory once. A directory that
    /// cannot be listed is reported, never taken for empty. Index files are left out; nested ones go to <paramref name="nested"/>.
    /// </summary>
    private static List<(string File, string Relative)> Enumerate(string root, Listing listing,
        List<UnreadableCard> unreadable, List<(string File, string Relative)> nested,
        Func<bool>? over = null)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = false, MatchCasing = MatchCasing.CaseInsensitive };
        var visited = new HashSet<string>(PathComparer);
        var pending = new Stack<(string Dir, string Relative)>();
        pending.Push((root, ""));
        var files = new List<(string, string)>();
        while (pending.Count > 0)
        {
            var (dir, relative) = pending.Pop();
            if (over?.Invoke() == true)
            {
                listing.Failed.Add(relative);
                break;
            }

            try
            {
                if (!visited.Add(RealPaths.Resolve(dir)))
                    continue;
                var here = Directory.GetFiles(dir, "*.md", options);
                // a link with a missing target is a directory to try and fail on
                var subs = new DirectoryInfo(dir).GetFileSystemInfos("*", options)
                    .Where(i => i is DirectoryInfo || (i.LinkTarget is not null && !i.Exists &&
                                                       !i.Name.EndsWith(".md", StringComparison.OrdinalIgnoreCase)))
                    .Select(i => i.FullName).ToList();
                listing.Listed.Add(relative);
                var names = here.Select(Path.GetFileName).OfType<string>().ToList();
                foreach (var name in names.Where(n => !IsIndex(dir, n, names, IndexFile)))
                    (string.Equals(name, NestedIndexFile, StringComparison.Ordinal) ? nested : files).Add((
                        Path.Combine(dir, name), relative + name));
                foreach (var sub in subs.OrderDescending(StringComparer.Ordinal))
                    pending.Push((sub, relative + Path.GetFileName(sub) + "/"));
            }
            catch (Exception ex) when (IsIo(ex))
            {
                listing.Failed.Add(relative);
                unreadable.Add(new UnreadableCard(dir, ex.Message));
            }
        }

        nested.Sort((a, b) => StringComparer.Ordinal.Compare(a.Relative, b.Relative));
        return [.. files.OrderBy(f => f.Item2, StringComparer.Ordinal)];
    }

    /// <summary><c>MEMORY.md</c> is never a card, at any depth (by case too where the file system ignores it); a nested index is <see cref="NestedIndexFile"/> exactly.</summary>
    private static bool IsIndex(string dir, string name, IReadOnlyList<string> names, string index)
    {
        return string.Equals(name, index, StringComparison.Ordinal)
               || (string.Equals(name, index, StringComparison.OrdinalIgnoreCase) &&
                   !names.Contains(index, StringComparer.Ordinal)
                   && File.Exists(Path.Combine(dir, index)));
    }

    /// <summary>One cascade per write: the facts it superseded or retired mark the facts naming them, under one cap.</summary>
    private async Task CascadeAsync(MemoryDbContext db, DateTimeOffset now, Run run, CancellationToken ct)
    {
        if (run.Left.Count == 0)
            return;
        await _cascade.MarkAsync(db, [.. run.Left], now, ct).ConfigureAwait(false);
        run.Left.Clear();
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private static List<Entry> EntriesOf(Scan scan, Root root)
    {
        return [.. scan.Entries.Where(e => ReferenceEquals(e.Root, root))];
    }

    /// <summary>The dry run's form: one root in one transaction.</summary>
    private async Task ImportDirectoryAsync(MemoryDbContext db, DateTimeOffset now, Root root, Scan scan, Run run,
        CancellationToken ct)
    {
        var entries = EntriesOf(scan, root);
        await OpenDirectoryAsync(db, root, scan, run, ct).ConfigureAwait(false);
        await ImportCardsAsync(db, now, root, entries, entries, scan, run, ct).ConfigureAwait(false);
        await CloseDirectoryAsync(db, now, root, entries, scan, run, ct).ConfigureAwait(false);
    }

    private static async Task OpenDirectoryAsync(MemoryDbContext db, Root root, Scan scan, Run run,
        CancellationToken ct)
    {
        run.Directories++;
        var hasIndex = scan.Indexes[root.Path].Exists;
        if (!hasIndex)
            run.WithoutIndex++;
        var directory = await db.Directories.FirstOrDefaultAsync(d => d.Path == root.Path, ct).ConfigureAwait(false);
        if (directory is null)
        {
            directory = new MemoryDirectory { Path = root.Path, State = DirectoryState.Shadow };
            db.Directories.Add(directory);
        }

        string realPath;
        try
        {
            realPath = RealPaths.Resolve(root.Path);
        }
        catch (Exception ex) when (IsIo(ex))
        {
            realPath = root.Path;
            run.Unreadable.Add(new UnreadableCard(root.Path, ex.Message));
        }

        // a directory is of its root's organisation; the cards it shows can be stricter
        Set(directory, d => d.OrgId, root.OrgId);
        Set(directory, d => d.ProjectId, root.ProjectId);
        Set(directory, d => d.RealPath, realPath);
        Set(directory, d => d.HasIndex, hasIndex);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>One real file shown twice in a directory keeps the ordinal-smallest name.</summary>
    private static Dictionary<string, string> NamesOf(IReadOnlyList<Entry> entries)
    {
        return entries.GroupBy(e => e.RealPath, PathComparer).ToDictionary(g => g.Key,
            g => g.Select(e => e.FileName).Min(StringComparer.Ordinal)!, PathComparer);
    }

    private async Task ImportCardsAsync(MemoryDbContext db, DateTimeOffset now, Root root, IReadOnlyList<Entry> entries,
        IReadOnlyList<Entry> batch, Scan scan,
        Run run, CancellationToken ct)
    {
        var directory = await db.Directories.FirstAsync(d => d.Path == root.Path, ct).ConfigureAwait(false);
        var names = NamesOf(entries);
        foreach (var e in batch)
        {
            await ImportCardAsync(db, now, directory, e, names[e.RealPath], scan, run, ct).ConfigureAwait(false);
            // each save walks every tracked entity, so finished cards are detached to avoid quadratic time; superseding facts stay,
            // the cascade reads them from the tracker
            foreach (var saved in db.ChangeTracker.Entries().Where(x => x.State == EntityState.Unchanged
                                                                        && (x.Entity is CardFact || x.Entity is Fact
                                                                        {
                                                                            SupersedesId: null
                                                                        })).ToList())
                saved.State = EntityState.Detached;
        }
    }

    /// <summary>After a root's cards: removes visibilities of files proven gone and stores its index.</summary>
    private async Task CloseDirectoryAsync(MemoryDbContext db, DateTimeOffset now, Root root,
        IReadOnlyList<Entry> entries, Scan scan, Run run, CancellationToken ct)
    {
        var directory = await db.Directories.FirstAsync(d => d.Path == root.Path, ct).ConfigureAwait(false);
        var indexPath = Path.Combine(root.Path, IndexFile);
        var index = scan.Indexes[root.Path];
        await RemoveVanishedAsync(db, now, directory, NamesOf(entries).Keys.ToHashSet(PathComparer),
            scan.Listings[root.Path], scan, run, ct).ConfigureAwait(false);

        // the index's lines and bytes are kept, so the round trip compares it byte for byte (D93)
        if (index.Document is { } document)
        {
            Set(directory, d => d.IndexLineEnding, document.LineEnding);
            Set(directory, d => d.IndexHasBom, document.HasBom);
            Set(directory, d => d.IndexEndsWithNewline, document.EndsWithNewline);
            var floor = await IndexFloorAsync(db, Real(indexPath), false, scan, run, ct).ConfigureAwait(false);
            await StoreIndexAsync(db, directory, "", indexPath, document, floor, scan, run, ct).ConfigureAwait(false);
        }
        else if (index.Error is { } error)
        {
            run.Unreadable.Add(new UnreadableCard(indexPath, error));
        }

        await StoreNestedAsync(db, directory, root, scan, run, ct).ConfigureAwait(false);
    }

    /// <summary>Stores the nested indexes; one proven gone is removed with its lines, an unreadable one stays as it was.</summary>
    private async Task StoreNestedAsync(MemoryDbContext db, MemoryDirectory directory, Root root, Scan scan, Run run,
        CancellationToken ct)
    {
        var stored = await db.NestedIndexes.Where(n => n.DirectoryId == directory.Id).ToListAsync(ct)
            .ConfigureAwait(false);
        var found = scan.Nested[root.Path];
        foreach (var nested in found)
        {
            if (nested.Read.Error is { } error)
            {
                run.Unreadable.Add(new UnreadableCard(nested.Path, error));
                continue;
            }

            var document = nested.Read.Document!;
            var row = stored.FirstOrDefault(n =>
                string.Equals(n.Name, nested.Name, StringComparison.OrdinalIgnoreCase));
            // the row is the file's organisation in this directory, never lowered by a run that may not lower; its lines are at least it
            var floor = Kept(await IndexFloorAsync(db, nested.RealPath, true, scan, run, ct).ConfigureAwait(false),
                row?.OrgId, scan.Frozen, scan.Classes);
            if (row is null)
            {
                row = new NestedIndex { DirectoryId = directory.Id, OrgId = floor, Name = nested.Name };
                db.NestedIndexes.Add(row);
                stored.Add(row);
            }

            Set(row, n => n.Name, nested.Name);
            Set(row, n => n.RealPath, nested.RealPath);
            Set(row, n => n.OrgId, floor);
            Set(row, n => n.LineEnding, document.LineEnding);
            Set(row, n => n.HasBom, document.HasBom);
            Set(row, n => n.EndsWithNewline, document.EndsWithNewline);
            Set(row, n => n.IsRemoved, false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await StoreIndexAsync(db, directory, nested.Name, nested.Path, document, floor, scan, run, ct)
                .ConfigureAwait(false);
        }

        var listing = scan.Listings[root.Path];
        foreach (var gone in stored.Where(n =>
                     !n.IsRemoved && !found.Any(f => string.Equals(f.Name, n.Name, StringComparison.OrdinalIgnoreCase))
                                  && listing.ProvesGone(n.Name)))
        {
            gone.IsRemoved = true;
            foreach (var line in await db.IndexLines
                         .Where(l => l.DirectoryId == directory.Id && l.IndexName == gone.Name && !l.IsRemoved)
                         .ToListAsync(ct).ConfigureAwait(false))
                line.IsRemoved = true;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>The least organisation of every row of an index file: every root that shows it, work terms in its names, unread directories.</summary>
    private async Task<long> IndexFloorAsync(MemoryDbContext db, string realPath, bool nested, Scan scan, Run run,
        CancellationToken ct)
    {
        var (org, names) = scan.IndexesShown[realPath];
        foreach (var name in names)
            if (TermOrg(name, realPath, scan, run) is { } term)
                org = Stricter(org, term, scan.Classes);
        List<(string Path, long OrgId)> holders;
        if (nested)
        {
            holders =
            [
                .. (await (from n in db.NestedIndexes
                    where !n.IsRemoved && n.RealPath == realPath
                    join d in db.Directories on n.DirectoryId equals d.Id
                    select new { d.Path, n.OrgId }).ToListAsync(ct).ConfigureAwait(false))
                .Select(x => (x.Path, x.OrgId))
            ];
        }
        else
        {
            var dir = Path.GetDirectoryName(realPath)!;
            holders =
            [
                .. (await (from d in db.Directories
                    where db.IndexLines.Any(l => l.DirectoryId == d.Id && l.IndexName == "" && !l.IsRemoved)
                    select new { d.Path, d.RealPath, d.OrgId }).ToListAsync(ct).ConfigureAwait(false))
                .Where(x => PathComparer.Equals(x.RealPath, dir)).Select(x => (x.Path, x.OrgId))
            ];
        }

        var read = scan.Roots.Select(r => r.Path).ToHashSet(PathComparer);
        foreach (var holder in holders.Where(h => !read.Contains(h.Path)))
            org = Stricter(org, holder.OrgId, scan.Classes);
        if (holders.Count == 0 && scan.Unseen is { } unseen)
            org = Stricter(org, unseen, scan.Classes);
        return org;
    }

    /// <summary>The cards no index of any showing directory lists.</summary>
    /// <remarks>Only a run that read every root lists any: an unread index may list the card.</remarks>
    private static IEnumerable<UnindexedCard> UnindexedOf(Scan scan)
    {
        return !scan.AllRead
            ? []
            : scan.Entries.Where(e => !e.Archived).GroupBy(e => e.RealPath, PathComparer)
                .Where(g => !g.Any(e => scan.Listed[e.Root.Path].Contains(e.FileName)))
                .Select(g => g.FirstOrDefault(e => PathComparer.Equals(e.Path, e.RealPath)) ?? g.First())
                .Select(e => new UnindexedCard(e.Root.Path, e.FileName));
    }

    private async Task ImportCardAsync(MemoryDbContext db, DateTimeOffset now, MemoryDirectory directory, Entry e,
        string fileName, Scan scan, Run run,
        CancellationToken ct)
    {
        if (!run.Seen.Add(e.RealPath))
        {
            // the same real file seen again (D100): one card, one more visibility
            run.Junctions++;
            if (run.Cards.ContainsKey(e.RealPath))
                await ShowAsync(db, await db.Cards.SingleAsync(c => c.RealPath == e.RealPath, ct).ConfigureAwait(false),
                        directory, fileName, ct)
                    .ConfigureAwait(false);
            return;
        }

        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(e.RealPath, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsIo(ex))
        {
            run.Unreadable.Add(new UnreadableCard(e.Path, ex.Message));
            return;
        }

        if (!CardParser.TryDecode(e.RealPath, bytes, out var source))
        {
            run.Unreadable.Add(new UnreadableCard(e.Path, "not UTF-8"));
            return;
        }

        var cut = _cutter.Cut(new CardParser().Parse(source!));
        // coverage is recomputed here, never taken on the cutter's word (D91)
        var coverage = Coverage.Of(cut.Document, cut.Facts, cut.Segments);
        run.Covered(e.RealPath, cut.Document, coverage);
        if (!coverage.IsComplete)
            return;
        var trip = CardRoundTrip.Run(e.RealPath, bytes, new CardParser(), new FactCutter(), new CardRenderer(),
            new RoundTripCheck());
        if (!trip.Equal)
            run.RoundTrip.Add($"{e.RealPath}:{trip.Difference!.Line}: {trip.Difference.Reason}");
        var facts = cut.Facts.OrderBy(f => f.Ordinal).ToList();
        var fm = cut.Document.Frontmatter;
        var type = ParseType(fm?.Type);
        if (type is null)
            run.Untyped.Add(e.RealPath);
        var hash = Hash(bytes);
        var card = await db.Cards.FirstOrDefaultAsync(c => c.RealPath == e.RealPath, ct).ConfigureAwait(false);
        // the card's organisation: the strictest of the roots that reach it, raised by a work term anywhere in what it contributes,
        // and never lowered unless every input was read
        var contributed = string.Join('\n', (scan.Texts.GetValueOrDefault(e.RealPath) ?? []).Append(source!.Text));
        var termOrg = TermOrg(contributed, e.RealPath, scan, run);
        var computed = Stricter(e.OrgId, termOrg ?? e.OrgId, scan.Classes);
        var cardOrg = computed;
        long? heldFrom = null;
        if (card is not null)
        {
            // a back-flow that read every input releases only what was held for an unread input; a class raised by a term or work directory
            // stays. A partial run never lowers; a full import lowers to what it reads
            var release = scan.Hold && scan.Unseen is null && card.HeldFromOrgId is not null;
            // with a term list that failed to load, the words cannot be cleared: lower no further than the held class (fail closed), and
            // never below a fact a hub writer put in the card
            var lowered = !release && scan.Frozen && termOrg is null
                ? await LoweredAsync(db, card, e, scan, ct).ConfigureAwait(false)
                : null;
            var read = scan.Frozen || !workTerms.LoadFailed
                ? cardOrg
                : Stricter(cardOrg, card.HeldFromOrgId ?? card.OrgId, scan.Classes);
            if (!scan.Frozen)
                foreach (var written in await HubWrittenOrgsAsync(db, card, ct).ConfigureAwait(false))
                    read = Stricter(read, written, scan.Classes);
            cardOrg = lowered ?? (release
                ? await FloorAsync(db, card, Stricter(computed, card.HeldFromOrgId!.Value, scan.Classes), scan, false,
                    ct).ConfigureAwait(false)
                : await FloorAsync(db, card, read, scan, scan.Frozen, ct).ConfigureAwait(false));
            if (!release && card.HeldFromOrgId is { } wasRead &&
                MoreStrict(cardOrg, Stricter(wasRead, computed, scan.Classes), scan.Classes))
                heldFrom = Stricter(wasRead, computed, scan.Classes); // still held, and what was read since counts
        }
        else
        {
            if (scan.NewCardFloor is { } floor)
                cardOrg = Stricter(cardOrg, floor, scan.Classes);
            if (scan.IndexUnread.Contains(e.RealPath))
                cardOrg = Stricter(cardOrg, StrictestOrg(scan), scan.Classes);
            if (cardOrg != computed)
                heldFrom = computed; // raised only because an input was unread
        }

        if (cardOrg != computed)
            run.OrgsHeld.Add(e.RealPath);
        run.Cards[e.RealPath] = (cardOrg, source.Text);
        if (e.Archived)
            (run.Archived, run.Closed) = (run.Archived + 1, run.Closed + facts.Count);
        run.Facts += facts.Count;
        foreach (var f in facts.Where(f => f.IsLong))
            run.Long.Add($"{e.RealPath}:{f.SourceLines[0]}");

        // a card stored with empty facts is cut again even if unchanged: other facts align by hash and keep their ids
        if (card is not null && card.ContentHash == hash && card.IsArchived == e.Archived &&
            await SameOrgAsync(db, card, cardOrg, ct).ConfigureAwait(false)
            && !await HoldsEmptyFactAsync(db, card.Id, ct).ConfigureAwait(false))
        {
            // unchanged: nothing to write but a missing visibility and what holds its class
            card.HeldFromOrgId = heldFrom;
            await ShowAsync(db, card, directory, fileName, ct).ConfigureAwait(false);
            await CountMergesAsync(db, card, run, ct).ConfigureAwait(false);
            return;
        }

        run.Changed.Add(e.RealPath);

        // what the card held before, in file order, each position in the card's own wording
        var old = new List<(CardFact Position, Fact Fact)>();
        var oldKeys = new List<string>();
        var next = 0;
        long? movedFrom = null;
        var edited = card is not null && card.ContentHash != hash;
        var owner = CardOwner.Unshown;
        HubChanges? hub = null;
        if (card is null)
        {
            card = new Card { RealPath = e.RealPath };
            db.Cards.Add(card);
        }
        else
        {
            var plan = card.BodyPlan.StartsWith('{', StringComparison.Ordinal) ? StoredCards.Deserialize(card.BodyPlan) : null;
            var order = plan?.Segments.Where(s => s.Kind == SegmentKind.FactText && s.Fact is not null)
                .Select((s, i) => (Ordinal: s.Fact!.Value, i))
                .GroupBy(x => x.Ordinal).ToDictionary(g => g.Key, g => g.First().i) ?? [];
            old =
            [
                .. (await LiveAsync(db, card.Id, ct).ConfigureAwait(false))
                .OrderBy(x => order.GetValueOrDefault(x.Position.Ordinal, int.MaxValue)).ThenBy(x => x.Position.Ordinal)
            ];
            oldKeys =
            [
                .. old.Select(x => FactNormalizer.Hash(x.Position.TextVariant ?? x.Fact.Text,
                    x.Position.WhyVariant ?? x.Fact.Why,
                    x.Position.HowVariant ?? x.Fact.HowToApply,
                    plan is not null && plan.Layouts.TryGetValue(x.Position.Ordinal, out var layout) &&
                    IsExact(layout.Kind)))
            ];
            next = (await db.CardFacts.Where(x => x.CardId == card.Id).MaxAsync(x => (int?)x.Ordinal, ct)
                .ConfigureAwait(false) ?? -1) + 1;
            if (card.OrgId != cardOrg)
                movedFrom = card.OrgId;
            // for a card the hub owns, hub changes the file never carried are found before it replaces them: each becomes a conflict
            owner = await CardOwnership.OfAsync(db, card.Id, ct).ConfigureAwait(false);
            if (owner == CardOwner.Hub)
                hub = ChangesOf(e.RealPath,
                    await db.GeneratedFiles.FirstOrDefaultAsync(g => g.CardId == card.Id, ct).ConfigureAwait(false),
                    old);
        }

        var keys = facts.Select(f => FactNormalizer.Hash(f.Text, f.Why, f.HowToApply, IsExact(f.Layout.Kind))).ToList();
        var aligned = Align([
                .. old.Select((x, j) => new Words(oldKeys[j], x.Position.TextVariant ?? x.Fact.Text,
                    x.Position.WhyVariant ?? x.Fact.Why,
                    x.Position.HowVariant ?? x.Fact.HowToApply, hub?.Pending[j] ?? false))
            ],
            [.. facts.Select((f, i) => new Words(keys[i], f.Text, f.Why, f.HowToApply))]);
        // a kept or replaced fact keeps its position number; numbers are never reused
        var positions = aligned.Select(a => a.Old >= 0 ? old[a.Old].Position.Ordinal : next++).ToList();
        var ordinals = facts.Select((f, i) => (f.Ordinal, Position: positions[i]))
            .ToDictionary(x => x.Ordinal, x => x.Position);

        DateTimeOffset? lastWrite =
            e.Archived ? new DateTimeOffset(File.GetLastWriteTimeUtc(e.RealPath), TimeSpan.Zero) : null;
        var validFrom = lastWrite is { } w && w < now ? w : now;
        var closed = lastWrite is not null;
        var factType = type ?? FactType.Reference;
        card.OrgId = cardOrg;
        card.HeldFromOrgId = heldFrom;
        card.Slug = fm?.Name is { Length: > 0 } name ? name : Path.GetFileNameWithoutExtension(e.RealPath);
        card.Description = fm?.Description;
        card.Type = type;
        card.FrontmatterRaw = fm?.Raw;
        card.BodyPlan = StoredCards.Serialize(cut, o => ordinals[o]);
        (card.LineEnding, card.HasBom, card.EndsWithNewline) =
            (cut.Document.LineEnding, cut.Document.HasBom, cut.Document.EndsWithNewline);
        card.ContentHash = hash;
        card.IsArchived = e.Archived;
        card.ImportedAt = now;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        var (released, standing) = await WriteCardFactsAsync(db, now, new CardFactsWrite(card, e.RealPath, facts,
            aligned, old, keys, positions, cardOrg,
            factType, lastWrite, validFrom), scan, run, ct).ConfigureAwait(false);
        var taken = aligned.Where(a => a.Old >= 0).Select(a => a.Old).ToHashSet();
        for (var j = 0; j < old.Count; j++)
        {
            if (taken.Contains(j))
                continue;
            old[j].Position.IsRemoved = true;
            released.TryAdd(old[j].Fact.Id, (old[j].Fact, null, null));
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var left = new List<Fact>();
        foreach (var (fact, successor, joined) in released.Values)
        {
            var live = fact.ValidTo is null;
            await ReleaseAsync(db, now, card, fact, (successor, joined), "re-imported", owner == CardOwner.Hub,
                    scan.Classes, ct)
                .ConfigureAwait(false);
            if (live && fact.ValidTo is not null)
                left.Add(fact);
        }

        // facts naming a superseded or retired fact are marked at the end of this write
        run.Left.AddRange(left);
        if (hub is not null)
            Conflicts(db, now, card, hub, old, aligned, facts, standing, edited, scan.Classes, run);
        if (movedFrom is { } from)
            await MoveRowsAsync(db, card, from, scan.Classes, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await ShowAsync(db, card, directory, fileName, ct).ConfigureAwait(false);
        await CountMergesAsync(db, card, run, ct).ConfigureAwait(false);

        // the card must equal the file byte for byte when read back from the database (D93), not from tracked entities
        var rendered = await RenderStoredAsync(db, card.Id, ct).ConfigureAwait(false);
        var reproduced = bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(rendered));
        if (!reproduced)
            run.RoundTrip.Add($"{e.RealPath}: the rendering from the hub differs from the file");
        var held = await db.GeneratedFiles.FirstOrDefaultAsync(g => g.CardId == card.Id, ct).ConfigureAwait(false);
        if (reproduced && held is not null)
        {
            // the content held is the one it has just proved it reproduces
            (held.Content, held.ContentHash, held.GeneratedAt, held.OrgId) = (rendered, hash, now, card.OrgId);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        else if (await CardOwnership.OfAsync(db, card.Id, ct).ConfigureAwait(false) == CardOwner.Hub)
        {
            // a hub-owned card holds the file as read now, the base for the next back-flow; without a hash it is never written over
            await Generator.HoldAsync(db, card,
                reproduced ? rendered : (source.HasBom ? RoundTripCheck.Bom : "") + source.Text,
                reproduced ? hash : "", now, ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    private HubChanges ChangesOf(string path, GeneratedFile? held, IReadOnlyList<(CardFact Position, Fact Fact)> live)
    {
        var @base = held is null ? null : FileWords(path, held.Content);
        // a position with no words is not a change made by the hub
        return new HubChanges(@base,
        [
            .. live.Select(x =>
                !NoWords(x) && (@base is null ? x.Fact.SourceKind != CardSource : !@base.Contains(WordsOf(x))))
        ]);
    }

    private static bool NoWords((CardFact Position, Fact Fact) x)
    {
        return FactNormalizer.Normalize(x.Position.TextVariant ?? x.Fact.Text).Length == 0;
    }

    private static async Task<bool> HoldsEmptyFactAsync(MemoryDbContext db, long cardId, CancellationToken ct)
    {
        var texts = await (from cf in db.CardFacts
                           where cf.CardId == cardId && !cf.IsRemoved
                           join f in db.Facts on cf.FactId equals f.Id
                           select new { cf.TextVariant, f.Text }).ToListAsync(ct).ConfigureAwait(false);
        return texts.Any(x => FactNormalizer.Normalize(x.TextVariant ?? x.Text).Length == 0);
    }

    private HashSet<string> FileWords(string path, string text)
    {
        var bom = text.StartsWith(RoundTripCheck.Bom, StringComparison.Ordinal);
        var cut = _cutter.Cut(new CardParser().Parse(new CardSource(path, bom ? text[1..] : text, bom)));
        return [.. cut.Facts.Select(f => Joined(f.Text, f.Why, f.HowToApply))];
    }

    private static string WordsOf((CardFact Position, Fact Fact) x)
    {
        return Joined(x.Position.TextVariant ?? x.Fact.Text, x.Position.WhyVariant ?? x.Fact.Why,
            x.Position.HowVariant ?? x.Fact.HowToApply);
    }

    private static string Joined(string text, string? why, string? how)
    {
        return string.Join('\n', new[] { text, why, how }.Where(x => !string.IsNullOrEmpty(x)));
    }

    /// <summary>Records as conflicts the hub changes the file's version just replaced, including retired facts the file still holds.</summary>
    private static void Conflicts(MemoryDbContext db, DateTimeOffset now, Card card, HubChanges hub,
        IReadOnlyList<(CardFact Position, Fact Fact)> old,
        (int Old, bool Same)[] aligned, IReadOnlyList<CutFact> facts, IReadOnlyList<Fact> standing, bool edited,
        IReadOnlyDictionary<long, DataClass> classes,
        Run run)
    {
        var overridden = edited
            ? "the hub's wording was overridden by an edit of the file"
            : "the hub's change was not in the file yet when the card was re-read";
        var successor = aligned.Select((a, i) => (a, i)).Where(x => x.a.Old >= 0 && !x.a.Same)
            .ToDictionary(x => x.a.Old, x => x.i);
        var same = aligned.Where(a => a.Old >= 0 && a.Same).Select(a => a.Old).ToHashSet();
        for (var j = 0; j < old.Count; j++)
        {
            if (!hub.Pending[j] || same.Contains(j))
                continue;
            var fileFact = successor.TryGetValue(j, out var i) ? standing[i] : null;
            var fileText = fileFact is null ? "" : Joined(facts[i].Text, facts[i].Why, facts[i].HowToApply);
            Conflict(db, now, card, old[j].Fact, WordsOf(old[j]), fileFact, fileText, overridden, classes, run);
        }

        if (hub.Base is not { } @base)
            return;
        var live = old.Select(WordsOf).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < facts.Count; i++)
        {
            var words = Joined(facts[i].Text, facts[i].Why, facts[i].HowToApply);
            if (aligned[i].Old < 0 && @base.Contains(words) && !live.Contains(words))
                Conflict(db, now, card, null, "", standing[i], words,
                    "the hub had retired this fact; the edited file keeps it", classes, run);
        }
    }

    /// <summary>One conflict row, of the strictest organisation involved; its notice names the fact by id, never by words.</summary>
    private static void Conflict(MemoryDbContext db, DateTimeOffset now, Card card, Fact? hubFact, string hubText,
        Fact? fileFact, string fileText, string what,
        IReadOnlyDictionary<long, DataClass> classes, Run run)
    {
        var org = Stricter(Stricter(card.OrgId, hubFact?.OrgId ?? card.OrgId, classes), fileFact?.OrgId ?? card.OrgId,
            classes);
        var notice = $"{FileConflict.FileEditApplied}: {what}";
        db.Conflicts.Add(new FileConflict
        {
            OrgId = org, CardId = card.Id, HubFactId = hubFact?.Id, FileFactId = fileFact?.Id, HubText = hubText,
            FileText = fileText, Notice = notice,
            DetectedAt = now
        });
        run.Conflicts.Add(new CardConflict(card.RealPath,
            hubFact is null ? notice : $"{new FactRef(hubFact.Id)}: {notice}"));
    }

    private static bool IsExact(BlockKind kind)
    {
        return kind is BlockKind.Table or BlockKind.Code;
    }

    private static bool Fits(Fact fact, long org, FactType type, bool closed)
    {
        return fact.OrgId == org && fact.Type == type && fact.RetireReason is null &&
               (fact.ValidTo is not null) == closed;
    }

    private static Task<bool> HeldElsewhereAsync(MemoryDbContext db, long factId, long cardId, CancellationToken ct)
    {
        return db.CardFacts.AnyAsync(x => x.FactId == factId && x.CardId != cardId && !x.IsRemoved, ct);
    }

    /// <summary>Aligns a re-read card's facts with those it held.</summary>
    /// <remarks>
    /// <c>Same</c>: the normalised words are unchanged, wherever they moved. An edit is paired only on evidence, never by position alone:
    /// unambiguous text similarity or an unchanged why/how, or being the only change between the same two neighbours. Unpaired facts are
    /// retired or new.
    /// </remarks>
    private static (int Old, bool Same)[] Align(IReadOnlyList<Words> old, IReadOnlyList<Words> now)
    {
        var result = Enumerable.Repeat((Old: -1, Same: false), now.Count).ToArray();
        var byKey = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);
        for (var j = 0; j < old.Count; j++)
        {
            if (!byKey.TryGetValue(old[j].Key, out var same))
                byKey[old[j].Key] = same = new Queue<int>();
            same.Enqueue(j);
        }

        var kept = new bool[old.Count];
        for (var i = 0; i < now.Count; i++)
            if (byKey.TryGetValue(now[i].Key, out var same) && same.TryDequeue(out var j))
                (result[i], kept[j]) = ((j, true), true);
        var oldOpen = Enumerable.Range(0, old.Count).Where(j => !kept[j]).ToList();
        var newOpen = Enumerable.Range(0, now.Count).Where(i => result[i].Old < 0).ToList();
        if (oldOpen.Count == 0 || newOpen.Count == 0)
            return result;

        // each open fact's slot between unchanged neighbours, computed before any pairing
        var slotOfOld = oldOpen.ToDictionary(j => j, j => (Enumerable.Range(0, j).LastOrDefault(k => kept[k], -1),
            Enumerable.Range(j + 1, old.Count - j - 1).FirstOrDefault(k => kept[k], old.Count)));
        var slotOfNew = newOpen.ToDictionary(i => i, i => (
            Enumerable.Range(0, i).Where(k => result[k].Same).Select(k => result[k].Old).LastOrDefault(-1),
            Enumerable.Range(i + 1, now.Count - i - 1).Where(k => result[k].Same).Select(k => result[k].Old)
                .FirstOrDefault(old.Count)));

        // unambiguous pairs first: taking one can make another unambiguous
        var oldGrams = oldOpen.ToDictionary(j => j, j => Bigrams(old[j].Text));
        var newGrams = newOpen.ToDictionary(i => i, i => Bigrams(now[i].Text));
        var scores = new Dictionary<(int I, int J), double>();
        foreach (var i in newOpen)
            foreach (var j in oldOpen)
            {
                var score = Dice(newGrams[i], oldGrams[j]);
                if (SameField(now[i].Why, old[j].Why) || SameField(now[i].How, old[j].How))
                    score = Math.Max(score, SameFactSimilarity);
                if (score >= SameFactSimilarity)
                    scores[(i, j)] = score;
            }

        var candidates = scores.Keys.SelectMany(k => new[] { (New: true, Index: k.I), (New: false, Index: k.J) })
            .ToHashSet();
        var (newTaken, oldTaken) = (new HashSet<int>(), new HashSet<int>());
        for (var progress = true; progress;)
        {
            progress = false;
            foreach (var ((i, j), score) in scores
                         .Where(s => !newTaken.Contains(s.Key.I) && !oldTaken.Contains(s.Key.J))
                         .OrderByDescending(s => s.Value).ThenBy(s => s.Key.I).ThenBy(s => s.Key.J).ToList())
            {
                if (newTaken.Contains(i) || oldTaken.Contains(j))
                    continue;
                var rival = scores.Where(s =>
                        s.Key.I == i != (s.Key.J == j) && !newTaken.Contains(s.Key.I) && !oldTaken.Contains(s.Key.J))
                    .Select(s => s.Value).DefaultIfEmpty(0).Max();
                if (rival > score - SimilarityMargin)
                    continue; // ambiguous for now
                (result[i], progress) = ((j, false), true);
                newTaken.Add(i);
                oldTaken.Add(j);
            }
        }

        // one old and one new fact alone in one slot, neither a candidate elsewhere
        foreach (var slot in slotOfOld.Values.Distinct())
        {
            var olds = slotOfOld.Where(x => x.Value == slot).Select(x => x.Key).ToList();
            var news = slotOfNew.Where(x => x.Value == slot).Select(x => x.Key).ToList();
            if (olds.Count == 1 && news.Count == 1 && !old[olds[0]].Pending && !candidates.Contains((false, olds[0])) &&
                !candidates.Contains((true, news[0])))
                result[news[0]] = (olds[0], false);
        }

        return result;
    }

    private static bool SameField(string? a, string? b)
    {
        return !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
               string.Equals(Squash(a), Squash(b), StringComparison.Ordinal);
    }

    private static string Squash(string text)
    {
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    }

    private static Dictionary<string, int> Bigrams(string text)
    {
        var t = Squash(text);
        var grams = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var k = 0; k + 1 < t.Length; k++)
        {
            var g = t.Substring(k, 2);
            grams[g] = grams.GetValueOrDefault(g) + 1;
        }

        return grams;
    }

    private static double Dice(Dictionary<string, int> a, Dictionary<string, int> b)
    {
        var total = a.Values.Sum() + b.Values.Sum();
        if (total == 0)
            return 0;
        var common = a.Sum(x => Math.Min(x.Value, b.GetValueOrDefault(x.Key)));
        return 2.0 * common / total;
    }

    /// <summary>The organisation a card ends with when not every input was read: what cannot be read cannot lower a class.</summary>
    /// <remarks>Never below an unread directory's visibility; when <paramref name="frozen"/>, never below the card or any visibility.</remarks>
    private static async Task<long> FloorAsync(MemoryDbContext db, Card card, long org, Scan scan, bool frozen,
        CancellationToken ct)
    {
        org = Kept(org, card.OrgId, frozen, scan.Classes);
        var shown = await (from v in db.CardVisibilities
                           where v.CardId == card.Id && !v.IsRemoved
                           join d in db.Directories on v.DirectoryId equals d.Id
                           select new { d.Path, DirectoryOrg = d.OrgId, v.OrgId, v.FileName }).ToListAsync(ct).ConfigureAwait(false);
        foreach (var x in shown)
        {
            if (scan.Listings.TryGetValue(x.Path, out var listing)
                && (listing.ProvesGone(x.FileName) || (!frozen && scan.Entries.Any(e =>
                    PathComparer.Equals(e.Root.Path, x.Path) && PathComparer.Equals(e.RealPath, card.RealPath)))))
                continue; // proven gone from this directory, or seen through it in a run that read every input
            org = Stricter(Stricter(org, x.DirectoryOrg, scan.Classes), x.OrgId, scan.Classes);
        }

        return org;
    }

    /// <summary>The personal organisation a card returns to once its words name no work term; null when it stays.</summary>
    /// <remarks>
    /// The work-term raise is not sticky, but lowering needs a full read: terms loaded, every root read, the card not held for an
    /// unread input and no fact written by a hub writer.
    /// </remarks>
    private async Task<long?> LoweredAsync(MemoryDbContext db, Card card, Entry e, Scan scan, CancellationToken ct)
    {
        if (!workTerms.Loaded || scan.Unseen is not null || card.HeldFromOrgId is not null ||
            scan.IndexUnread.Contains(e.RealPath)
            || scan.Classes.GetValueOrDefault(e.OrgId, DataClass.Work) != DataClass.Personal ||
            !MoreStrict(card.OrgId, e.OrgId, scan.Classes))
            return null;
        if ((await HubWrittenOrgsAsync(db, card, ct).ConfigureAwait(false)).Count > 0)
            return null;
        var org = await FloorAsync(db, card, e.OrgId, scan, false, ct).ConfigureAwait(false);
        return scan.Classes.GetValueOrDefault(org, DataClass.Work) == DataClass.Personal ? org : null;
    }

    /// <summary>The organisations of the card's live facts a hub writer wrote (any source but a card's file).</summary>
    private static async Task<List<long>> HubWrittenOrgsAsync(MemoryDbContext db, Card card, CancellationToken ct)
    {
        return await (from x in db.CardFacts
                      where x.CardId == card.Id && !x.IsRemoved
                      join f in db.Facts on x.FactId equals f.Id
                      where f.SourceKind != CardSource
                      select f.OrgId).Distinct().ToListAsync(ct).ConfigureAwait(false);
    }

    private static async Task<bool> SameOrgAsync(MemoryDbContext db, Card card, long cardOrg, CancellationToken ct)
    {
        return card.OrgId == cardOrg && !await db.CardFacts
            .AnyAsync(x => x.CardId == card.Id && !x.IsRemoved && x.OrgId != cardOrg, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A card that changes organisation takes its visibilities along and, when stricter, its removed positions and own retired facts, so
    /// nothing of a work card stays personal.
    /// </summary>
    private static async Task MoveRowsAsync(MemoryDbContext db, Card card, long from,
        IReadOnlyDictionary<long, DataClass> classes, CancellationToken ct)
    {
        var raised = Stricter(from, card.OrgId, classes) != from;
        foreach (var v in await db.CardVisibilities
                     .Where(v => v.CardId == card.Id && v.OrgId != card.OrgId && (raised || !v.IsRemoved))
                     .ToListAsync(ct).ConfigureAwait(false))
            v.OrgId = card.OrgId;
        if (!raised)
            return;
        foreach (var x in await db.CardFacts.Where(x => x.CardId == card.Id && x.OrgId != card.OrgId).ToListAsync(ct)
                     .ConfigureAwait(false))
            x.OrgId = card.OrgId;
        var mine = await db.Facts.Where(f => f.SourceKind == CardSource && f.SourceRef == card.RealPath &&
                                             f.OrgId != card.OrgId
                                             && !db.CardFacts.Any(x => x.FactId == f.Id && x.CardId != card.Id))
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var f in mine)
            f.OrgId = card.OrgId;
    }

    /// <summary>A card lets go of a fact; a fact no position holds is retired.</summary>
    /// <remarks>
    /// An edit's successor inherits reasons, kind and check; a standing fact an edit joined takes the reasons only. Facts from other
    /// sources are never retired here.
    /// </remarks>
    private static async Task ReleaseAsync(MemoryDbContext db, DateTimeOffset now, Card card, Fact fact,
        (Fact? Successor, Fact? Joined) after, string reason, bool hubOwned,
        IReadOnlyDictionary<long, DataClass> classes, CancellationToken ct)
    {
        var holders = await (from x in db.CardFacts
                             where x.FactId == fact.Id && !x.IsRemoved
                             join c in db.Cards on x.CardId equals c.Id
                             orderby x.CardId, x.Ordinal
                             select new { Position = x, c.RealPath }).ToListAsync(ct).ConfigureAwait(false);
        if (holders.Count > 0)
        {
            if (fact.SourceKind != CardSource || !PathComparer.Equals(fact.SourceRef, card.RealPath) ||
                holders.Any(h => h.Position.CardId == card.Id))
                return;
            var own = holders.Select(h => (h.Position, Text: h.Position.TextVariant ?? fact.Text,
                Why: h.Position.WhyVariant ?? fact.Why,
                How: h.Position.HowVariant ?? fact.HowToApply)).ToList();
            if (!string.Equals(fact.Text, own[0].Text, StringComparison.Ordinal))
                fact.Text = own[0].Text;
            if (!string.Equals(fact.Why, own[0].Why, StringComparison.Ordinal))
                fact.Why = own[0].Why;
            if (!string.Equals(fact.HowToApply, own[0].How, StringComparison.Ordinal))
                fact.HowToApply = own[0].How;
            (fact.SourceRef, fact.UpdatedAt) = (holders[0].RealPath, now);
            foreach (var (position, text, why, how) in own)
                (position.TextVariant, position.WhyVariant, position.HowVariant) = (Variant(text, fact.Text),
                    Variant(why, fact.Why), Variant(how, fact.HowToApply));
            return;
        }

        // a fact the hub wrote into a hub-owned card is retired by the file's edit like any other; in a card whose file is the truth it
        // goes back to being a fact of no card
        if (fact.SourceKind != CardSource && !hubOwned)
            return;
        reason = HandOver(now, fact, after, reason, classes);

        if (fact.ValidTo is null)
            (fact.ValidTo, fact.RetireReason, fact.UpdatedAt) = (now, reason, now);
        else if (fact.RetireReason is null)
            (fact.RetireReason, fact.UpdatedAt) = (reason, now);
    }

    /// <summary>Removes a gone card's live positions and releases their facts.</summary>
    /// <returns>The retired facts.</returns>
    private static async Task<List<Fact>> DropPositionsAsync(MemoryDbContext db, DateTimeOffset now, Card card,
        string reason, bool hubOwned, CancellationToken ct)
    {
        var positions = await db.CardFacts.Where(x => x.CardId == card.Id && !x.IsRemoved).ToListAsync(ct)
            .ConfigureAwait(false);
        foreach (var old in positions)
            old.IsRemoved = true;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var left = new List<Fact>();
        foreach (var factId in positions.Select(p => p.FactId).Distinct())
        {
            var fact = await db.Facts.SingleAsync(x => x.Id == factId, ct).ConfigureAwait(false);
            var live = fact.ValidTo is null;
            await ReleaseAsync(db, now, card, fact, (null, null), reason, hubOwned, NoClasses, ct).ConfigureAwait(false);
            if (live && fact.ValidTo is not null)
                left.Add(fact);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return left;
    }

    /// <summary>Removes visibilities of files the listing proves gone; an unlistable directory changes nothing.</summary>
    /// <remarks>A card nobody shows loses its positions and unshared facts, and its hash, so a returning file is imported again.</remarks>
    private async Task RemoveVanishedAsync(MemoryDbContext db, DateTimeOffset now, MemoryDirectory directory,
        IReadOnlySet<string> present, Listing listing,
        Scan scan, Run run, CancellationToken ct)
    {
        var shown = await (from v in db.CardVisibilities
                           where v.DirectoryId == directory.Id && !v.IsRemoved
                           join c in db.Cards on v.CardId equals c.Id
                           select new { v, c }).ToListAsync(ct).ConfigureAwait(false);
        foreach (var x in shown.Where(x => !present.Contains(x.c.RealPath) && listing.ProvesGone(x.v.FileName)))
        {
            var owner = await CardOwnership.OfAsync(db, x.c.Id, ct)
                .ConfigureAwait(false); // before this directory lets it go
            x.v.IsRemoved = true;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            if (await db.CardVisibilities.AnyAsync(v => v.CardId == x.c.Id && !v.IsRemoved, ct).ConfigureAwait(false))
                continue;
            // the file is now read as an index, not deleted: reported apart
            var nowAnIndex = scan.IndexesShown.ContainsKey(x.c.RealPath);
            (nowAnIndex ? run.NowIndexes : run.Gone).Add(x.c.RealPath);
            if (owner == CardOwner.Hub)
            {
                // hub changes the file never carried go with the card: each becomes a conflict
                var live = await LiveAsync(db, x.c.Id, ct).ConfigureAwait(false);
                var changes = ChangesOf(x.c.RealPath,
                    await db.GeneratedFiles.FirstOrDefaultAsync(g => g.CardId == x.c.Id, ct).ConfigureAwait(false),
                    live);
                for (var j = 0; j < live.Count; j++)
                    if (changes.Pending[j])
                        Conflict(db, now, x.c, live[j].Fact, WordsOf(live[j]), null, "",
                            nowAnIndex
                                ? "the card file became an index before the hub's change reached it"
                                : "the card file was deleted before the hub's change reached it",
                            scan.Classes, run);
            }

            var left = await DropPositionsAsync(db, now, x.c, nowAnIndex ? NowAnIndex : "card file gone",
                owner == CardOwner.Hub, ct).ConfigureAwait(false);
            run.Left.AddRange(left);
            x.c.ContentHash = "";
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    private static void Merged(Run run, long factId, string hash, IEnumerable<string> cards)
    {
        if (!run.Merged.TryGetValue(factId, out var merged))
            run.Merged[factId] = merged = (hash, new HashSet<string>(PathComparer));
        merged.Cards.UnionWith(cards);
    }

    private static async Task CountMergesAsync(MemoryDbContext db, Card card, Run run, CancellationToken ct)
    {
        var rows = await (from cf in db.CardFacts
                          where cf.CardId == card.Id && !cf.IsRemoved
                          join f in db.Facts on cf.FactId equals f.Id
                          join other in db.CardFacts on cf.FactId equals other.FactId
                          where !other.IsRemoved && other.CardId != card.Id
                          join oc in db.Cards on other.CardId equals oc.Id
                          select new { f.Id, f.NormalizedHash, oc.RealPath }).ToListAsync(ct).ConfigureAwait(false);
        foreach (var r in rows)
            Merged(run, r.Id, r.NormalizedHash, [card.RealPath, r.RealPath]);
    }

    /// <summary>No write when the visibility already has this name and organisation.</summary>
    private static async Task ShowAsync(MemoryDbContext db, Card card, MemoryDirectory directory, string fileName,
        CancellationToken ct)
    {
        var seen = await db.CardVisibilities
            .FirstOrDefaultAsync(v => v.CardId == card.Id && v.DirectoryId == directory.Id && !v.IsRemoved, ct)
            .ConfigureAwait(false);
        if (seen is null)
        {
            db.CardVisibilities.Add(new CardVisibility
            { CardId = card.Id, DirectoryId = directory.Id, OrgId = card.OrgId, FileName = fileName });
        }
        else
        {
            if (!string.Equals(seen.FileName, fileName, StringComparison.Ordinal))
                seen.FileName = fileName;
            if (seen.OrgId != card.OrgId)
                seen.OrgId = card.OrgId;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Stores the index lines; a line is of the strictest of the file's floor, its listed cards and a work term in it.</summary>
    /// <param name="indexName">Empty for <c>MEMORY.md</c>, else the nested index's name.</param>
    /// <param name="floor">The index file's organisation.</param>
    private async Task StoreIndexAsync(MemoryDbContext db, MemoryDirectory directory, string indexName,
        string indexPath, IndexDocument index, long floor, Scan scan,
        Run run, CancellationToken ct)
    {
        var folder = indexName[..(indexName.LastIndexOf('/', StringComparison.Ordinal) + 1)];
        var lines = await db.IndexLines
            .Where(l => l.DirectoryId == directory.Id && l.IndexName == indexName && !l.IsRemoved)
            .OrderBy(l => l.Ordinal)
            .ToListAsync(ct).ConfigureAwait(false);
        var shown = (await (from v in db.CardVisibilities
                            where v.DirectoryId == directory.Id && !v.IsRemoved
                            join c in db.Cards on v.CardId equals c.Id
                            select new { v.FileName, c.OrgId }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(x => x.FileName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().OrgId,
                StringComparer.OrdinalIgnoreCase);
        var files = index.Lines.Select(l => JsonSerializer.Serialize(l.Entries.Select(x => x.File).ToList())).ToList();
        // what each line itself shows: its listed cards' organisations and a work term
        var cards = index.Lines.Select(l => l.Entries
            .Select(x => Listed(folder, x.File) is { } name && shown.TryGetValue(name, out var org) ? org : (long?)null)
            .OfType<long>().ToList()).ToList();
        var terms = index.Lines.Select(l => TermOrg(l.Raw, indexPath, scan, run)).ToList();

        IReadOnlyList<long> Content(int i)
        {
            return [.. cards[i], .. terms[i] is { } term ? [term] : Array.Empty<long>()];
        }

        if (lines.Count == index.Lines.Count && lines.Select(l => (l.Raw, l.Files))
                .SequenceEqual(index.Lines.Select((l, i) => (l.Raw, files[i]))))
        {
            for (var i = 0; i < lines.Count; i++)
                Set(lines[i], l => l.OrgId, scan.Frozen
                    ? FrozenLineOrg(Content(i), lines[i].OrgId, floor, scan.Classes)
                    : ChooseOrg([floor, .. Content(i)], scan.Classes));
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return;
        }

        foreach (var old in lines)
            old.IsRemoved = true;
        // a run that may not lower keeps what a rewritten line held; an edited line takes the strictest replaced line
        var was = new long?[index.Lines.Count];
        if (scan.Frozen && lines.Count > 0)
        {
            var held = ChooseOrg([.. lines.Select(l => l.OrgId)], scan.Classes);
            var own = lines.GroupBy(l => l.Raw, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => new Queue<long>(g.Select(l => l.OrgId)), StringComparer.Ordinal);
            for (var i = 0; i < was.Length; i++)
                was[i] = own.TryGetValue(index.Lines[i].Raw, out var same) && same.Count > 0 ? same.Dequeue() : held;
        }

        var orgs = Enumerable.Range(0, index.Lines.Count).Select(i => scan.Frozen
            ? FrozenLineOrg(Content(i), was[i], floor, scan.Classes)
            : ChooseOrg([floor, .. Content(i)], scan.Classes)).ToList();
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var next = (await db.IndexLines.Where(l => l.DirectoryId == directory.Id).MaxAsync(l => (int?)l.Ordinal, ct)
            .ConfigureAwait(false) ?? -1) + 1;
        for (var i = 0; i < index.Lines.Count; i++)
            db.IndexLines.Add(new IndexLine
            {
                DirectoryId = directory.Id, IndexName = indexName, OrgId = orgs[i], Ordinal = next + i,
                Raw = index.Lines[i].Raw, Files = files[i]
            });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private async Task<Links> ResolveAllAsync(MemoryDbContext db, Run run, CancellationToken ct)
    {
        var visible = await (from c in db.Cards
                             where db.CardVisibilities.Any(v => v.CardId == c.Id && !v.IsRemoved)
                             select new LinkTarget(c.RealPath, c.Slug, c.OrgId)).ToListAsync(ct).ConfigureAwait(false);
        var resolved = new List<(string, string, int, LinkResolution)>();
        var (dangling, ambiguous) = (new List<DanglingLink>(), new List<AmbiguousLink>());
        foreach (var (path, (org, text)) in run.Cards.OrderBy(c => c.Key, StringComparer.Ordinal))
            foreach (var edge in ParseOrReport(_linkParser, new ParseInput(path, text, org), run).Edges)
            {
                var to = LinkResolver.Resolve(path, org, edge.To.Key, visible);
                resolved.Add((path, edge.To.Key, edge.Line ?? 0, to));
                if (to.IsResolved)
                    continue;
                if (to.Candidates.Count == 0)
                    dangling.Add(new DanglingLink(path, edge.To.Key, edge.Line ?? 0));
                else
                    ambiguous.Add(new AmbiguousLink(path, edge.To.Key, to.Candidates));
            }

        return new Links(resolved, dangling, ambiguous);
    }

    private static NodeRef Target(string slug, LinkResolution to)
    {
        return to.IsResolved ? CardNode(to.Target!) : new NodeRef(NodeKinds.CardRef, slug);
    }

    private static NodeDraft Unresolved(string slug)
    {
        return new NodeDraft(new NodeRef(NodeKinds.CardRef, slug), slug, true);
    }

    private static NodeRef FactNode(Fact fact)
    {
        return new NodeRef(NodeKinds.Fact, new FactRef(fact.Id).ToString());
    }

    /// <summary>A card's graph node, keyed by the normalised real path.</summary>
    public static NodeRef CardNode(string realPath)
    {
        return new NodeRef(NodeKinds.Card, CardFingerprinter.NodeKey(realPath));
    }

    private static string Label(string text)
    {
        return text.Length <= 80 ? text.Split('\n')[0] : text[..77].Split('\n')[0] + "...";
    }

    private static async Task<IReadOnlyList<(CardFact Position, Fact Fact)>> LiveAsync(MemoryDbContext db, long cardId,
        CancellationToken ct)
    {
        return
        [
            .. (await (from cf in db.CardFacts
                where cf.CardId == cardId && !cf.IsRemoved
                join f in db.Facts on cf.FactId equals f.Id
                orderby cf.Ordinal
                select new { cf, f }).ToListAsync(ct).ConfigureAwait(false)).Select(x => (x.cf, x.f))
        ];
    }

    /// <summary>Rendered from the rows as stored, untracked, not from the values in memory.</summary>
    private static async Task<string> RenderStoredAsync(MemoryDbContext db, long cardId, CancellationToken ct)
    {
        var card = await db.Cards.AsNoTracking().SingleAsync(c => c.Id == cardId, ct).ConfigureAwait(false);
        var live = await (from cf in db.CardFacts.AsNoTracking()
                          where cf.CardId == cardId && !cf.IsRemoved
                          join f in db.Facts.AsNoTracking() on cf.FactId equals f.Id
                          orderby cf.Ordinal
                          select new { cf, f }).ToListAsync(ct).ConfigureAwait(false);
        return StoredCards.Render(card, [.. live.Select(x => (x.cf, x.f))]);
    }

    private static MemoryImportReport Report(bool dryRun, Run run, Links links, Scan scan)
    {
        var names = scan.Orgs.ToDictionary(o => o.Id, o => o.Name);
        var perOrg = run.Cards.Values.GroupBy(c => c.OrgId).Where(g => names.ContainsKey(g.Key))
            .ToDictionary(g => names[g.Key], g => g.Count(), StringComparer.Ordinal);
        return new MemoryImportReport(dryRun, run.Directories, run.WithoutIndex, run.Cards.Count, run.Junctions,
            run.Archived, run.Facts, run.Closed,
            [.. run.Coverage.OrderBy(c => c.RealPath, StringComparer.Ordinal)], [.. links.Dangling],
            [.. links.Ambiguous],
            [
                .. run.Merged.Values.Where(m => m.Cards.Count > 1).Select(m =>
                        new MergedFact(m.Hash, [.. m.Cards.Order(StringComparer.Ordinal)], m.Cards.Count))
                    .OrderBy(m => m.NormalizedHash, StringComparer.Ordinal)
                    .ThenBy(m => m.Cards[0], StringComparer.Ordinal)
            ],
            [.. run.Unindexed], [.. run.Long], [.. run.RoundTrip], [.. run.Untyped], perOrg,
            [.. run.Unreadable.OrderBy(u => u.Path, StringComparer.Ordinal)],
            [.. run.Gone.Distinct(PathComparer).Order(StringComparer.Ordinal)])
        {
            WorkTermTimeouts = [.. run.TermTimeouts.Order(StringComparer.Ordinal)],
            ParseTimeouts = [.. run.ParseTimeouts],
            OrgsHeld = [.. run.OrgsHeld.Order(StringComparer.Ordinal)],
            ArchiveConflicts = scan.ArchiveConflicts,
            Conflicts = [.. run.Conflicts],
            NowIndexes = [.. run.NowIndexes.Distinct(PathComparer).Order(StringComparer.Ordinal)],
            SourceLines = run.SourceLines,
            LinesLanded = run.LinesLanded
        };
    }

    /// <summary>A search out of time counts as a hit (fail closed) and is reported.</summary>
    private long? TermOrg(string text, string what, Scan scan, Run run)
    {
        WorkTermHit? hit;
        try
        {
            hit = workTerms.Match(text);
        }
        catch (RegexMatchTimeoutException)
        {
            if (!run.TermTimeouts.Contains(what))
                run.TermTimeouts.Add(what);
            return StrictestOrg(scan);
        }

        if (hit is null)
            return null;
        if (hit.TimedOut && !run.TermTimeouts.Contains(what))
            run.TermTimeouts.Add(what);
        return scan.Orgs.FirstOrDefault(o => string.Equals(o.Name, hit.Org, StringComparison.OrdinalIgnoreCase))?.Id
               ?? throw new RefusedException(
                   $"work term organisation '{hit.Org}' does not exist; fix Memory:WorkTerms");
    }

    /// <summary>A parse out of time finds nothing and the card is reported.</summary>
    private static ParseResult ParseOrReport(IGraphParser parser, ParseInput input, Run run)
    {
        try
        {
            return parser.Parse(input);
        }
        catch (RegexMatchTimeoutException)
        {
            run.ParseTimeouts.Add(input.Path);
            return ParseResult.Empty;
        }
    }

    private static long StrictestOrg(Scan scan)
    {
        return scan.Orgs.OrderByDescending(o => o.DataClass).ThenBy(o => o.Id).First().Id;
    }

    private static FactType? ParseType(string? type)
    {
        return type is { Length: > 0 } && type.All(char.IsAsciiLetter) &&
               Enum.TryParse<FactType>(type, true, out var t) && Enum.IsDefined(t)
            ? t
            : null;
    }

    private static string? Variant(string? own, string? kept)
    {
        return own is not null && !string.Equals(own, kept, StringComparison.Ordinal) ? own : null;
    }

    private static string Hash(byte[] bytes)
    {
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static string DirectoryKey(string path)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>The errors of reading one file or directory: reported, never stopping the run.</summary>
    private static bool IsIo(Exception ex)
    {
        return ex is IOException or UnauthorizedAccessException;
    }

    /// <summary>
    /// The floor of every imported row: what the run computes, and in a frozen run never less strict than what the row holds (a tie
    /// keeps it).
    /// </summary>
    private static long Kept(long computed, long? stored, bool frozen, IReadOnlyDictionary<long, DataClass> classes)
    {
        return frozen && stored is { } held ? ChooseOrg([held, computed], classes) : computed;
    }

    /// <summary>
    /// A line's organisation in a frozen run: never below any candidate; ties go to the listed cards, a work term, the old line,
    /// then the floor.
    /// </summary>
    private static long FrozenLineOrg(IReadOnlyList<long> content, long? held, long floor,
        IReadOnlyDictionary<long, DataClass> classes)
    {
        return ChooseOrg([.. content, .. held is { } h ? [h] : Array.Empty<long>(), floor], classes);
    }

    /// <summary>The strictest data class among the candidates, the first of that class; unknown counts as work.</summary>
    private static long ChooseOrg(IReadOnlyList<long> candidates, IReadOnlyDictionary<long, DataClass> classes)
    {
        var strictest = candidates.Max(c => classes.GetValueOrDefault(c, DataClass.Work));
        return candidates.First(c => classes.GetValueOrDefault(c, DataClass.Work) == strictest);
    }

    /// <summary>The stricter of the two, <paramref name="a"/> on a tie; unknown counts as work.</summary>
    private static long Stricter(long a, long b, IReadOnlyDictionary<long, DataClass> classes)
    {
        return classes.GetValueOrDefault(b, DataClass.Work) > classes.GetValueOrDefault(a, DataClass.Work) ? b : a;
    }

    private static bool MoreStrict(long a, long b, IReadOnlyDictionary<long, DataClass> classes)
    {
        return classes.GetValueOrDefault(a, DataClass.Work) > classes.GetValueOrDefault(b, DataClass.Work);
    }

    /// <summary>Sets a property only when it differs, so an unchanged row writes no log row.</summary>
    private static void Set<TRow, T>(TRow d, Expression<Func<TRow, T>> property, T value)
    {
        var member = (PropertyInfo)((MemberExpression)property.Body).Member;
        if (!EqualityComparer<T>.Default.Equals((T)member.GetValue(d)!, value))
            member.SetValue(d, value);
    }

    private sealed record Root(MemoryRoot Config, string Path, long OrgId, long? ProjectId);

    /// <summary>One card file as a root shows it; <c>Archived</c> only when every entry of the real file is archived.</summary>
    private sealed record Entry(Root Root, long OrgId, string Path, string RealPath, string FileName, bool Archived);

    /// <summary>What listing one root showed; a directory name ends with <c>/</c>, the root's is empty.</summary>
    private sealed class Listing
    {
        public HashSet<string> Listed { get; } = new(PathComparer);

        /// <summary>Directories that could not be listed (absent target, access denied, any IO error).</summary>
        public HashSet<string> Failed { get; } = new(PathComparer);

        public HashSet<string> Unresolved { get; } = new(PathComparer);

        /// <summary>True only when the nearest known directory above the file was listed and does not show it.</summary>
        public bool ProvesGone(string file)
        {
            if (Unresolved.Contains(file))
                return false;
            for (var dir = file[..(file.LastIndexOf('/', StringComparison.Ordinal) + 1)]; ;
                 dir = dir[..(dir.LastIndexOf('/', dir.Length - 2, StringComparison.Ordinal) + 1)])
            {
                if (Failed.Contains(dir))
                    return false;
                if (Listed.Contains(dir))
                    return true;
                if (dir.Length == 0)
                    return false;
            }
        }
    }

    /// <summary>What the roots show, before anything is read.</summary>
    /// <param name="Unseen">The strictest organisation of a root not read in full; while set, no card is lowered.</param>
    /// <param name="IndexUnread">Paths whose index was not read: a new card among them is classed the strictest.</param>
    private sealed record Scan(
        IReadOnlyList<OrgView> Orgs,
        IReadOnlyDictionary<long, DataClass> Classes,
        IReadOnlyList<Root> Roots,
        IReadOnlyList<Entry> Entries,
        IReadOnlySet<string> ProjectKeys,
        IReadOnlyDictionary<string, string?> RepoOf,
        IReadOnlyList<UnreadableCard> Unreadable,
        IReadOnlyDictionary<string, Listing> Listings,
        IReadOnlyDictionary<string, IReadOnlyList<string>> Texts,
        IReadOnlyList<string> ArchiveConflicts,
        IReadOnlyDictionary<string, IndexRead> Indexes,
        long? Unseen,
        IReadOnlySet<string> IndexUnread,
        IReadOnlyDictionary<string, IReadOnlyList<NestedRead>> Nested,
        IReadOnlyDictionary<string, IReadOnlySet<string>> Listed)
    {
        /// <summary><see cref="MemoryImportOptions.HoldOrganisations" />: nothing is classed lower than the hub holds it.</summary>
        public bool Hold { get; init; }

        public bool AllRead { get; init; }

        /// <summary>The least organisation of a new card; null when no unread or incomplete root could show it.</summary>
        public long? NewCardFloor { get; init; }

        /// <summary>No organisation is lowered: a root was not read in full, or a back-flow holds organisations.</summary>
        public bool Frozen => Unseen is not null || Hold;

        public IReadOnlyDictionary<string, (long OrgId, IReadOnlyList<string> Names)> IndexesShown { get; init; } =
            new Dictionary<string, (long, IReadOnlyList<string>)>();
    }

    /// <summary>A root's index as one read saw it: absent, parsed or unreadable.</summary>
    private sealed record IndexRead(bool Exists, IndexDocument? Document, string? Error)
    {
        public static IndexRead None { get; } = new(false, null, null);
    }

    private sealed record NestedRead(string Name, string Path, string RealPath, IndexRead Read)
    {
        public string Folder => Name[..(Name.LastIndexOf('/', StringComparison.Ordinal) + 1)];
    }

    /// <summary>Thrown in the dry run's transaction so the writer rolls everything back.</summary>
#pragma warning disable CA1064 // private to the importer: it never leaves ImportAsync
    private sealed class DryRunRollback(MemoryImportReport report) : Exception("dry run")
#pragma warning restore CA1064
    {
        public MemoryImportReport Report { get; } = report;
    }

    /// <summary>What phase 1 learnt, for the report and phase 2.</summary>
    private sealed class Run(IEnumerable<UnreadableCard> unreadable)
    {
        public int Archived;
        public int Closed;
        public int Directories;
        public int Facts;
        public int Junctions;
        public int LinesLanded;

        public int SourceLines;

        public int WithoutIndex;

        /// <summary>The facts this run created, for their default checks after the writes.</summary>
        public List<long> Created { get; } = [];

        /// <summary>The facts the current write superseded or retired, for its one cascade.</summary>
        public List<Fact> Left { get; } = [];

        /// <summary>Real paths met in this run (first sightings), whatever came of them.</summary>
        public HashSet<string> Seen { get; } = new(PathComparer);

        /// <summary>Real paths imported or found unchanged in this run, with the card's organisation and decoded text.</summary>
        public Dictionary<string, (long OrgId, string Text)> Cards { get; } = new(PathComparer);

        public HashSet<string> Changed { get; } = new(PathComparer);

        public List<CoverageFailure> Coverage { get; } = [];

        public List<UnindexedCard> Unindexed { get; } = [];
        public List<string> Long { get; } = [];
        public List<string> RoundTrip { get; } = [];
        public List<string> Untyped { get; } = [];
        public List<UnreadableCard> Unreadable { get; } = [.. unreadable];
        public List<string> Gone { get; } = [];
        public List<string> NowIndexes { get; } = [];
        public List<string> TermTimeouts { get; } = [];
        public SortedSet<string> ParseTimeouts { get; } = new(StringComparer.Ordinal);
        public HashSet<string> OrgsHeld { get; } = new(PathComparer);
        public Dictionary<long, (string Hash, HashSet<string> Cards)> Merged { get; } = [];
        public List<CardConflict> Conflicts { get; } = [];

        public void Covered(string realPath, CardDocument document, CoverageReport coverage)
        {
            var lines = document.Lines.Count;
            var lost = coverage.IsComplete ? 0 : coverage.LostLines.Count(l => l <= lines);
            SourceLines += lines;
            LinesLanded += lines - lost;
            if (!coverage.IsComplete)
                Coverage.Add(new CoverageFailure(realPath, coverage.LostLines));
        }
    }

    /// <summary>Which live positions hold words the file never carried. Without held content, every hub-written fact counts.</summary>
    private sealed record HubChanges(IReadOnlySet<string>? Base, bool[] Pending);

    /// <summary>One fact as the alignment sees it. <c>Pending</c>: a hub change the file never carried, so it pairs only on identity.</summary>
    private readonly record struct Words(string Key, string Text, string? Why, string? How, bool Pending = false);

    private sealed record Links(
        IReadOnlyList<(string Card, string Slug, int Line, LinkResolution To)> Resolved,
        IReadOnlyList<DanglingLink> Dangling,
        IReadOnlyList<AmbiguousLink> Ambiguous);
}