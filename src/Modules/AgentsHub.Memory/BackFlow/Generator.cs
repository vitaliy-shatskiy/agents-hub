using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.BackFlow;

/// <summary>The bytes, or <c>Missing</c> (the directory was listed and does not show the file), or <c>Error</c>. Unreadable is never gone.</summary>
internal readonly record struct FileRead(byte[]? Bytes, bool Missing, string? Error);

internal static class MemoryFiles
{
    /// <summary>Never <c>.md</c>, so no import, index or watcher takes a temporary file for a card.</summary>
    public const string TempSuffix = ".aghub-tmp";

    public const string EditedMeanwhile = "the file changed while the hub was writing it";

    /// <summary>Marks content that could not be put back after a write race: never swept.</summary>
    public const string KeptSuffix = ".aghub-kept";

    /// <summary>How many times a write puts back content it displaced before it stops and keeps the rest beside the file.</summary>
    private const int MaxRestores = 4;

    internal static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>A temporary file older than this counts as left behind.</summary>
    public static readonly TimeSpan OrphanAge = TimeSpan.FromMinutes(10);

    public static string Hash(ReadOnlySpan<byte> bytes)
    {
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    internal static bool IsIo(Exception ex)
    {
        return ex is IOException or UnauthorizedAccessException;
    }

    internal static string Key(string path)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    public static FileRead Read(string path)
    {
        try
        {
            return new FileRead(File.ReadAllBytes(path), false, null);
        }
        catch (FileNotFoundException ex)
        {
            return ListedWithout(path) ? new FileRead(null, true, null) : new FileRead(null, false, ex.Message);
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return new FileRead(null, false, ex.Message);
        }
    }

    /// <summary>True only when the file's directory was listed now and does not show the file.</summary>
    private static bool ListedWithout(string path)
    {
        try
        {
            return Path.GetDirectoryName(path) is { } dir &&
                   !Directory.EnumerateFileSystemEntries(dir, Path.GetFileName(path)).Any();
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return false;
        }
    }

    /// <summary>The path with the name as its directory holds it, so replacing keeps a case-only rename.</summary>
    private static string OnDisk(string path)
    {
        if (Path.GetDirectoryName(path) is not { } dir)
            return path;
        var found = Directory.EnumerateFiles(dir, Path.GetFileName(path)).Take(2).ToList();
        return found.Count == 1 ? found[0] : path;
    }

    /// <summary><c>.&lt;name&gt;.&lt;guid&gt;.aghub-tmp</c> beside <paramref name="target"/>.</summary>
    private static string TempBeside(string target)
    {
        return Path.Combine(Path.GetDirectoryName(target)!,
            $".{Path.GetFileName(target)}.{Guid.NewGuid():N}{TempSuffix}");
    }

    /// <summary>
    /// Replaces the content without truncating in place: a temporary file is flushed, then swapped in by
    /// <see cref="File.Replace(string, string, string?, bool)"/> with a backup. When the file no longer holds <paramref name="expected"/>,
    /// or someone wrote it between the last look and the replace, their bytes are kept (the file wins).
    /// </summary>
    /// <param name="beforeReplace">A test seam: runs before every replace.</param>
    /// <returns>Null when the file now holds <paramref name="next"/>; else why not.</returns>
    public static string? Replace(string path, byte[] expected, byte[] next, Action<string>? beforeReplace = null)
    {
        return Replace(path, expected, next, beforeReplace, []);
    }

    /// <summary>As above, adding to <paramref name="kept"/> every file that holds displaced content that could not be put back.</summary>
    public static string? Replace(string path, byte[] expected, byte[] next, Action<string>? beforeReplace,
        ICollection<string> kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(next);
        string? temp = null;
        string? backup = null;
        var target = path;
        try
        {
            target = OnDisk(path);
            temp = TempBeside(target);
            backup = TempBeside(target);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(next);
                stream.Flush(true);
            }

            if (!File.ReadAllBytes(target).AsSpan().SequenceEqual(expected))
                return Discard(temp, EditedMeanwhile);
            beforeReplace?.Invoke(target);
            File.Replace(temp, target, backup, true);
            temp = null;
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return Discard(temp, Recover(target, backup, ex.Message, kept));
        }

        return Settle(target, backup, expected, next, beforeReplace, kept);
    }

    /// <summary>
    /// The backup holds what the file held at the instant of the replace. If that is not what was expected, it is put back, and so is
    /// anything the put-back displaces, a bounded number of times: the file ends with the newest content not written by the hub.
    /// </summary>
    private static string? Settle(string target, string backup, byte[] expected, byte[] next,
        Action<string>? beforeReplace, ICollection<string> kept)
    {
        var putBack = backup;
        try
        {
            var putBytes = File.ReadAllBytes(backup);
            if (putBytes.AsSpan().SequenceEqual(expected))
            {
                Delete(backup); // one left behind is swept by a later pass
                return null;
            }

            var expect = next;
            for (var i = 0; i < MaxRestores; i++)
            {
                var again = TempBeside(target);
                beforeReplace?.Invoke(target);
                File.Replace(putBack, target, again, true);
                var was = File.ReadAllBytes(again);
                if (was.AsSpan().SequenceEqual(expect))
                    return Discard(again,
                        $"{EditedMeanwhile}: their content was put back, and the back-flow takes it in");
                // yet another write landed meanwhile: it is newer than what was just put back, and goes back in turn
                (putBack, expect, putBytes) = (again, putBytes, was);
            }

            return
                $"{EditedMeanwhile} again and again: the file holds one writer's content, the newest it displaced is kept at {Keep(putBack, kept)}";
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return
                $"{EditedMeanwhile}, and putting their content back failed ({ex.Message}): it is kept at {Keep(putBack, kept)}";
        }
    }

    /// <summary>Renames displaced content to <see cref="KeptSuffix"/>, out of the sweep's reach.</summary>
    private static string Keep(string file, ICollection<string> kept)
    {
        if (!File.Exists(file))
            return $"{file} (gone)";
        var to = Path.ChangeExtension(file, KeptSuffix);
        try
        {
            File.Move(file, to);
            kept.Add(to);
            return to;
        }
        catch (Exception ex) when (IsIo(ex))
        {
            kept.Add(file);
            return $"{file} (it could not be renamed to {to}: {ex.Message}; a later sweep may delete it)";
        }
    }

    /// <summary>A replace that failed half way can leave the file only under the backup's name: move it back. Returns the reason.</summary>
    private static string Recover(string target, string? backup, string why, ICollection<string> kept)
    {
        if (backup is null || File.Exists(target) || !File.Exists(backup))
            return why;
        try
        {
            File.Move(backup, target);
            return why;
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return $"{why}; the file is at {Keep(backup, kept)} and could not be moved back: {ex.Message}";
        }
    }

    /// <summary>
    /// Null when a write can work in <paramref name="directory"/>: tried on a throwaway copy of <paramref name="sample"/>, never the card.
    /// </summary>
    public static string? ProbeReplace(string directory, string? sample)
    {
        var copy = Path.Combine(directory, $".probe.{Guid.NewGuid():N}{TempSuffix}");
        var temp = Path.Combine(directory, $".probe.{Guid.NewGuid():N}{TempSuffix}");
        var backup = Path.Combine(directory, $".probe.{Guid.NewGuid():N}{TempSuffix}");
        try
        {
            // a new file with the card's bytes, not a copy, so no attribute comes along
            File.WriteAllBytes(copy, sample is null ? [] : File.ReadAllBytes(sample));
            File.WriteAllBytes(temp, []);
            File.Replace(temp, copy, backup, true);
            File.Delete(backup);
            File.Delete(copy);
            return null;
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return Discard(backup, Discard(temp, Discard(copy, ex.Message)));
        }
    }

    /// <summary>Null when the hub may write and replace the file; nothing is changed.</summary>
    public static string? ProbeFile(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var replaceable = new FileInfo(path).Create(FileMode.Open,
                    FileSystemRights.ReadData | FileSystemRights.WriteData
                                              | FileSystemRights.Delete, FileShare.ReadWrite | FileShare.Delete, 1,
                    FileOptions.None, null);
            }
            else
            {
                using var writable = new FileStream(path, FileMode.Open, FileAccess.ReadWrite,
                    FileShare.ReadWrite | FileShare.Delete);
            }

            return null;
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return ex.Message;
        }
    }

    /// <summary>Deletes the hub's temporary files older than <see cref="OrphanAge"/> in the directory (not below). Returns what could not be deleted.</summary>
    public static IReadOnlyList<string> SweepOrphans(string directory, DateTimeOffset now)
    {
        var left = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*" + TempSuffix,
                         new EnumerationOptions { AttributesToSkip = 0 }))
                if (IsOwnTemp(Path.GetFileName(file)) && now - new DateTimeOffset(File.GetLastWriteTimeUtc(file),
                                                          TimeSpan.Zero) >= OrphanAge
                                                      && Delete(file) is { } failed)
                    left.Add(failed);
        }
        catch (Exception ex) when (IsIo(ex))
        {
            left.Add($"{directory} could not be swept: {ex.Message}");
        }

        return left;
    }

    /// <summary>A dot, a name, a dot, 32 lower-case hex digits, <see cref="TempSuffix"/>.</summary>
    internal static bool IsOwnTemp(string name)
    {
        if (!name.StartsWith('.', StringComparison.Ordinal) || !name.EndsWith(TempSuffix, StringComparison.Ordinal))
            return false;
        var stem = name[1..^TempSuffix.Length];
        var dot = stem.LastIndexOf('.', StringComparison.Ordinal);
        return dot > 0 && stem.Length - dot - 1 == 32 &&
               stem[(dot + 1)..].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    /// <summary>Null when the file is gone, else why it is left behind.</summary>
    private static string? Delete(string? file)
    {
        try
        {
            if (file is not null)
                File.Delete(file);
            return null;
        }
        catch (Exception ex) when (IsIo(ex))
        {
            return $"the temporary file {file} is left behind: {ex.Message}";
        }
    }

    private static string Discard(string? temp, string why)
    {
        return Delete(temp) is { } left ? $"{why}; {left}" : why;
    }
}

/// <summary>Written, left alone for <c>Reason</c>, or neither (already as the database renders it, or a shadow directory shows the card).</summary>
public sealed record CardWrite(string Path, bool Written, string? Reason);

/// <summary>Writes a card file from the database (D92, D93), and only when that cannot lose anything.</summary>
/// <remarks>
/// A file is replaced only when every guard in <c>WriteCardAsync</c> holds, else it is left as it is with the reason. The file is
/// written first and recorded second: a crash between the two reads back as an edit that changes nothing. Each card is its own
/// short writer transaction.
/// </remarks>
/// <param name="files">The clock a temporary file's age is read against.</param>
public sealed class Generator(
    HubWriter writer,
    HubReader reader,
    IUbtService ubt,
    IFactCutter? cutter = null,
    TimeProvider? files = null)
{
    private readonly IFactCutter _cutter = cutter ?? new FactCutter();
    private readonly TimeProvider _files = files ?? TimeProvider.System;

    /// <summary>Test seam: runs between a write's last look at the file and its replace.</summary>
    internal Action<string>? BeforeReplace { get; set; }

    /// <summary>Every card file of a flipped directory; a shadow directory is not touched.</summary>
    /// <exception cref="NotFoundException">The hub has no such directory.</exception>
    public async Task<WritePass> WriteDirectoryAsync(string directory, ChangeContext ctx, CancellationToken ct)
    {
        var key = MemoryFiles.Key(directory);
        var (dir, cards) = await reader
            .ReadAsync<MemoryDbContext, (MemoryDirectory?, List<(long Id, string RealPath)>)>(async (db, c) =>
            {
                var d = await db.Directories.FirstOrDefaultAsync(x => x.Path == key, c).ConfigureAwait(false);
                return d is null
                    ? (null, [])
                    : (d, (await (from v in db.CardVisibilities
                                  where v.DirectoryId == d.Id && !v.IsRemoved
                                  join card in db.Cards on v.CardId equals card.Id
                                  select new { card.Id, card.RealPath }).Distinct().OrderBy(x => x.Id).ToListAsync(c)
                            .ConfigureAwait(false))
                        .Select(x => (x.Id, x.RealPath)).ToList());
            }, ct).ConfigureAwait(false);
        if (dir is null)
            throw new NotFoundException($"memory directory {directory} is not in the hub");
        if (dir.State != DirectoryState.Flipped)
            return new WritePass(dir.Path, false, 0, []);
        var written = 0;
        var skipped = new List<SkippedWrite>();
        // sweep leftover temporary files before writing here again
        var now = _files.GetUtcNow();
        foreach (var place in cards.Select(x => Path.GetDirectoryName(x.RealPath)!).Append(dir.Path)
                     .Distinct(MemoryFiles.PathComparer))
            skipped.AddRange(MemoryFiles.SweepOrphans(place, now).Select(left => new SkippedWrite(place, left)));
        foreach (var (id, _) in cards)
        {
            var w = await WriteCardAsync(id, ctx, ct).ConfigureAwait(false);
            if (w.Written)
                written++;
            else if (w.Reason is not null)
                skipped.Add(new SkippedWrite(w.Path, w.Reason));
        }

        return new WritePass(dir.Path, true, written, skipped);
    }

    public async Task<CardWrite> WriteCardAsync(long cardId, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var state = await reader.ReadAsync<MemoryDbContext, CardState?>(async (db, c) =>
        {
            var card = await db.Cards.FirstOrDefaultAsync(x => x.Id == cardId, c).ConfigureAwait(false);
            if (card is null)
                return null;
            var directories = await (from v in db.CardVisibilities
                                     where v.CardId == cardId && !v.IsRemoved
                                     join d in db.Directories on v.DirectoryId equals d.Id
                                     select d).Distinct().ToListAsync(c).ConfigureAwait(false);
            return new CardState(card, directories, await StoredCards.LiveAsync(db, cardId, c).ConfigureAwait(false),
                await db.GeneratedFiles.FirstOrDefaultAsync(g => g.CardId == cardId, c).ConfigureAwait(false));
        }, ct).ConfigureAwait(false);
        if (state is null)
            return new CardWrite("", false, null);
        var card = state.Card;
        var path = card.RealPath;
        // the file is the truth while any directory that shows it is in the shadow phase; a card no directory shows is gone
        if (CardOwnership.Of([.. state.Directories.Select(d => d.State)]) != CardOwner.Hub)
            return new CardWrite(path, false, null);
        // unreadable is unknown, and a missing file is never recreated
        var read = MemoryFiles.Read(path);
        if (read.Error is { } error)
            return new CardWrite(path, false, $"cannot be read, nothing written: {error}");
        if (read.Missing)
            return new CardWrite(path, false,
                "the file is gone, nothing written: the back-flow takes a deleted card in");
        var bytes = read.Bytes!;
        var hash = MemoryFiles.Hash(bytes);
        // an edit made since the hub last read the file is taken in first
        if (!string.Equals(hash, card.ContentHash, StringComparison.Ordinal))
            return new CardWrite(path, false,
                "edited since the hub last read it, nothing written: the back-flow takes the edit in first");
        string rendered;
        IReadOnlyList<(CardFact Position, Fact Fact)> order;
        try
        {
            rendered = StoredCards.Render(card, state.Live, out order);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        {
            return new CardWrite(path, false, $"cannot be rendered from the hub, nothing written: {ex.Message}");
        }

        var next = Encoding.UTF8.GetBytes(rendered);
        var held = state.Held is { } h && string.Equals(h.ContentHash, hash, StringComparison.Ordinal);
        if (bytes.AsSpan().SequenceEqual(next))
        {
            // in step: the hub now holds this content as one it reproduces
            if (!held)
                await RecordAsync(cardId, rendered, hash, ctx, ct).ConfigureAwait(false);
            return new CardWrite(path, false, null);
        }

        // never work text into a file that only personal directories show
        var classes = (await ubt.OrgsAsync(ct).ConfigureAwait(false)).ToDictionary(o => o.Id, o => o.DataClass);

        DataClass Of(long org)
        {
            return classes.GetValueOrDefault(org, DataClass.Work);
        }

        if (state.Live.Select(x => Of(x.Fact.OrgId)).Append(Of(card.OrgId)).Max() >
            state.Directories.Max(d => Of(d.OrgId)))
            return new CardWrite(path, false,
                "holds work-class facts and only personal directories show it, nothing written");
        // only over content the hub has proved it reproduces
        if (!held)
            return new CardWrite(path, false,
                "the hub has never reproduced this file's content byte for byte, nothing written");
        // the hub's own write must read back as what the hub holds
        if (Unstable(path, rendered, order) is { } unstable)
            return new CardWrite(path, false, $"{unstable}, nothing written");
        // temp file, flush, last look, replace keeping a backup, compare the backup
        var kept = new List<string>();
        if (MemoryFiles.Replace(path, bytes, next, BeforeReplace, kept) is { } failed)
        {
            // also recorded in the database: a log line alone is lost with the log
            if (kept.Count > 0)
                await KeptAsync(cardId, kept, failed, ctx, ct).ConfigureAwait(false);
            return new CardWrite(path, false, $"cannot be written: {failed}");
        }

        await RecordAsync(cardId, rendered, MemoryFiles.Hash(next), ctx, ct).ConfigureAwait(false);
        return new CardWrite(path, true, null);
    }

    private string? Unstable(string path, string rendered, IReadOnlyList<(CardFact Position, Fact Fact)> order)
    {
        var hasBom = rendered.StartsWith(RoundTripCheck.Bom, StringComparison.Ordinal);
        var cut = _cutter.Cut(new CardParser().Parse(new CardSource(path, hasBom ? rendered[1..] : rendered, hasBom)));
        var facts = cut.Facts.OrderBy(f => f.Ordinal).ToList();
        if (!Coverage.Of(cut.Document, cut.Facts, cut.Segments).IsComplete)
            return "the rendering would lose lines when read back";
        if (facts.Count != order.Count)
            return $"the rendering would read back as {facts.Count} facts where the hub holds {order.Count}";
        for (var i = 0; i < facts.Count; i++)
        {
            var (position, fact) = order[i];
            if (!Same(facts[i].Text, position.TextVariant ?? fact.Text) || !Same(facts[i].Why,
                                                                            position.WhyVariant ?? fact.Why)
                                                                        || !Same(facts[i].HowToApply,
                                                                            position.HowVariant ?? fact.HowToApply))
                return $"fact {i + 1} of the rendering would read back in other words";
        }

        return null;
    }

    private static bool Same(string? a, string? b)
    {
        return string.Equals(a ?? "", b ?? "", StringComparison.Ordinal);
    }

    private Task RecordAsync(long cardId, string content, string hash, ChangeContext ctx, CancellationToken ct)
    {
        return writer.WriteAsync(ctx with { IdempotencyKey = null }, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            var card = await db.Cards.FirstAsync(x => x.Id == cardId, c).ConfigureAwait(false);
            card.ContentHash = hash;
            await HoldAsync(db, card, content, hash, s.Now, c).ConfigureAwait(false);
            return await db.SaveChangesAsync(c).ConfigureAwait(false);
        }, ct);
    }

    private Task KeptAsync(long cardId, IReadOnlyList<string> kept, string why, ChangeContext ctx, CancellationToken ct)
    {
        return writer.WriteAsync(ctx with { IdempotencyKey = null }, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            var card = await db.Cards.FirstAsync(x => x.Id == cardId, c).ConfigureAwait(false);
            db.Conflicts.Add(new FileConflict
            {
                OrgId = card.OrgId, CardId = card.Id,
                Notice = $"{FileConflict.ContentKept} {string.Join(", ", kept)}: {why}", DetectedAt = s.Now
            });
            return await db.SaveChangesAsync(c).ConfigureAwait(false);
        }, ct);
    }

    internal static async Task HoldAsync(MemoryDbContext db, Card card, string content, string hash, DateTimeOffset now,
        CancellationToken ct)
    {
        var row = await db.GeneratedFiles.FirstOrDefaultAsync(g => g.CardId == card.Id || g.Path == card.RealPath, ct)
            .ConfigureAwait(false);
        if (row is null)
        {
            row = new GeneratedFile { Path = card.RealPath };
            db.GeneratedFiles.Add(row);
        }

        (row.CardId, row.OrgId, row.Content, row.ContentHash, row.GeneratedAt) =
            (card.Id, card.OrgId, content, hash, now);
    }

    private sealed record CardState(
        Card Card,
        IReadOnlyList<MemoryDirectory> Directories,
        IReadOnlyList<(CardFact Position, Fact Fact)> Live,
        GeneratedFile? Held);
}