using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

/// <summary>The memory directories and their flip (D92).</summary>
/// <remarks>
/// A flip is refused unless the round trip is clean and the hub can write every file; unflip touches no file. One runs at a time.
/// </remarks>
/// <param name="rescan">No directory is flipped without the periodic rescan.</param>
public sealed class MemoryDirectories(
    HubWriter writer,
    HubReader reader,
    IMemoryImporter importer,
    Generator generator,
    IReadOnlyList<MemoryRoot> configured,
    IRescanSchedule rescan) : IMemoryDirectories, IDisposable
{
    private const string IndexFile = "MEMORY.md";
    private const int Batch = 20;
    private const int MaxListed = 10;
    private const int MaxCardFiles = 50;

    internal const string RenderingDiffers = "the rendering from the hub differs from the file";

    private readonly SemaphoreSlim _flipping = new(1, 1);
    private volatile string? _inProgress;

    internal Func<CancellationToken, Task>? AfterGate { get; set; }

    internal Func<CancellationToken, Task>? AfterHold { get; set; }

    public void Dispose()
    {
        _flipping.Dispose();
    }

    public string? InProgress => _inProgress;

    public Task<IReadOnlyList<DirectoryView>> ListAsync(CancellationToken ct)
    {
        return reader.ReadAsync<MemoryDbContext, IReadOnlyList<DirectoryView>>(async (db, c) =>
        {
            var directories = await db.Directories.OrderBy(d => d.Path).ToListAsync(c).ConfigureAwait(false);
            var counts = await db.CardVisibilities.Where(v => !v.IsRemoved).GroupBy(v => v.DirectoryId)
                .Select(g => new { g.Key, Cards = g.Select(v => v.CardId).Distinct().Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Cards, c).ConfigureAwait(false);
            return [.. directories.Select(d => View(d, counts.GetValueOrDefault(d.Id)))];
        }, ct);
    }

    public async Task<DirectoryRoundTrip> RoundTripAsync(string directory, CancellationToken ct)
    {
        return (await TripAsync(directory, ct).ConfigureAwait(false)).Trip;
    }

    public async Task<DirectoryView> FlipAsync(string directory, ChangeContext ctx, CancellationToken ct,
        Action<FlipStep>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        using var turn = Turn();
        _inProgress = MemoryFiles.Key(directory);
        try
        {
            var shown = await ShownAsync(directory, ct).ConfigureAwait(false);
            var dir = shown.Directory;
            progress?.Invoke(FlipStep.Compare);
            var reasons = await GateAsync(shown, ct, () => progress?.Invoke(FlipStep.Hold)).ConfigureAwait(false);
            if (reasons.Count > 0)
                throw new RefusedException(dir.State == DirectoryState.Flipped
                    ? $"memory directory {reasons[0]}"
                    : $"memory directory {dir.Path} is not ready to flip: {string.Join("; ", reasons)}");
            if (AfterGate is { } hold)
                await hold(ct).ConfigureAwait(false);
            var context = ctx with { IdempotencyKey = null };
            // hold each file's content in bounded batches, the base of every later write; if interrupted the directory stays shadow and
            // the next flip starts again
            foreach (var batch in shown.Cards.Chunk(Batch))
                await writer.WriteAsync(context, async (s, c) =>
                {
                    var db = s.Db<MemoryDbContext>();
                    foreach (var shownCard in batch)
                    {
                        var card = await db.Cards.FirstAsync(x => x.Id == shownCard.Id, c).ConfigureAwait(false);
                        var rendered = StoredCards.Render(card,
                            await StoredCards.LiveAsync(db, card.Id, c).ConfigureAwait(false));
                        await Generator.HoldAsync(db, card, rendered,
                            MemoryFiles.Hash(Encoding.UTF8.GetBytes(rendered)), s.Now, c).ConfigureAwait(false);
                    }

                    return await db.SaveChangesAsync(c).ConfigureAwait(false);
                }, ct).ConfigureAwait(false);
            if (AfterHold is { } held)
                await held(ct).ConfigureAwait(false);
            progress?.Invoke(FlipStep.MarkOwned);
            var view = await SetStateAsync(dir.Id, DirectoryState.Shadow, DirectoryState.Flipped, context, ct)
                .ConfigureAwait(false);
            // the write runs inside the turn (D146); if interrupted the directory stays flipped and the next change or rescan writes
            progress?.Invoke(FlipStep.Write);
            try
            {
                return view with
                {
                    NotWritten = (await generator.WriteDirectoryAsync(dir.Path, context, ct).ConfigureAwait(false))
                    .Skipped
                };
            }
            catch (Exception ex) when (ex is OperationCanceledException or DbUpdateException or SqliteException ||
                                       MemoryFiles.IsIo(ex))
            {
                // the flip stands: the generator writes on the next change or rescan
                return view with
                {
                    NotWritten =
                    [
                        new SkippedWrite(dir.Path,
                            $"the write pass stopped ({ex.Message}); the hub writes the files on the next change or rescan")
                    ]
                };
            }
        }
        finally
        {
            _inProgress = null;
        }
    }

    public async Task<FlipReadiness> FlipReadinessAsync(string directory, CancellationToken ct)
    {
        var shown = await ShownAsync(directory, ct).ConfigureAwait(false);
        var reasons = new List<string>();
        if (_inProgress is { } running)
            reasons.Add(Running(running));
        reasons.AddRange(await GateAsync(shown, ct).ConfigureAwait(false));
        return Readiness(shown, reasons);
    }

    public async Task<FlipReadiness> UnflipReadinessAsync(string directory, CancellationToken ct)
    {
        var shown = await ShownAsync(directory, ct).ConfigureAwait(false);
        var reasons = new List<string>();
        if (_inProgress is { } running)
            reasons.Add(Running(running));
        if (shown.Directory.State != DirectoryState.Flipped)
            reasons.Add($"{shown.Directory.Path} is not flipped");
        return Readiness(shown, reasons);
    }

    public async Task<DirectoryView> UnflipAsync(string directory, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        using var turn = Turn();
        _inProgress = MemoryFiles.Key(directory);
        try
        {
            var dir = (await ShownAsync(directory, ct).ConfigureAwait(false)).Directory;
            if (dir.State != DirectoryState.Flipped)
                throw new RefusedException($"memory directory {dir.Path} is not flipped");
            return await SetStateAsync(dir.Id, DirectoryState.Flipped, DirectoryState.Shadow,
                ctx with { IdempotencyKey = null }, ct).ConfigureAwait(false);
        }
        finally
        {
            _inProgress = null;
        }
    }

    public Task<WritePass> WriteAsync(string directory, ChangeContext ctx, CancellationToken ct)
    {
        return generator.WriteDirectoryAsync(directory, ctx, ct);
    }

    public async Task<IReadOnlyList<SkippedWrite>> WriteCardsAsync(IReadOnlyCollection<string> cards, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count == 0)
            return [];
        var paths = cards.ToList();
        var ids = await reader.ReadAsync<MemoryDbContext, List<long>>((db, c) =>
                db.Cards.Where(x => paths.Contains(x.RealPath)).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(c), ct)
            .ConfigureAwait(false);
        var skipped = new List<SkippedWrite>();
        foreach (var id in ids)
            if (await generator.WriteCardAsync(id, ctx, ct).ConfigureAwait(false) is
                { Written: false, Reason: { } reason } w)
                skipped.Add(new SkippedWrite(w.Path, reason));
        return skipped;
    }

    public async Task<IReadOnlyList<ConflictView>> ConflictsAsync(string? directory, IReadOnlyCollection<long> orgs,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        var only = directory is null
            ? null
            : (await ShownAsync(directory, ct).ConfigureAwait(false)).Cards.Select(c => c.Id).ToList();
        var visible = orgs.ToList();
        return await reader.ReadAsync<MemoryDbContext, IReadOnlyList<ConflictView>>(async (db, c) =>
        {
            var open = db.Conflicts.Where(x => x.ResolvedAt == null && visible.Contains(x.OrgId));
            if (only is not null)
                open = open.Where(x => only.Contains(x.CardId));
            var rows = await (from x in open
                              join card in db.Cards on x.CardId equals card.Id
                              orderby x.Id descending
                              select new { x, card.RealPath }).ToListAsync(c).ConfigureAwait(false);
            return
            [
                .. rows.Select(r => new ConflictView(r.x.Id, r.x.OrgId, r.RealPath,
                    r.x.HubFactId is { } h ? new FactRef(h).ToString() : null,
                    r.x.FileFactId is { } f ? new FactRef(f).ToString() : null, r.x.HubText, r.x.FileText, r.x.Notice,
                    r.x.DetectedAt))
            ];
        }, ct).ConfigureAwait(false);
    }

    private static DirectoryView View(MemoryDirectory d, int cards)
    {
        return new DirectoryView(d.Id, d.Path, d.RealPath, d.State, cards, d.FlippedAt)
        { OrgId = d.OrgId, ProjectId = d.ProjectId };
    }

    /// <exception cref="NotFoundException">The hub has no such directory.</exception>
    private async Task<Shown> ShownAsync(string directory, CancellationToken ct)
    {
        var key = MemoryFiles.Key(directory);
        return await reader.ReadAsync<MemoryDbContext, Shown?>(async (db, c) =>
               {
                   var d = await db.Directories.FirstOrDefaultAsync(x => x.Path == key, c).ConfigureAwait(false);
                   if (d is null)
                       return null;
                   var cards = await (from v in db.CardVisibilities
                                      where v.DirectoryId == d.Id && !v.IsRemoved
                                      join card in db.Cards on v.CardId equals card.Id
                                      select card).Distinct().ToListAsync(c).ConfigureAwait(false);
                   var names = await db.CardVisibilities.Where(v => v.DirectoryId == d.Id && !v.IsRemoved)
                       .Select(v => v.FileName).Distinct().ToListAsync(c).ConfigureAwait(false);
                   return new Shown(d, [.. cards.OrderBy(x => x.RealPath, StringComparer.Ordinal)],
                       [.. names.Order(StringComparer.Ordinal)]);
               }, ct).ConfigureAwait(false) ??
               throw new NotFoundException(
                   $"memory directory {directory} is not in the hub: import it first (aghub memory import)");
    }

    /// <summary>The round trip, and the card files it found missing or unreadable.</summary>
    private async Task<(DirectoryRoundTrip Trip, IReadOnlyDictionary<string, string> Absent)> TripAsync(
        string directory, CancellationToken ct)
    {
        var shown = await ShownAsync(directory, ct).ConfigureAwait(false);
        var absent = new Dictionary<string, string>(MemoryFiles.PathComparer);
        var dir = shown.Directory;
        var differences = new List<RoundTripResult>();
        var unreadable = new List<string>();
        var root = configured.FirstOrDefault(r => MemoryFiles.PathComparer.Equals(MemoryFiles.Key(r.Path), dir.Path));
        if (root is null)
        {
            differences.Add(Whole(dir.Path,
                "the directory is not a configured memory root, so its files cannot be listed"));
        }
        else
        {
            // the import's own check lists the directory by the import's rules and writes nothing
            var check = await importer
                .VerifyAsync(new MemoryImportOptions([root], false) { Configured = configured }, ct)
                .ConfigureAwait(false);
            unreadable.AddRange(check.Unreadable.Select(u => $"{u.Path}: {u.Reason}"));
            // a differing rendering is reported below with its first difference
            differences.AddRange(check.RoundTripFailures
                .Where(f => !f.EndsWith(RenderingDiffers, StringComparison.Ordinal))
                .Select(f => Whole(f, "import check")));
            differences.AddRange(check.CoverageFailures.Select(f => Whole(f.RealPath,
                $"lines {string.Join(", ", f.LostLines.Take(5).Select(l => l.ToString(CultureInfo.InvariantCulture)))} land in no fact")));
            differences.AddRange(check.GoneCards.Select(g =>
                Whole(g, "the file is gone and the hub still shows the card")));
        }

        var files = shown.Cards.Count;
        var differing = 0;
        foreach (var card in shown.Cards)
        {
            var read = MemoryFiles.Read(card.RealPath);
            if (read.Missing)
                absent[card.RealPath] = "the file is missing - rescan or import first";
            if (read.Error is { } error)
            {
                absent[card.RealPath] = $"the file could not be read ({error})";
                unreadable.Add($"{card.RealPath}: {error}");
                differing++;
                continue;
            }

            var result = read.Missing
                ? Whole(card.RealPath, "missing on disk")
                : await CompareCardAsync(card, read.Bytes!, ct).ConfigureAwait(false);
            if (result.Equal)
                continue;
            differing++;
            if (!read.Missing ||
                differences.All(d => !d.Path.StartsWith(card.RealPath, StringComparison.OrdinalIgnoreCase)))
                differences.Add(result);
        }

        var index = MemoryFiles.Read(Path.Combine(dir.Path, IndexFile));
        var indexPath = Path.Combine(dir.Path, IndexFile);
        if (index.Error is { } indexError)
        {
            files++;
            differing++;
            unreadable.Add($"{indexPath}: {indexError}");
        }
        else if (index.Missing != !dir.HasIndex)
        {
            files++;
            differing++;
            differences.Add(Whole(indexPath,
                dir.HasIndex ? "the index is gone and the hub still holds its lines" : "the index is not in the hub"));
        }
        else if (!index.Missing)
        {
            files++;
            var result = Compare(indexPath, index.Bytes!,
                await RenderIndexAsync(dir.Id, "", dir.IndexLineEnding, dir.IndexHasBom, dir.IndexEndsWithNewline, ct)
                    .ConfigureAwait(false));
            if (!result.Equal)
            {
                differing++;
                differences.Add(result);
            }
        }

        // every held nested index, rendered from its lines like MEMORY.md
        var nested = await reader.ReadAsync<MemoryDbContext, List<NestedIndex>>((db, c) =>
                db.NestedIndexes.Where(n => n.DirectoryId == dir.Id && !n.IsRemoved).ToListAsync(c), ct)
            .ConfigureAwait(false);
        foreach (var n in nested.OrderBy(n => n.Name, StringComparer.Ordinal))
        {
            files++;
            var path = Path.Combine(dir.Path, n.Name.Replace('/', Path.DirectorySeparatorChar));
            var read = MemoryFiles.Read(path);
            var result = read.Error is not null ? null
                : read.Missing ? Whole(path, "the index is gone and the hub still holds its lines")
                : Compare(path, read.Bytes!,
                    await RenderIndexAsync(dir.Id, n.Name, n.LineEnding, n.HasBom, n.EndsWithNewline, ct)
                        .ConfigureAwait(false));
            if (result is { Equal: true })
                continue;
            differing++;
            if (result is null)
                unreadable.Add($"{path}: {read.Error}");
            else
                differences.Add(result);
        }

        return (
            new DirectoryRoundTrip(dir.Path, files, files - differing, differences)
            { Unreadable = [.. unreadable.Distinct(StringComparer.Ordinal)] }, absent);
    }

    private async Task<RoundTripResult> CompareCardAsync(Card card, byte[] bytes, CancellationToken ct)
    {
        var live = await reader
            .ReadAsync<MemoryDbContext, IReadOnlyList<(CardFact, Fact)>>(
                (db, c) => StoredCards.LiveAsync(db, card.Id, c), ct).ConfigureAwait(false);
        string rendered;
        try
        {
            rendered = StoredCards.Render(card, live);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        {
            return Whole(card.RealPath, $"cannot be rendered from the hub: {ex.Message}");
        }

        return Compare(card.RealPath, bytes, rendered);
    }

    internal static RoundTripResult Compare(string path, byte[] bytes, string rendered)
    {
        if (bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(rendered)))
            return new RoundTripResult(path, true, null);
        if (!CardParser.TryDecode(path, bytes, out var source))
            return Whole(path, "encoding");
        var result = new RoundTripCheck().Compare(path, source!.Text, source.HasBom, rendered);
        return result.Equal ? Whole(path, "encoding") : result;
    }

    internal static RoundTripResult Whole(string path, string reason)
    {
        return new RoundTripResult(path, false, new RoundTripDifference(path, 0, "", "", reason));
    }

    /// <summary>An index rendered from its stored lines with the file's line ending, BOM and final newline.</summary>
    private async Task<string> RenderIndexAsync(long directoryId, string indexName, LineEnding lineEnding, bool hasBom,
        bool endsWithNewline, CancellationToken ct)
    {
        var lines = await reader.ReadAsync<MemoryDbContext, List<string>>((db, c) =>
            db.IndexLines.Where(l => l.DirectoryId == directoryId && l.IndexName == indexName && !l.IsRemoved)
                .OrderBy(l => l.Ordinal).Select(l => l.Raw)
                .ToListAsync(c), ct).ConfigureAwait(false);
        return new MemoryIndexFormat().Render(new IndexDocument(
            [.. lines.Select((raw, i) => new IndexLineModel(i + 1, raw, [], null))],
            lineEnding, hasBom, endsWithNewline));
    }

    private static string Running(string path)
    {
        return $"another flip or unflip is in progress: {path}";
    }

    private static FlipReadiness Readiness(Shown shown, IReadOnlyList<string> reasons)
    {
        return new FlipReadiness(shown.Directory.Path, reasons.Count == 0, reasons,
            [.. shown.FileNames.Take(MaxCardFiles)],
            shown.FileNames.Count);
    }

    /// <summary>Why the directory may not flip now (empty = it may), including a write probe in every directory it would write.</summary>
    private async Task<List<string>> GateAsync(Shown shown, CancellationToken ct, Action? beforeProbe = null)
    {
        var dir = shown.Directory;
        if (dir.State == DirectoryState.Flipped)
            return [$"{dir.Path} is already flipped"];
        var reasons = new List<string>();
        var (trip, absent) = await TripAsync(dir.Path, ct).ConfigureAwait(false);
        // a missing or unreadable card file is listed once, by its own reason below
        if (!trip.IsClean)
            reasons.AddRange(TripReasons(trip with
            {
                Differences = [.. trip.Differences.Where(d => !absent.ContainsKey(d.Path))],
                Unreadable =
                [
                    .. trip.Unreadable.Where(u =>
                        !absent.Keys.Any(k => u.StartsWith(k + ":", StringComparison.OrdinalIgnoreCase)))
                ]
            }));
        // its own reason, never a missing right: the probe needs the file
        reasons.AddRange(Capped([
            .. absent.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => $"{a.Key}: {a.Value}")
        ]));
        // without the periodic rescan, an edit no hook ping announced would be lost
        if (await rescan.MissingAsync(ct).ConfigureAwait(false) is { } missing)
            reasons.Add(missing);
        if (reasons.Count == 0)
            beforeProbe?.Invoke();
        var denied = new List<string>();
        var present = shown.Cards.Where(c => !absent.ContainsKey(c.RealPath)).ToList();
        var places = present.GroupBy(c => Path.GetDirectoryName(c.RealPath)!, MemoryFiles.PathComparer)
            .ToDictionary(g => g.Key, g => (string?)g.First().RealPath, MemoryFiles.PathComparer);
        places.TryAdd(dir.Path, null);
        // a missing place is the round trip's finding, not a right to grant
        foreach (var (place, sample) in places.Where(p => Directory.Exists(p.Key))
                     .OrderBy(p => p.Key, StringComparer.Ordinal))
            if (MemoryFiles.ProbeReplace(place, sample) is { } why)
                denied.Add($"the hub cannot write {place} ({why}); grant the hub's account Modify on it (spec 4.8)");
        foreach (var card in present)
            if (MemoryFiles.ProbeFile(card.RealPath) is { } why)
                denied.Add(
                    $"the hub cannot write {card.RealPath} ({why}); grant the hub's account Modify on its directory (spec 4.8)");
        reasons.AddRange(Capped(denied));
        return reasons;
    }

    private static IEnumerable<string> TripReasons(DirectoryRoundTrip trip)
    {
        return
        [
            $"{(trip.Files - trip.Equal).ToString(CultureInfo.InvariantCulture)} of {trip.Files.ToString(CultureInfo.InvariantCulture)} files differ or could not be read",
            .. Capped([
                .. trip.Differences.Select(Line),
                .. trip.Unreadable.Select(u => $"{u} (could not be read: unknown, not gone)")
            ])
        ];
    }

    private static IEnumerable<string> Capped(IReadOnlyList<string> lines)
    {
        return lines.Count > MaxListed
            ? [.. lines.Take(MaxListed), $"and {(lines.Count - MaxListed).ToString(CultureInfo.InvariantCulture)} more"]
            : lines;
    }

    /// <summary>The state change itself, refused when the directory is no longer in <paramref name="from" />.</summary>
    private Task<DirectoryView> SetStateAsync(long directoryId, DirectoryState from, DirectoryState to,
        ChangeContext ctx, CancellationToken ct)
    {
        return writer.WriteAsync(ctx, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            var d = await db.Directories.FirstAsync(x => x.Id == directoryId, c).ConfigureAwait(false);
            if (d.State != from)
                throw new RefusedException($"memory directory {d.Path} is {d.State} now, not {from}");
            (d.State, d.FlippedAt) = (to, to == DirectoryState.Flipped ? s.Now : null);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            var cards = await db.CardVisibilities.Where(v => v.DirectoryId == d.Id && !v.IsRemoved)
                .Select(v => v.CardId).Distinct().CountAsync(c).ConfigureAwait(false);
            return View(d, cards);
        }, ct);
    }

    private Releaser Turn()
    {
        return _flipping.Wait(0)
            ? new Releaser(_flipping)
            : throw new RefusedException("another flip or unflip is in progress: one directory at a time");
    }

    public static string Line(RoundTripResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Difference is { } d
            ? d.Line > 0
                ? $"{d.Path}:{d.Line.ToString(CultureInfo.InvariantCulture)} {d.Reason}"
                : $"{d.Path} {d.Reason}"
            : result.Path;
    }

    private sealed record Shown(MemoryDirectory Directory, IReadOnlyList<Card> Cards, IReadOnlyList<string> FileNames);

    private sealed class Releaser(SemaphoreSlim held) : IDisposable
    {
        public void Dispose()
        {
            held.Release();
        }
    }
}