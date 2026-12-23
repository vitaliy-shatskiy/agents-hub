using System.Text;
using System.Text.Json;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Cards;

/// <summary>A card in the tree. Counts are of the live facts the scope sees; <c>Differs</c> compares the hub's rendering with the file's bytes.</summary>
/// <param name="DirectoryId">The first directory of the scope's that shows the card.</param>
/// <param name="ProjectId">That directory's project.</param>
public sealed record CardListItem(
    long Id,
    string Slug,
    string RealPath,
    FactType? Type,
    string? Description,
    long OrgId,
    long? ProjectId,
    long? DirectoryId,
    CardOwnerKind Owner,
    int Facts,
    int Stale,
    bool Differs);

/// <summary>Who holds the truth of a card file (D92): no directory shows it, its file, or the hub.</summary>
public enum CardOwnerKind
{
    None,
    File,
    Hub
}

/// <summary>The lines one fact is written on in a card's rendering, 1-based and inclusive.</summary>
public sealed record FactSpan(long FactId, int FirstLine, int LastLine);

/// <summary>One card's file as read now, beside the hub's rendering of it.</summary>
/// <param name="Bytes">The bytes as read; null when too large, missing or unreadable.</param>
/// <param name="Sha256">Lower-hex, also for a too-large file.</param>
/// <param name="Unreadable">Why it could not be read; null when read or missing.</param>
/// <param name="Equal">The rendering's UTF-8 bytes are the file's.</param>
/// <param name="Spans">Lines of the rendering.</param>
#pragma warning disable CA1819 // the exact bytes read, sent as they are
public sealed record CardFileView(
    long CardId,
    string RealPath,
    byte[]? Bytes,
    string? Sha256,
    long Size,
    bool TooLarge,
    bool Missing,
    string? Unreadable,
    bool HasBom,
    string LineEnding,
    bool EndsWithNewline,
    string? Name,
    string? Type,
    string? Description,
    string Rendered,
    bool Equal,
    RoundTripDifference? FirstDifference,
    IReadOnlyList<FactSpan> Spans,
    CardOwnerKind Owner);
#pragma warning restore CA1819

/// <summary>The memory cards a scope sees (architecture 8.1): a directory of the scope shows the card, and the scope sees every fact it holds.</summary>
public interface IMemoryCards
{
    /// <summary>The cards the scope sees, by slug, capped, with the total.</summary>
    /// <exception cref="Storage.NotFoundException">The scope's project or organisation does not exist.</exception>
    Task<(IReadOnlyList<CardListItem> Cards, int Total)> CardsAsync(OrgScope scope, CancellationToken ct);

    /// <summary>One card: the file's bytes as read now, the hub's rendering and whether they are equal.</summary>
    /// <exception cref="Storage.NotFoundException">No such card, or the scope does not see it.</exception>
    Task<CardFileView> CardFileAsync(long cardId, OrgScope scope, CancellationToken ct);
}

/// <inheritdoc cref="IMemoryCards"/>
/// <remarks>Nothing is normalised: bytes, hash and comparison come from one read of the file.</remarks>
public sealed class MemoryCards(HubReader reader, IUbtService ubt, IMemoryService memory) : IMemoryCards
{
    public const int MaxBytes = 1 << 20;
    public const int MaxCards = 500;

    /// <summary>The one file read of <see cref="CardFileAsync" /> (and of each listed card); tests count it.</summary>
    internal Func<string, FileRead> ReadFile { get; set; } = MemoryFiles.Read;

    public async Task<(IReadOnlyList<CardListItem> Cards, int Total)> CardsAsync(OrgScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var (cards, live, shown) = await reader.ReadAsync<MemoryDbContext, (List<CardRow>, List<Live>, List<Shown>)>(
            async (db, c) => (
                await db.Cards.Select(k => new CardRow(k.Id, k.Slug, k.RealPath, k.Type, k.Description, k.OrgId))
                    .ToListAsync(c).ConfigureAwait(false),
                await LiveOf(db, null).ToListAsync(c).ConfigureAwait(false),
                await ShownOf(db, null).ToListAsync(c).ConfigureAwait(false)), ct).ConfigureAwait(false);
        var seen = await SeenAsync(scope, null, ct).ConfigureAwait(false);
        var liveBy = live.ToLookup(x => x.CardId);
        var shownBy = shown.ToLookup(x => x.CardId);
        var visible = cards.Where(k => seen.Cards.Contains(k.Id))
            .OrderBy(k => k.Slug, StringComparer.Ordinal).ThenBy(k => k.RealPath, StringComparer.Ordinal).ToList();
        var listed = visible.Take(MaxCards).ToList();
        var ids = listed.Select(k => k.Id).ToList();
        // one read transaction renders the listed cards; their files are read after it
        var (rendered, owners) = await reader
            .ReadAsync<MemoryDbContext, (Dictionary<long, string?>, Dictionary<long, CardOwner>)>(async (db, c) =>
            {
                var entities = await db.Cards.Where(k => ids.Contains(k.Id)).ToListAsync(c).ConfigureAwait(false);
                var positions = (await (from cf in db.CardFacts
                                        where ids.Contains(cf.CardId) && !cf.IsRemoved
                                        join f in db.Facts on cf.FactId equals f.Id
                                        select new { cf, f }).ToListAsync(c).ConfigureAwait(false)).ToLookup(x => x.cf.CardId);
                var texts = entities.ToDictionary(k => k.Id,
                    k => RenderOrNull(k, [.. positions[k.Id].OrderBy(x => x.cf.Ordinal).Select(x => (x.cf, x.f))]));
                return (texts, await CardOwnership.OfAsync(db, ids, c).ConfigureAwait(false));
            }, ct).ConfigureAwait(false);
        var items = new List<CardListItem>(listed.Count);
        foreach (var k in listed)
        {
            var read = ReadFile(k.RealPath);
            var differs = read.Bytes is not { } bytes || rendered.GetValueOrDefault(k.Id) is not { } text
                                                      || !bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(text));
            // distinct facts: a fact shown at two positions of the card (a merge inside it) counts once; a seen card's facts are all seen
            var facts = liveBy[k.Id].DistinctBy(x => x.FactId).ToList();
            // the first directory of the scope's that shows it, never another one (architecture 8.1, V3)
            var home = shownBy[k.Id].OrderBy(x => x.DirectoryId).FirstOrDefault(d => seen.Directory(d, k.Type));
            items.Add(new CardListItem(k.Id, k.Slug, k.RealPath, k.Type, k.Description, k.OrgId, home?.ProjectId,
                home?.DirectoryId,
                Kind(owners.GetValueOrDefault(k.Id)), facts.Count, facts.Count(x => x.IsStale), differs));
        }

        return (items, visible.Count);
    }

    public async Task<CardFileView> CardFileAsync(long cardId, OrgScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var held = await reader
            .ReadAsync<MemoryDbContext, (Card Card, List<(CardFact, Fact)> Positions, List<Live> Live, List<Shown> Shown
                , CardOwner Owner)?>(
                async (db, c) =>
                {
                    var card = await db.Cards.FirstOrDefaultAsync(k => k.Id == cardId, c).ConfigureAwait(false);
                    if (card is null)
                        return null;
                    return (card, [.. await StoredCards.LiveAsync(db, cardId, c).ConfigureAwait(false)],
                        await LiveOf(db, cardId).ToListAsync(c).ConfigureAwait(false),
                        await ShownOf(db, cardId).ToListAsync(c).ConfigureAwait(false),
                        await CardOwnership.OfAsync(db, cardId, c).ConfigureAwait(false));
                }, ct).ConfigureAwait(false);
        var notFound = new NotFoundException($"memory card {cardId} does not exist or this scope does not see it");
        if (held is not { } h)
            throw notFound;
        if (!(await SeenAsync(scope, [cardId], ct).ConfigureAwait(false)).Cards.Contains(cardId))
            throw notFound;
        var card = h.Card;
        string rendered;
        IReadOnlyList<FactSpan> spans;
        RoundTripDifference? cannotRender = null;
        try
        {
            (rendered, spans) = StoredCards.RenderWithSpans(card, h.Positions);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        {
            (rendered, spans) = ("", []);
            cannotRender = MemoryDirectories.Whole(card.RealPath, $"cannot be rendered from the hub: {ex.Message}")
                .Difference;
        }

        var fm = card.FrontmatterRaw is { } raw
            ? new CardParser().Parse(new CardSource(card.RealPath, raw, false)).Frontmatter
            : null;
        // the one read: the bytes sent, their hash and the comparison all come from it
        var read = ReadFile(card.RealPath);
        var (hasBom, ending, endsWithNewline) = (card.HasBom, card.LineEnding, card.EndsWithNewline);
        bool equal;
        RoundTripDifference? first;
        if (read.Bytes is { } bytes)
        {
            if (CardParser.TryDecode(card.RealPath, bytes, out var source))
            {
                var split = CardParser.SplitLines(source!.Text);
                (hasBom, ending, endsWithNewline) = (source.HasBom, split.Ending, split.EndsWithNewline);
            }

            var result = cannotRender is null ? MemoryDirectories.Compare(card.RealPath, bytes, rendered) : null;
            (equal, first) = (result?.Equal ?? false, result?.Difference ?? cannotRender);
        }
        else
        {
            (equal, first) = (false,
                MemoryDirectories.Whole(card.RealPath,
                    read.Missing ? "missing on disk" : $"could not be read: {read.Error}").Difference);
        }

        var size = read.Bytes?.LongLength ?? 0;
        var tooLarge = size > MaxBytes;
        return new CardFileView(card.Id, card.RealPath, tooLarge ? null : read.Bytes,
            read.Bytes is { } b ? MemoryFiles.Hash(b) : null, size, tooLarge,
            read.Missing, read.Error, hasBom, ending.ToString(), endsWithNewline, fm?.Name, fm?.Type, fm?.Description,
            rendered, equal, first, spans,
            Kind(h.Owner));
    }

    private static IQueryable<Live> LiveOf(MemoryDbContext db, long? cardId)
    {
        return from cf in db.CardFacts
               where !cf.IsRemoved && (cardId == null || cf.CardId == cardId)
               join f in db.Facts on cf.FactId equals f.Id
               where f.ValidTo == null
               select new Live(cf.CardId, f.Id, f.IsStale);
    }

    private static IQueryable<Shown> ShownOf(MemoryDbContext db, long? cardId)
    {
        return from v in db.CardVisibilities
               where !v.IsRemoved && (cardId == null || v.CardId == cardId)
               join d in db.Directories on v.DirectoryId equals d.Id
               select new Shown(v.CardId, d.Id, d.OrgId, d.ProjectId);
    }

    /// <summary>The cards the scope sees among <paramref name="cardIds"/> (all when null).</summary>
    private async Task<Seen> SeenAsync(OrgScope scope, IReadOnlyCollection<long>? cardIds, CancellationToken ct)
    {
        var personal = (await ubt.OrgsAsync(ct).ConfigureAwait(false)).Where(o => o.DataClass == DataClass.Personal)
            .Select(o => o.Id).ToHashSet();
        long? projectOrg = null;
        if (scope.ProjectId is { } pid)
            projectOrg = (await ubt.ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => p.Id == pid)?.OrgId
                         ?? throw new NotFoundException($"project {pid} does not exist");
        var cards = (await memory.SiteCardsAsync(cardIds, scope, ct).ConfigureAwait(false)).ToHashSet();
        return new Seen(cards,
            (d, type) => SiteScope.OwnsCardIn(scope, d.OrgId, d.ProjectId, type, personal, projectOrg));
    }

    private static string? RenderOrNull(Card card, IReadOnlyList<(CardFact, Fact)> live)
    {
        try
        {
            return StoredCards.Render(card, live);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        {
            // a card that cannot be rendered differs from its file; CardFileAsync names the reason
            return null;
        }
    }

    private static CardOwnerKind Kind(CardOwner owner)
    {
        return owner switch
        {
            CardOwner.File => CardOwnerKind.File,
            CardOwner.Hub => CardOwnerKind.Hub,
            _ => CardOwnerKind.None
        };
    }

    private sealed record CardRow(
        long Id,
        string Slug,
        string RealPath,
        FactType? Type,
        string? Description,
        long OrgId);

    private sealed record Shown(long CardId, long DirectoryId, long OrgId, long? ProjectId);

    private sealed record Live(long CardId, long FactId, bool IsStale);

    private sealed record Seen(HashSet<long> Cards, Func<Shown, FactType?, bool> Directory);
}