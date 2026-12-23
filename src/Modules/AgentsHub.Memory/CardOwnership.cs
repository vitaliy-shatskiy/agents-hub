using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

/// <summary>Who holds the truth of a card file (D92).</summary>
internal enum CardOwner
{
    /// <summary>No directory shows the card any more.</summary>
    Unshown,

    /// <summary>A directory in the shadow phase shows it: the file is the truth.</summary>
    File,

    /// <summary>Every directory that shows it is flipped: the hub writes the file.</summary>
    Hub
}

/// <summary>The hub owns a card only when at least one directory shows it and every one that does is flipped (D92); else its file is the truth.</summary>
internal static class CardOwnership
{
    public static CardOwner Of(IReadOnlyCollection<DirectoryState> shownBy)
    {
        ArgumentNullException.ThrowIfNull(shownBy);
        return shownBy.Count == 0 ? CardOwner.Unshown :
            shownBy.All(s => s == DirectoryState.Flipped) ? CardOwner.Hub : CardOwner.File;
    }

    public static async Task<Dictionary<long, CardOwner>> OfAsync(MemoryDbContext db, IReadOnlyCollection<long> cardIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(cardIds);
        var ids = cardIds.Distinct().ToList();
        var shown = (await (from v in db.CardVisibilities
                            where ids.Contains(v.CardId) && !v.IsRemoved
                            join d in db.Directories on v.DirectoryId equals d.Id
                            select new { v.CardId, d.State }).ToListAsync(ct).ConfigureAwait(false))
            .ToLookup(x => x.CardId, x => x.State);
        return ids.ToDictionary(id => id, id => Of([.. shown[id]]));
    }

    public static async Task<CardOwner> OfAsync(MemoryDbContext db, long cardId, CancellationToken ct)
    {
        return (await OfAsync(db, [cardId], ct).ConfigureAwait(false))[cardId];
    }
}