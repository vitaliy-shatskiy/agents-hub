using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Persistence;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Memory.Import;

/// <summary>The fact loop of a changed card: each fact of the file stands on the fact at its old position, a moved one, or a stored or new one.</summary>
public sealed partial class MemoryImporter
{
    /// <summary>Returns the old facts the card lets go of (with successor or joined fact) and the fact standing for each of its facts, in file order.</summary>
    private static async Task<(Dictionary<long, (Fact Fact, Fact? Successor, Fact? Joined)> Released, Fact[] Standing)>
        WriteCardFactsAsync(MemoryDbContext db,
            DateTimeOffset now, CardFactsWrite w, Scan scan, Run run, CancellationToken ct)
    {
        var (card, facts, aligned, old, keys, positions) = (w.Card, w.Facts, w.Aligned, w.Old, w.Keys, w.Positions);
        var (cardOrg, factType, lastWrite, validFrom) = (w.CardOrg, w.FactType, w.LastWrite, w.ValidFrom);
        var closed = lastWrite is not null;
        var released = new Dictionary<long, (Fact Fact, Fact? Successor, Fact? Joined)>();
        var standing = new Fact[facts.Count];
        var slots = new CardFact?[facts.Count];
        // only positions whose fact does not already fit look one up: a move in the loop only makes a fact fit
        var sought = Enumerable.Range(0, facts.Count).Where(i =>
                !(aligned[i].Old >= 0 && aligned[i].Same && Fits(old[aligned[i].Old].Fact, cardOrg, factType, closed)))
            .Select(i => keys[i]).Distinct(StringComparer.Ordinal).ToList();
        var lookup = await StandingFacts.ReadAsync(db, cardOrg, factType, closed, sought, ct).ConfigureAwait(false);
        var created = new List<Fact>();
        for (var i = 0; i < facts.Count; i++)
        {
            CardFact? position = null;
            Fact? before = null;
            if (aligned[i].Old >= 0)
                (position, before) = old[aligned[i].Old];
            Fact fact;
            if (before is not null && aligned[i].Same && Fits(before, cardOrg, factType, closed))
            {
                fact = before;
            }
            else if (before is not null && aligned[i].Same && before.RetireReason is null
                     && !await HeldElsewhereAsync(db, before.Id, card.Id, ct).ConfigureAwait(false))
            {
                // the same words under a new organisation, type or archive state, and no other card holds them: the row moves, id kept
                fact = before;
                (fact.OrgId, fact.Type, fact.UpdatedAt) = (cardOrg, factType, now);
                if (closed && fact.ValidTo is null)
                {
                    (fact.ValidTo, fact.ValidFrom) = (lastWrite,
                        fact.ValidFrom > lastWrite ? lastWrite.Value : fact.ValidFrom);
                    run.Left.Add(
                        fact); // archived: history now, so the facts naming it are to be looked at again
                }
                else if (!closed)
                {
                    fact.ValidTo = null;
                }

                lookup.Moved(fact);
            }
            else
            {
                // one organisation, one type, one validity state; only card facts of no project, never retired
                var f = facts[i];
                var kept = lookup.Find(keys[i]);
                var isNew = kept is null;
                // split off for another organisation, type or archive state: the new fact keeps the old one's freshness state
                var split = before is not null && aligned[i].Same;
                if (kept is null)
                {
                    kept = new Fact
                    {
                        OrgId = cardOrg, Type = factType, Text = f.Text, Why = f.Why, HowToApply = f.HowToApply,
                        NormalizedHash = keys[i],
                        ValidFrom = validFrom, ValidTo = lastWrite, SourceKind = CardSource, SourceRef = w.RealPath,
                        CreatedAt = now, UpdatedAt = now
                    };
                    if (split)
                        FactFreshness.Carry(before!, kept, MoreStrict(before!.OrgId, kept.OrgId, scan.Classes));
                    db.Facts.Add(kept);
                    lookup.Created(kept, keys[i]);
                    created.Add(kept);
                }
                else if (split && kept.Id != before!.Id &&
                         FactFreshness.Carry(before, kept, MoreStrict(before.OrgId, kept.OrgId, scan.Classes)))
                {
                    kept.UpdatedAt = now;
                }

                fact = kept;
                // an edit takes the new fact as successor, or joins a fact already standing for its words
                if (before is not null)
                    released[before.Id] = Release(before, kept, aligned[i].Same, isNew);
            }

            (slots[i], standing[i]) = (position, fact);
        }

        // one save for all created facts (a save per fact walks every tracked entity), so ids exist before positions name them
        if (created.Count > 0)
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            run.Created.AddRange(created.Select(x => x.Id));
        }

        for (var i = 0; i < facts.Count; i++)
        {
            var (f, fact) = (facts[i], standing[i]);
            var position = slots[i];
            if (position is null)
            {
                position = new CardFact { CardId = card.Id, Ordinal = positions[i] };
                db.CardFacts.Add(position);
            }

            (position.FactId, position.OrgId) = (fact.Id, cardOrg);
            (position.TextVariant, position.WhyVariant, position.HowVariant) =
                (Variant(f.Text, fact.Text), Variant(f.Why, fact.Why), Variant(f.HowToApply, fact.HowToApply));
        }

        return (released, standing);
    }

    /// <summary>Neither successor nor joined when the words stayed.</summary>
    private static (Fact Fact, Fact? Successor, Fact? Joined) Release(Fact before, Fact kept, bool same, bool isNew)
    {
        return (same, isNew) switch
        {
            (true, _) => (before, null, null),
            (_, true) => (before, kept, null),
            _ => (before, null, kept)
        };
    }

    /// <summary>A successor takes reasons, kind and check; a fact the edit joined takes the stale reasons only. Returns the retire reason.</summary>
    private static string HandOver(DateTimeOffset now, Fact fact, (Fact? Successor, Fact? Joined) after, string reason,
        IReadOnlyDictionary<long, DataClass> classes)
    {
        var (successor, joined) = after;
        if (successor is { SupersedesId: null } && successor.Id != fact.Id)
        {
            successor.SupersedesId = fact.Id;
            FactFreshness.Carry(fact, successor, MoreStrict(fact.OrgId, successor.OrgId, classes), true);
            return MemoryService.SupersededReason;
        }

        if (joined is not null && joined.Id != fact.Id && !VerifiedSince(joined, fact) &&
            FactFreshness.CarryReasons(fact, joined, MoreStrict(fact.OrgId, joined.OrgId, classes)))
            joined.UpdatedAt = now;
        return reason;
    }

    /// <summary>True when <paramref name="joined"/> was verified after <paramref name="fact"/> last changed.</summary>
    /// <remarks>Bounded by <c>UpdatedAt</c>, not <c>StaleAt</c>; it errs towards re-verifying, so a stale fact never looks fresh.</remarks>
    private static bool VerifiedSince(Fact joined, Fact fact)
    {
        return joined.VerifiedAt is { } verified && verified > fact.UpdatedAt;
    }

    private sealed record CardFactsWrite(
        Card Card,
        string RealPath,
        IReadOnlyList<CutFact> Facts,
        (int Old, bool Same)[] Aligned,
        IReadOnlyList<(CardFact Position, Fact Fact)> Old,
        IReadOnlyList<string> Keys,
        IReadOnlyList<int> Positions,
        long CardOrg,
        FactType FactType,
        DateTimeOffset? LastWrite,
        DateTimeOffset ValidFrom);
}