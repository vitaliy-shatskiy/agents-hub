using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Paths;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.BackFlow;

/// <summary>File changes into the database (D32, D92), through the import itself, so a changed file takes the one hardened path.</summary>
/// <remarks>
/// A file whose bytes the hub last read or wrote is no change (content compared, not timestamps). Roots outside the changed one count
/// as unread, so a new card is classed the strictest they might make it, and only a pass that reads every root may lower it.
/// The file wins over a hub change it does not carry, recorded as a <see cref="FileConflict"/>. One pass runs at a time; the writer
/// is never held for a whole pass.
/// </remarks>
public sealed class BackFlowService(
    HubReader reader,
    IMemoryImporter importer,
    Generator generator,
    IReadOnlyList<MemoryRoot> configured,
    TimeProvider time)
    : IBackFlow, IDisposable
{
    private static readonly TimeSpan MissingPoll = TimeSpan.FromMilliseconds(100);
    private readonly SemaphoreSlim _pass = new(1, 1);

    /// <summary>How long a pass waits for a missing file to come back (a delete-then-rename save).</summary>
    internal TimeSpan MissingGrace { get; init; } = TimeSpan.FromMilliseconds(500);

    public async Task<BackFlowResult> FileChangedAsync(string path, ChangeContext ctx, CancellationToken ct,
        bool force = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(ctx);
        var full = Path.GetFullPath(path);
        if (!full.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            throw new RefusedException($"{path} is not a markdown file: only memory cards and MEMORY.md flow back");
        var root = configured.FirstOrDefault(r => Under(full, r.Path)) ?? RootOfReal(full)
            ?? throw new RefusedException($"{path} is under no configured memory root (Memory:Roots)");
        // an editor that saves by delete-then-rename leaves the name empty for a moment: wait before taking the card for gone
        for (var waited = TimeSpan.Zero; waited < MissingGrace && !File.Exists(full); waited += MissingPoll)
            await Task.Delay(MissingPoll, time, ct).ConfigureAwait(false);
        await _pass.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // the hub's own write, or a file that is as the hub last read it: nothing to take in
            var real = Real(full);
            var held = await reader.ReadAsync<MemoryDbContext, (string? Hash, bool Generated)>(async (db, c) =>
            {
                var card = await db.Cards.FirstOrDefaultAsync(x => x.RealPath == real, c).ConfigureAwait(false);
                return card is null
                    ? (null, false)
                    : (card.ContentHash,
                        await db.GeneratedFiles
                            .AnyAsync(g => g.CardId == card.Id && g.ContentHash == card.ContentHash, c)
                            .ConfigureAwait(false));
            }, ct).ConfigureAwait(false);
            if (!force && held.Hash is { Length: > 0 } hash && MemoryFiles.Read(real) is { Bytes: { } bytes } &&
                MemoryFiles.Hash(bytes) == hash)
                return new BackFlowResult(full, held.Generated, 0, 0, 0, 0, []);
            var results = await PassAsync([root], ctx, ct).ConfigureAwait(false);
            return results.FirstOrDefault(r => MemoryFiles.PathComparer.Equals(r.Path, real))
                   ?? new BackFlowResult(full, false, 0, 0, 0, 0, []);
        }
        finally
        {
            _pass.Release();
        }
    }

    public async Task<IReadOnlyList<BackFlowResult>> RescanAsync(ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        await _pass.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await PassAsync(configured, ctx, ct).ConfigureAwait(false);
        }
        finally
        {
            _pass.Release();
        }
    }

    public void Dispose()
    {
        _pass.Dispose();
    }

    private async Task<IReadOnlyList<BackFlowResult>> PassAsync(IReadOnlyList<MemoryRoot> roots, ChangeContext ctx,
        CancellationToken ct)
    {
        var context = ctx with { IdempotencyKey = null };
        var keys = roots.Select(r => MemoryFiles.Key(r.Path)).ToHashSet(MemoryFiles.PathComparer);
        var before = await CardsOfAsync(keys, ct).ConfigureAwait(false);
        var report = await importer
            .ImportAsync(new MemoryImportOptions(roots, false) { Configured = configured, HoldOrganisations = true },
                context, ct)
            .ConfigureAwait(false);
        var notices = report.Conflicts.GroupBy(c => c.Card, MemoryFiles.PathComparer)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(c => c.Notice)],
                MemoryFiles.PathComparer);
        var after = (await CardsOfAsync(keys, ct).ConfigureAwait(false)).ToDictionary(b => b.CardId);
        var results = new List<BackFlowResult>();
        var byId = before.ToDictionary(b => b.CardId);
        foreach (var now in after.Values.Where(a =>
                     !byId.TryGetValue(a.CardId, out var b) || b.ContentHash != a.ContentHash ||
                     !b.Live.SequenceEqual(a.Live)
                     || notices.ContainsKey(a.RealPath)))
            results.Add(await CountAsync(now.RealPath, byId.GetValueOrDefault(now.CardId)?.Live ?? [], now.Live,
                    notices.GetValueOrDefault(now.RealPath) ?? [], ct)
                .ConfigureAwait(false));
        // a card a deleted file took away
        foreach (var gone in before.Where(b =>
                     !after.ContainsKey(b.CardId) || (after[b.CardId].Live.Count == 0 && b.Live.Count > 0 &&
                                                      after[b.CardId].ContentHash.Length == 0)))
            if (results.All(r => !MemoryFiles.PathComparer.Equals(r.Path, gone.RealPath)))
                results.Add(await CountAsync(gone.RealPath, gone.Live, [],
                    notices.GetValueOrDefault(gone.RealPath) ?? [], ct).ConfigureAwait(false));
        foreach (var root in roots)
            if (await IsFlippedAsync(MemoryFiles.Key(root.Path), ct).ConfigureAwait(false))
                await generator.WriteDirectoryAsync(root.Path, context, ct).ConfigureAwait(false);
        return results;
    }

    private Task<List<Before>> CardsOfAsync(IReadOnlySet<string> roots, CancellationToken ct)
    {
        return reader.ReadAsync<MemoryDbContext, List<Before>>(async (db, c) =>
        {
            var directories = (await db.Directories.ToListAsync(c).ConfigureAwait(false))
                .Where(d => roots.Contains(d.Path)).Select(d => d.Id).ToList();
            var cards = await (from v in db.CardVisibilities
                               where directories.Contains(v.DirectoryId)
                               join card in db.Cards on v.CardId equals card.Id
                               select card).Distinct().ToListAsync(c).ConfigureAwait(false);
            var ids = cards.Select(x => x.Id).ToList();
            var live = (await db.CardFacts.Where(x => ids.Contains(x.CardId) && !x.IsRemoved).OrderBy(x => x.Ordinal)
                .Select(x => new { x.CardId, x.FactId })
                .ToListAsync(c).ConfigureAwait(false)).ToLookup(x => x.CardId, x => x.FactId);
            return [.. cards.Select(x => new Before(x.Id, x.RealPath, x.ContentHash, [.. live[x.Id]]))];
        }, ct);
    }

    private Task<bool> IsFlippedAsync(string directory, CancellationToken ct)
    {
        return reader.ReadAsync<MemoryDbContext, bool>(
            (db, c) => db.Directories.AnyAsync(d => d.Path == directory && d.State == DirectoryState.Flipped, c), ct);
    }

    private async Task<BackFlowResult> CountAsync(string path, IReadOnlyList<long> before, IReadOnlyList<long> after,
        IReadOnlyList<string> conflicts, CancellationToken ct)
    {
        var old = before.ToHashSet();
        var fresh = after.Where(id => !old.Contains(id)).ToList();
        var supersedes = await reader.ReadAsync<MemoryDbContext, List<long>>((db, c) =>
            db.Facts.Where(f => fresh.Contains(f.Id) && f.SupersedesId != null).Select(f => f.SupersedesId!.Value)
                .ToListAsync(c), ct).ConfigureAwait(false);
        var kept = after.Count(old.Contains);
        var updated = supersedes.Count(old.Contains);
        return new BackFlowResult(path, false, kept, updated, fresh.Count - updated,
            old.Count(id => !after.Contains(id)) - updated, conflicts);
    }

    private static bool Under(string full, string root)
    {
        var r = MemoryFiles.Key(root);
        return full.StartsWith(r + Path.DirectorySeparatorChar,
            MemoryFiles.PathComparer.Equals("a", "A") ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>The root whose real path holds this path's, so a path reached through a junction matches; null when it cannot be resolved.</summary>
    private MemoryRoot? RootOfReal(string full)
    {
        if (TryReal(full) is not { } real)
            return null;
        return configured.FirstOrDefault(r => TryReal(r.Path) is { } root && Under(real, root));
    }

    private static string? TryReal(string path)
    {
        try
        {
            return RealPaths.Resolve(path);
        }
        catch (Exception ex) when (MemoryFiles.IsIo(ex))
        {
            return null;
        }
    }

    private static string Real(string path)
    {
        try
        {
            return RealPaths.Resolve(path);
        }
        catch (Exception ex) when (MemoryFiles.IsIo(ex))
        {
            return path;
        }
    }

    private sealed record Before(long CardId, string RealPath, string ContentHash, IReadOnlyList<long> Live);
}