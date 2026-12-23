using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Import;

/// <summary>Phase 2 of the import: nodes, holds, fingerprints and gone cards, then the links and citations of every card read.</summary>
public sealed partial class MemoryImporter
{
    private async Task<GraphInput> ReadGraphInputAsync(MemoryDbContext db, Run run, CancellationToken ct)
    {
        var links = await ResolveAllAsync(db, run, ct).ConfigureAwait(false);
        var cards = (await db.Cards.ToListAsync(ct).ConfigureAwait(false)).Where(c => run.Cards.ContainsKey(c.RealPath))
            .OrderBy(c => c.RealPath, StringComparer.Ordinal).ToList();
        var live = (await (from cf in db.CardFacts
                           where !cf.IsRemoved
                           join f in db.Facts on cf.FactId equals f.Id
                           orderby cf.CardId, cf.Ordinal
                           select new { cf.CardId, f }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(x => x.CardId).ToDictionary(g => g.Key,
                g => (IReadOnlyList<Fact>)[.. g.Select(x => x.f).DistinctBy(f => f.Id)]);
        var gone = await db.Cards.Where(c => !db.CardVisibilities.Any(v => v.CardId == c.Id && !v.IsRemoved))
            .ToListAsync(ct).ConfigureAwait(false);
        return new GraphInput(links, [.. cards.Select(c => (c, live.GetValueOrDefault(c.Id) ?? []))], gone);
    }

    private async Task WriteGraphAsync(GraphInput input, Scan scan, Run run, ChangeContext ctx, CancellationToken ct)
    {
        // the cards whose nodes and holds are not written yet for their current content (or that changed in this run)
        var pending = new List<(Card Card, IReadOnlyList<Fact> Facts)>();
        foreach (var (card, facts) in input.Cards)
            if (run.Changed.Contains(card.RealPath) ||
                (await graph.NodeAsync(CardNode(card.RealPath), ct).ConfigureAwait(false))?.Fingerprint !=
                card.ContentHash)
                pending.Add((card, facts));
        var drafts = pending.SelectMany(p => p.Facts
            .Select(f => (f.OrgId, Draft: new NodeDraft(FactNode(f), Label(f.Text))))
            .Prepend((p.Card.OrgId, Draft: new NodeDraft(CardNode(p.Card.RealPath), p.Card.Slug))));
        foreach (var org in drafts.GroupBy(d => d.OrgId).OrderBy(g => g.Key))
            await graph.UpsertNodesAsync(org.Key, [.. org.Select(d => d.Draft).DistinctBy(d => d.Ref)], ctx, ct)
                .ConfigureAwait(false);
        foreach (var (card, facts) in pending)
            await graph.ReplaceEdgesAsync(card.OrgId, HoldsOrigin, CardNode(card.RealPath).Key,
                    [.. facts.Select(f => new EdgeDraft(CardNode(card.RealPath), EdgeKinds.Holds, FactNode(f)))], ctx,
                    ct)
                .ConfigureAwait(false);
        // this marks a card's nodes and holds as written; before the citations, so a fact citing the card sees its new hash
        foreach (var (card, _) in pending)
            await graph.SetFingerprintAsync(CardNode(card.RealPath), card.ContentHash, ctx, ct).ConfigureAwait(false);

        // a gone card keeps its node, without edges or a fingerprint; the fingerprint is cleared last, marking this step done
        foreach (var card in input.Gone)
        {
            var node = CardNode(card.RealPath);
            if ((await graph.NodeAsync(node, ct).ConfigureAwait(false))?.Fingerprint is null)
                continue;
            foreach (var origin in _citations.Select(p => FactOriginPrefix + p.Name).Prepend(LinksOrigin)
                         .Prepend(HoldsOrigin))
                await graph.ReplaceEdgesAsync(card.OrgId, origin, node.Key, [], ctx, ct).ConfigureAwait(false);
            await graph.SetFingerprintAsync(node, null, ctx, ct).ConfigureAwait(false);
        }

        // links and citations of every card read in this run: recomputed every run, unchanged ones write nothing
        var bySlug = input.Links.Resolved.GroupBy(l => l.Card, PathComparer)
            .ToDictionary(g => g.Key,
                g => g.GroupBy(l => l.Slug, StringComparer.Ordinal)
                    .ToDictionary(s => s.Key, s => s.First().To, StringComparer.Ordinal), PathComparer);
        // each card's slots, its links first; all of them built before the first write (the reads see the graph as the pass found it)
        var slots = input.Cards.Select(_ => new List<EdgeSlot>()).ToList();
        foreach (var (i, (card, _)) in input.Cards.Index())
        {
            var node = CardNode(card.RealPath);
            var mine = input.Links.Resolved.Where(l => PathComparer.Equals(l.Card, card.RealPath)).ToList();
            slots[i].Add(new EdgeSlot(card.OrgId, LinksOrigin, node.Key,
                [.. mine.Select(l => new EdgeDraft(node, EdgeKinds.LinksTo, Target(l.Slug, l.To), Line: l.Line))],
                [.. mine.Where(l => !l.To.IsResolved).Select(l => Unresolved(l.Slug))]));
        }

        foreach (var (i, (card, facts)) in input.Cards.Index())
        {
            var links = bySlug.GetValueOrDefault(card.RealPath) ?? [];
            foreach (var parser in _citations)
            {
                var (edges, nodes) = (new List<EdgeDraft>(), new List<NodeDraft>());
                foreach (var fact in facts)
                {
                    var source = FactNode(fact);
                    foreach (var text in new[] { fact.Text, fact.Why, fact.HowToApply }.OfType<string>())
                    {
                        var found = ParseOrReport(parser, new ParseInput(card.RealPath, text, fact.OrgId,
                            scan.ProjectKeys, scan.RepoOf.GetValueOrDefault(card.RealPath), source), run);
                        if (parser is CardLinkParser)
                        {
                            // a [[slug]] in a fact cites the card the card's own link resolves to; an unresolved one, the card-ref
                            foreach (var edge in found.Edges)
                            {
                                var to = links.GetValueOrDefault(edge.To.Key) ?? new LinkResolution(null, []);
                                // a gone card stays the target, its node now without a fingerprint, so the freshness pass marks the fact;
                                // a card-ref would drop the edge unseen
                                var vanished = to.IsResolved
                                    ? []
                                    : input.Gone
                                        .Where(g => string.Equals(g.Slug, edge.To.Key, StringComparison.Ordinal))
                                        .Select(g => CardNode(g.RealPath)).ToList();
                                // gone cards are kept, so a slug may have several: take the one this fact cites now
                                if (vanished.Count > 1)
                                    vanished =
                                    [
                                        .. (await graph.EdgesToAsync(vanished, EdgeKinds.Cites, ct)
                                            .ConfigureAwait(false))
                                        .Where(e => e.From.Ref == source).Select(e => e.To.Ref).Distinct()
                                    ];
                                if (vanished.Count == 1)
                                {
                                    edges.Add(edge with { Kind = EdgeKinds.Cites, To = vanished[0] });
                                    continue;
                                }

                                edges.Add(edge with { Kind = EdgeKinds.Cites, To = Target(edge.To.Key, to) });
                                if (!to.IsResolved)
                                    nodes.Add(Unresolved(edge.To.Key));
                            }

                            continue;
                        }

                        edges.AddRange(found.Edges.Select(x => x with { Kind = EdgeKinds.Cites }));
                        nodes.AddRange(found.Nodes);
                    }
                }

                slots[i].Add(new EdgeSlot(card.OrgId, FactOriginPrefix + parser.Name, CardNode(card.RealPath).Key,
                    edges, nodes));
            }
        }

        // a transaction per batch of cards: one per slot commits too often, one per pass holds the writer for the whole import.
        // A failed batch rolls back alone; the next run rewrites every card it reads
        foreach (var batch in slots.Chunk(BatchCards))
            await graph.ReplaceEdgesManyAsync([.. batch.Select(s => s[0]), .. batch.SelectMany(s => s.Skip(1))], ctx,
                ct).ConfigureAwait(false);
    }

    private sealed record GraphInput(
        Links Links,
        IReadOnlyList<(Card Card, IReadOnlyList<Fact> Facts)> Cards,
        IReadOnlyList<Card> Gone);
}