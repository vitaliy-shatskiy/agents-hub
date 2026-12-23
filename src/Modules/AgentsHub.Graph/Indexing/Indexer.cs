using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Storage;
using AgentsHub.Ubt;

namespace AgentsHub.Graph.Indexing;

/// <summary>
/// Runs every parser over the files of its roots, replaces each parser's edges per file, fingerprints cited sources
/// and tells the observers the drifted edges (D84-D86, D95). A full run also drops the edges of vanished files;
/// a watcher batch handles only its paths. Failures are errors of the run, never a stop; runs never overlap.
/// </summary>
[SuppressMessage("Reliability", "CA1001", Justification = "the gate never creates a wait handle")]
public sealed class Indexer(
    IGraphService graph,
    IUbtService ubt,
    IEnumerable<IGraphParser> parsers,
    IEnumerable<IFingerprinter> fingerprinters,
    IEnumerable<IFingerprintObserver> observers,
    IEnumerable<IParserSnapshot>? snapshots = null,
    IndexerOptions? options = null,
    TimeProvider? time = null) : IIndexer
{
    /// <summary>A larger file is not read: it keeps no parser edges and is listed in IndexRun.Notes.</summary>
    public const long MaxFileBytes = 2 * 1024 * 1024;

    /// <summary>At most this many unreadable sources are listed in the notes; the count is always whole.</summary>
    private const int MaxUnknownNotes = 20;

    private static readonly string[] SkippedDirectories = [".git", "bin", "obj", "node_modules"];
    private static readonly StringComparison PathComparison = PathKeys.Comparison;
    private static readonly StringComparer PathComparer = PathKeys.Comparer;

    // a fault is an error once a day and a note otherwise; keyed by a commit's repository, else by the fault's text
    private readonly Dictionary<string, DateTimeOffset> _faultReported = new(StringComparer.Ordinal);

    private readonly IReadOnlyList<IFingerprinter> _fingerprinters = [.. fingerprinters];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IReadOnlyList<IFingerprintObserver> _observers = [.. observers];
    private readonly IndexerOptions _options = options ?? new IndexerOptions();

    private readonly IReadOnlyList<IGraphParser> _parsers = [.. parsers];

    // In-memory skip caches, so an unchanged tree costs no read and no write. A restart only costs one reread.
    // _read is keyed by file (size, write time, parse context); _written by origin|file, holding the result digest
    // and the store's slot stamp, so another writer's change is seen. A forced run empties all of them: it repairs
    // other bytes of the same size under the same write time, which no key sees.
    private readonly Dictionary<string, (long Size, long Ticks, string Context)> _read = new(PathKeys.Comparer);
    private readonly IReadOnlyList<IParserSnapshot> _snapshots = [.. snapshots ?? []];
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    // per cited source, the full runs in a row that could not look at it
    private readonly Dictionary<NodeRef, int> _unknownRuns = [];

    private readonly Dictionary<string, (string Digest, string? Stamp)> _written = new(PathKeys.Comparer);

    public static IReadOnlyList<string> Skipped => SkippedDirectories;

    public async Task<IndexRun> IndexAsync(IndexRequest request, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var casing = PathKeys.CacheDiskCasing();
            return await RunAsync(request, ctx, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IndexRun> RunAsync(IndexRequest request, ChangeContext ctx, CancellationToken ct)
    {
        var errors = new List<string>();
        var notes = new List<string>();
        var roots = request.Roots.Select(r => r with { Path = Path.GetFullPath(r.Path) }).ToList();
        var keys = (await ubt.ProjectsAsync(ct).ConfigureAwait(false)).Select(p => p.Key)
            .ToHashSet(StringComparer.Ordinal);
        int files = 0, added = 0, removed = 0;
        if (request.Force)
        {
            _read.Clear();
            _written.Clear();
            foreach (var cache in _fingerprinters.OfType<ISkipCache>().Concat(_parsers.OfType<ISkipCache>())
                         .Concat(_snapshots.OfType<ISkipCache>()))
                cache.Forget();
        }

        // a full run keeps a cached result only while the store's stamp is still this one
        var stamps = request.Paths is null ? await StampsAsync(roots, ct).ConfigureAwait(false) : null;
        Refresh(request.Paths, errors, notes, ct);
        var touched = new List<string>();
        var processed = new HashSet<string>(PathComparer); // origin|key: what this run wrote or kept on purpose
        var targets = request.Paths is null
            ? FullFiles(roots, errors)
            : await BatchFilesAsync(roots, request.Paths, errors, ct).ConfigureAwait(false);
        foreach (var (path, root) in targets)
        {
            ct.ThrowIfCancellationRequested();
            var key = TextRefScan.NormalizePath(path) ?? path;
            touched.Add(key);
            var accepting = _parsers.Where(p => p.Accepts(path)).ToList();
            if (accepting.Count == 0)
                continue;
            foreach (var parser in accepting)
                processed.Add(Origin(parser) + "|" + key);
            string? text = null;
            var context =
                $"{root.OrgId}|{TextRefScan.NormalizePath(root.Path)}|{string.Join(',', keys.Order(StringComparer.Ordinal))}|{string.Join(',', accepting.Select(p => p.Name))}";
            (long, long, string)? stat = null;
            try
            {
                var info = new FileInfo(path);
                if (info.Exists)
                    stat = (info.Length, info.LastWriteTimeUtc.Ticks, context);
                if (request.Paths is null && stat is { } s && accepting.All(p => p is IFileOnlyParser) &&
                    _read.TryGetValue(key, out var last) && last == s
                    && accepting.All(p => AsWritten(Origin(p) + "|" + key, stamps)))
                    continue; // read with this size, time and context already: not read again
                if (info.Exists && info.Length > MaxFileBytes)
                    notes.Add($"{key}: {info.Length} bytes, over the {MaxFileBytes} byte cap; not read");
                else if (info.Exists)
                    text = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{key}: {ex.Message}"); // its edges stay as they were
                continue;
            }

            files++;
            var failures = errors.Count;
            _read.Remove(key);
            foreach (var parser in accepting)
            {
                ParseResult result;
                try
                {
                    // a file that is gone or too large keeps no edges
                    result = text is null
                        ? ParseResult.Empty
                        : parser.Parse(
                            new ParseInput(key, text, root.OrgId, keys, TextRefScan.NormalizePath(root.Path)));
                }
#pragma warning disable CA1031 // a parser's failure on one file is an error of the run, whatever it throws
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    errors.Add($"{key}: parser {parser.Name}: {ex.Message}");
                    continue;
                }

                var diff = await ReplaceAsync(root.OrgId, Origin(parser), key, result, stamps, errors, ctx, ct,
                    request.Progress).ConfigureAwait(false);
                added += diff.Added;
                removed += diff.Removed;
            }

            if (errors.Count == failures && text is not null && stat is { } read)
                _read[key] = read;
        }

        foreach (var s in _snapshots)
            notes.AddRange(s.TakeRunNotes().Select(n => $"{s.Name}: {n}"));
        if (request.Paths is null)
            removed += await DropVanishedAsync(roots, processed, errors, request.Progress, ctx, ct)
                .ConfigureAwait(false);
        var looks = await FingerprintAsync(request.Paths is null ? null : touched, errors, notes, request.Progress, ctx,
            ct).ConfigureAwait(false);
        var drifted = await TellObserversAsync(errors, ctx, ct).ConfigureAwait(false);
        return new IndexRun(files, added, removed, looks.Changed, errors, drifted, notes, looks.Unknown,
            looks.Deferred);
    }

    private static string Origin(IGraphParser parser)
    {
        return "parser:" + parser.Name;
    }

    // every snapshot before a full run; before a batch those never taken or touched by it
    private void Refresh(IReadOnlyList<string>? paths, List<string> errors, List<string> notes, CancellationToken ct)
    {
        foreach (var s in _snapshots)
        {
            ct.ThrowIfCancellationRequested(); // a snapshot takes no token: a cancelled run takes no further one
            if (paths is not null && s.IsRead && !paths.Any(p => s.Covers(Path.GetFullPath(p))))
                continue;
            try
            {
                notes.AddRange(s.Refresh().Select(p => $"{s.Name}: {p}"));
            }
#pragma warning disable CA1031 // a snapshot that cannot be taken is an error of the run, whatever it throws
            catch (Exception ex)
#pragma warning restore CA1031
            {
                errors.Add($"{s.Name}: {ex.Message}");
            }
        }
    }

    // null when the store cannot tell, and then no cached result is trusted
    private async Task<Dictionary<string, string>?> StampsAsync(List<IndexRoot> roots, CancellationToken ct)
    {
        var all = new Dictionary<string, string>(PathKeys.Comparer);
        foreach (var root in roots)
        {
            if (TextRefScan.NormalizePath(root.Path) is not { } rootKey)
                continue;
            if (await graph.SlotStampsAsync(rootKey, ct).ConfigureAwait(false) is not { } stamps)
                return null;
            foreach (var (slot, stamp) in stamps)
                all[slot] = stamp;
        }

        return all;
    }

    // the store's stamp is still the one this Indexer's last write returned
    private bool AsWritten(string slot, IReadOnlyDictionary<string, string>? stamps)
    {
        return stamps is not null && _written.TryGetValue(slot, out var last) &&
               string.Equals(stamps.GetValueOrDefault(slot), last.Stamp, StringComparison.Ordinal);
    }

    // a refused or failed write is an error of the run; an identical result over an untouched slot is not rewritten
    private async Task<EdgeDiff> ReplaceAsync(long orgId, string origin, string key, ParseResult result,
        IReadOnlyDictionary<string, string>? stamps,
        List<string> errors, ChangeContext ctx, CancellationToken ct, IndexProgress? progress = null)
    {
        var slot = origin + "|" + key;
        try
        {
            var opinions = result.Nodes.Where(n =>
                !string.Equals(n.Label, n.Ref.Key, StringComparison.Ordinal) || n.IsUnresolved is not null).ToList();
            // always a list: the slot's attribute rows become exactly what this parse found
            var attrs = result.Attrs ?? [];
            var digest = Digest(orgId, key, result.Edges, opinions, attrs);
            if (_written.TryGetValue(slot, out var last) &&
                string.Equals(last.Digest, digest, StringComparison.Ordinal) && AsWritten(slot, stamps))
                return new EdgeDiff(0, 0, result.Edges.Count);
            _written.Remove(slot);
            var diff = await graph.ReplaceEdgesAsync(orgId, origin, key, result.Edges, opinions, attrs, ctx, ct)
                .ConfigureAwait(false);
            _written[slot] = (digest, diff.Stamp);
            // a moved line or a rewrite of the same edges is no change of the map
            if (diff.Added + diff.Removed + diff.AttrsChanged + diff.NodeAttrsChanged + diff.Reclassed > 0)
                progress?.MarkWrote();
            return diff;
        }
#pragma warning disable CA1031 // a refused write of one file is an error of the run
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            errors.Add($"{key}: {origin}: {ex.Message}");
            return new EdgeDiff(0, 0, 0);
        }
    }

    /// <summary>Equal digests mean equal writes.</summary>
    private static string Digest(long orgId, string key, IReadOnlyList<EdgeDraft> edges,
        IReadOnlyList<NodeDraft> opinions, IReadOnlyList<NodeAttrDraft> attrs)
    {
        var text = new StringBuilder().Append(orgId).Append('\n').Append(key).Append('\n');
        foreach (var e in edges)
            text.Append(e.From).Append('\t').Append(e.Kind).Append('\t').Append(e.To).Append('\t')
                .Append(e.Confidence.ToString("R", CultureInfo.InvariantCulture)).Append('\t').Append(e.Line)
                .Append('\t').Append(e.Attrs).Append('\n');
        foreach (var n in opinions)
            text.Append(n.Ref).Append('\t').Append(n.Label).Append('\t').Append(n.IsUnresolved).Append('\n');
        text.Append('\n');
        foreach (var a in attrs)
            text.Append(a.Node).Append('\t').Append(a.Line).Append('\t').Append(a.Json).Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>
    /// Drops edges of parsed files this run did not process: own parsers' when the file is gone or no longer taken,
    /// another writer's only when it is gone, and never a kept origin's.
    /// </summary>
    private async Task<int> DropVanishedAsync(List<IndexRoot> roots, HashSet<string> processed, List<string> errors,
        IndexProgress? progress, ChangeContext ctx,
        CancellationToken ct)
    {
        var mine = _parsers.Select(Origin).ToHashSet(StringComparer.Ordinal);
        var kept = _options.KeptOrigins ?? new HashSet<string>();
        var removed = 0;
        foreach (var root in roots.Where(r => Directory.Exists(r.Path)))
        {
            var rootKey = TextRefScan.NormalizePath(root.Path);
            if (rootKey is null)
                continue;
            foreach (var source in await graph.ParsedSourcesAsync(rootKey, ct).ConfigureAwait(false))
            {
                if (processed.Contains(source.Origin + "|" + source.SourcePath))
                    continue;
                if (!mine.Contains(source.Origin) && (kept.Contains(source.Origin) || File.Exists(source.SourcePath)))
                    continue;
                ct.ThrowIfCancellationRequested();
                removed += (await ReplaceAsync(root.OrgId, source.Origin, source.SourcePath, ParseResult.Empty, null,
                    errors, ctx, ct, progress).ConfigureAwait(false)).Removed;
                processed.Add(source.Origin + "|" + source.SourcePath);
                _read.Remove(source
                    .SourcePath); // the edges are gone: whatever appears there next is read again
            }
        }

        return removed;
    }

    private IFingerprinter For(NodeView node)
    {
        return _fingerprinters.First(f => f.Kinds.Contains(node.Ref.Kind));
    }

    // an ISourceProber gets all of the run's sources in one call, made at its first source
    private async Task<SourceProbe> LookAsync(NodeView node, IReadOnlyList<NodeView> cited,
        Dictionary<IFingerprinter, Task<Dictionary<long, SourceProbe>>> batches,
        CancellationToken ct)
    {
        var fingerprinter = For(node);
        if (fingerprinter is not ISourceProber prober)
            return await fingerprinter.FingerprintAsync(node.Ref, ct).ConfigureAwait(false) is { } fingerprint
                ? SourceProbe.Present(fingerprint)
                : SourceProbe.Gone;
        if (!batches.TryGetValue(fingerprinter, out var batch))
            batches[fingerprinter] =
                batch = BatchAsync(prober, [.. cited.Where(n => ReferenceEquals(For(n), fingerprinter))], ct);
        return (await batch.ConfigureAwait(false)).GetValueOrDefault(node.Id) ??
               SourceProbe.Unknown("the fingerprinter gave no answer");
    }

    private static async Task<Dictionary<long, SourceProbe>> BatchAsync(ISourceProber prober, List<NodeView> nodes,
        CancellationToken ct)
    {
        var probes = await prober.ProbeAsync([.. nodes.Select(n => new ProbeRequest(n.Ref, n.Fingerprint))], ct)
            .ConfigureAwait(false);
        var byId = new Dictionary<long, SourceProbe>();
        for (var i = 0; i < nodes.Count && i < probes.Count; i++)
            if (probes[i] is { } probe)
                byId[nodes[i].Id] = probe;
        return byId;
    }

    /// <summary>
    ///     Looks at each cited source once; an unreadable one keeps its stored fingerprint, so nothing turns stale.
    /// </summary>
    private async Task<Looks> FingerprintAsync(IReadOnlyList<string>? only, List<string> errors, List<string> notes,
        IndexProgress? progress, ChangeContext ctx,
        CancellationToken ct)
    {
        var kinds = _fingerprinters.SelectMany(f => f.Kinds).Distinct().ToList();
        if (kinds.Count == 0)
            return new Looks([], 0, 0);
        var cited = only is null
            ? await graph.CitedNodesAsync(kinds, ct).ConfigureAwait(false)
            : kinds.Contains(NodeKinds.File)
                ? await graph.CitedNodesAsync([.. only.Select(k => new NodeRef(NodeKinds.File, k))],
                    OperatingSystem.IsWindows(), ct).ConfigureAwait(false)
                : [];
        var changed = new List<NodeRef>();
        var batches = new Dictionary<IFingerprinter, Task<Dictionary<long, SourceProbe>>>();
        var faults = new HashSet<string>(StringComparer.Ordinal);
        int unknown = 0, unreachable = 0, deferred = 0;
        foreach (var node in cited)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var probe = await LookAsync(node, cited, batches, ct).ConfigureAwait(false);
                if (probe.State == SourceState.Deferred)
                {
                    deferred++;
                    continue;
                }

                if (probe.State == SourceState.Unknown)
                {
                    unknown++;
                    if (only is null)
                        _unknownRuns[node.Ref] = _unknownRuns.GetValueOrDefault(node.Ref) + 1;
                    if (probe.Fault)
                    {
                        var fault = node.Ref.Kind == NodeKinds.Commit && node.Ref.Key.LastIndexOf('@', StringComparison.Ordinal) is > 0 and var at
                            ? node.Ref.Key[..at]
                            : probe.Why ?? "";
                        if (faults.Add(fault))
                        {
                            var now = _time.GetUtcNow();
                            if (_faultReported.TryGetValue(fault, out var reported) &&
                                now - reported < TimeSpan.FromDays(1))
                            {
                                notes.Add(
                                    $"{node.Ref}: {probe.Why} (an error once a day, last at {reported:yyyy-MM-dd HH:mm} UTC)");
                            }
                            else
                            {
                                _faultReported[fault] = now;
                                errors.Add($"{node.Ref}: {probe.Why}");
                            }
                        }
                    }
                    else if (++unreachable <= MaxUnknownNotes)
                    {
                        notes.Add($"{node.Ref}: cannot be looked at now, its fingerprint is kept: {probe.Why}");
                    }

                    continue;
                }

                _unknownRuns.Remove(node.Ref);
                var fingerprint = probe.State == SourceState.Gone ? null : probe.Fingerprint;
                if (string.Equals(fingerprint, node.Fingerprint, StringComparison.Ordinal))
                    continue; // as stored: no write
                if (await graph.SetFingerprintAsync(node.Ref, fingerprint, ctx, ct).ConfigureAwait(false))
                {
                    changed.Add(node.Ref);
                    progress?.MarkWrote(); // its citing edges are stale now
                }
            }
#pragma warning disable CA1031 // a source that cannot be read is an error of the run; its fingerprint stays as it was
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                errors.Add($"{node.Ref}: {ex.Message}");
            }
        }

        if (unreachable > MaxUnknownNotes)
            notes.Add($"{unreachable - MaxUnknownNotes} more sources cannot be looked at now");
        if (only is null)
        {
            // out of reach for a day is no passing absence: the run fails and names it, never marking it stale
            var citedNow = cited.Select(n => n.Ref).ToHashSet();
            foreach (var gone in _unknownRuns.Keys.Where(k => !citedNow.Contains(k)).ToList())
                _unknownRuns.Remove(gone);
            var stuck = _unknownRuns.Where(x => x.Value >= _options.UnknownRunsBeforeError)
                .Select(x => x.Key.ToString()).Order(StringComparer.Ordinal).ToList();
            if (stuck.Count > 0)
                errors.Add(
                    $"{stuck.Count} cited sources could not be looked at in {_options.UnknownRunsBeforeError} runs in a row (grant the hub account read "
                    + $"access, or bring the drive back): {string.Join(", ", stuck.Take(MaxUnknownNotes))}{(stuck.Count > MaxUnknownNotes ? ", ..." : "")}");
        }

        if (deferred > 0)
            notes.Add($"{deferred} sources are carried to the next run (the per-run cap)");
        return new Looks(changed, unknown, deferred);
    }

    // recorded only when every observer returned, so a failure is told again; without observers nothing is recorded
    private async Task<int> TellObserversAsync(List<string> errors, ChangeContext ctx, CancellationToken ct)
    {
        if (_observers.Count == 0)
            return 0;
        var drifted = await graph.DriftedEdgesAsync(EdgeKinds.Cites, ct).ConfigureAwait(false);
        if (drifted.Count == 0)
            return 0;
        var told = true;
        foreach (var observer in _observers)
            try
            {
                var outcome = await observer.EdgesDriftedAsync(drifted, ctx, ct).ConfigureAwait(false);
                errors.AddRange(outcome.Errors);
            }
#pragma warning disable CA1031
            // an observer's failure is an error of the run; the edges stay drifted
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                errors.Add($"observer {observer.GetType().Name}: {ex.Message}");
                told = false;
            }

        if (told)
            await graph.RecordSeenAsync(drifted, ctx, ct).ConfigureAwait(false);
        return drifted.Count;
    }

    private static List<(string Path, IndexRoot Root)> FullFiles(List<IndexRoot> roots, List<string> errors)
    {
        var result = new List<(string, IndexRoot)>();
        foreach (var root in roots)
        {
            if (!Directory.Exists(root.Path))
            {
                errors.Add($"{root.Path}: index root does not exist");
                continue;
            }

            result.AddRange(FilesUnder(root.Path, root).Select(f => (f, root)));
        }

        return result;
    }

    /// <summary>
    ///     Files a full run reads, in ordinal order: no reparse point followed, nothing skipped or excluded.
    /// </summary>
    public static IEnumerable<string> FilesUnder(string dir, IndexRoot root)
    {
        var options = new EnumerationOptions
        { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return Directory.EnumerateFiles(dir, "*", options).Order(StringComparer.Ordinal).Where(f => !Excluded(f, root));
    }

    /// <summary>Of a listing of the root's tree, the files a full run would read.</summary>
    public static IReadOnlyList<string> ListedUnder(IndexRoot root, IEnumerable<string> listed)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Listed(root.Path, listed, f => IsUnder(f, root) && !Excluded(f, root));
    }

    /// <summary>Of a listing of the tree at top, the files keep takes that exist, following no reparse point.</summary>
    public static IReadOnlyList<string> Listed(string top, IEnumerable<string> listed, Func<string, bool> keep)
    {
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(keep);
        var linked = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(top));
        return
        [
            .. listed.Select(Path.GetFullPath).Where(f => keep(f) && new FileInfo(f) is { Exists: true } info
                                                                  && !info.Attributes.HasFlag(FileAttributes
                                                                      .ReparsePoint) && !UnderLink(info.DirectoryName))
                .Order(StringComparer.Ordinal)
                .Distinct(PathKeys.Comparer)
        ]; // one file named twice (a case variant in a git index): one read

        bool UnderLink(string? dir)
        {
            if (dir is null || dir.Length <= top.Length)
                return false;
            if (!linked.TryGetValue(dir, out var link))
                linked[dir] = link = (new DirectoryInfo(dir) is { Exists: true } d &&
                                      d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                                     || UnderLink(Path.GetDirectoryName(dir));
            return link;
        }
    }

    // a deleted path stands for itself and every parsed file under it (a deleted or moved directory)
    private async Task<List<(string Path, IndexRoot Root)>> BatchFilesAsync(List<IndexRoot> roots,
        IReadOnlyList<string> paths, List<string> errors,
        CancellationToken ct)
    {
        var result = new List<(string, IndexRoot)>();
        var seen = new HashSet<string>(PathComparer);
        foreach (var p in paths)
        {
            var full = Path.GetFullPath(p);
            var root = roots.Where(r => IsUnder(full, r)).MaxBy(r => r.Path.Length);
            if (root is null)
            {
                errors.Add($"{p}: under no index root");
                continue;
            }

            if (Excluded(full, root))
                continue;
            if (Directory.Exists(full))
            {
                foreach (var f in FilesUnder(full, root))
                    Add(f, root);
                continue;
            }

            Add(full, root);
            if (!File.Exists(full) && TextRefScan.NormalizePath(full) is { } gone)
                foreach (var source in await graph.ParsedSourcesAsync(gone, ct).ConfigureAwait(false))
                    if (!Excluded(source.SourcePath, root))
                        Add(source.SourcePath, root);
        }

        return result;

        void Add(string path, IndexRoot root)
        {
            if (seen.Add(TextRefScan.NormalizePath(path) ?? path))
                result.Add((path, root));
        }
    }

    private static bool IsUnder(string full, IndexRoot root)
    {
        var r = root.Path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
        return full.StartsWith(r, PathComparison);
    }

    private static bool Excluded(string file, IndexRoot root)
    {
        var relative = Path.GetRelativePath(root.Path, file).Replace('\\', '/');
        var parts = relative.Split('/');
        if (parts.SkipLast(1).Any(d => SkippedDirectories.Contains(d, StringComparer.OrdinalIgnoreCase)))
            return true;
        return root.Exclude?.Any(x =>
            relative.StartsWith(x.Replace('\\', '/').TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(relative, x, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private sealed record Looks(IReadOnlyList<NodeRef> Changed, int Unknown, int Deferred);
}