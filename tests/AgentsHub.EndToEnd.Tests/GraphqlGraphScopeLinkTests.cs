using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlGraphScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Unresolved links and edges of hidden cards are resolved and walked only among the cards the scope sees.</summary>
public sealed class GraphqlGraphScopeLinkTests
{
    // [[slug]] of a card the writer's project does not see stays unresolved: otherwise it tells that such a card exists
    [Fact]
    public async Task FactWrittenFromAProject_LinkResolvedOnlyAmongTheCardsItSees()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var wk = (await h.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(p => p.Key == "WK");
        var fact = await h.Services.GetRequiredService<MemoryActions>().AddFactAsync(new NewFact(wk.OrgId, wk.Id,
            FactType.Project,
            "The cutover follows [[p2-plan]] and [[org-wide]] and [[free-slug]]."), wk, ChangeContext.Owner, Ct);
        var scope = new { project = "WK" };

        var body = await h.QueryAsync(NodeQuery, new { r = "fact:" + fact.DisplayId, s = scope });
        NoErrors(body);
        var cited = body!["data"]!["graphNode"]!["edges"]!["edges"]!.AsArray()
            .Where(e => e!["node"]!["edge"]!["kind"]!.GetValue<string>() == "cites")
            .Select(e => e!["node"]!["other"]!["ref"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToList();
        var (hidden, free) = (await h.QueryAsync(NodeQuery, new { r = Ghost("p2-plan"), s = scope }),
            await h.QueryAsync(NodeQuery, new { r = Ghost("free-slug"), s = scope }));

        // the hidden card's slug is an unresolved link, as the free one; the card WK sees is cited as a card
        Assert.Equal(new[] { Ghost("free-slug"), Ghost("p2-plan"), s.Card("org-wide") }.Order(StringComparer.Ordinal),
            cited);
        Assert.Equal((Ghost("p2-plan"), Ghost("free-slug")),
            (hidden?["data"]?["graphNode"]?["ref"]?.GetValue<string>(),
                free?["data"]?["graphNode"]?["ref"]?.GetValue<string>()));
    }

    // an organisation fact resolves [[slug]] only among cards every reader sees, not among the writer's own
    [Fact]
    public async Task OrgLevelFact_LinkResolvedOnlyAmongTheCardsEveryReaderSees()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var wk = (await h.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(p => p.Key == "WK");
        var fact = await h.Services.GetRequiredService<MemoryActions>().AddFactAsync(new NewFact(wk.OrgId, null,
            FactType.Project,
            "The cutover follows [[wk-plan]] and [[org-wide]] and [[free-slug]]."), wk, ChangeContext.Owner, Ct);
        var scope = new { project = P2 };

        var body = await h.QueryAsync(NodeQuery, new { r = "fact:" + fact.DisplayId, s = scope });
        NoErrors(body);
        var cited = body!["data"]!["graphNode"]!["edges"]!["edges"]!.AsArray()
            .Where(e => e!["node"]!["edge"]!["kind"]!.GetValue<string>() == "cites")
            .Select(e => e!["node"]!["other"]!["ref"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToList();
        var (hidden, free) = (await h.QueryAsync(NodeQuery, new { r = Ghost("wk-plan"), s = scope }),
            await h.QueryAsync(NodeQuery, new { r = Ghost("free-slug"), s = scope }));

        // WK's card is no card of P2: its slug is an unresolved link, as the free one; the organisation's card, which every reader sees, is cited
        Assert.Equal(new[] { Ghost("free-slug"), Ghost("wk-plan"), s.Card("org-wide") }.Order(StringComparer.Ordinal),
            cited);
        Assert.Equal((Ghost("wk-plan"), Ghost("free-slug")),
            (hidden?["data"]?["graphNode"]?["ref"]?.GetValue<string>(),
                free?["data"]?["graphNode"]?["ref"]?.GetValue<string>()));
    }

    // an unresolved link named only by a citation from an unseen card stays hidden
    [Fact]
    public async Task UnresolvedLink_NamedOnlyThroughAHiddenCardsSlot_Hidden()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var ghost = new NodeRef("card-ref", "slot-ghost");
        await h.Services.GetRequiredService<IGraphService>().ReplaceEdgesAsync(await OrgAsync(h, MemoryHub.WorkOrg),
            "parser:seed",
            CardFingerprinter.NodeKey(s.Cards["p2-plan"].Path),
            [new EdgeDraft(new NodeRef("fact", s.Facts[L].DisplayId), "cites", ghost)], ChangeContext.Owner, Ct,
            [new NodeDraft(ghost, "slot-ghost", true)]);

        var (wk, p2) = (await h.QueryAsync(NodeQuery, new { r = ghost.ToString(), s = new { project = "WK" } }),
            await h.QueryAsync(NodeQuery, new { r = ghost.ToString(), s = new { project = P2 } }));

        Assert.Equal("{\"data\":{\"graphNode\":null}}", wk!.ToJsonString());
        NoErrors(p2);
        Assert.Equal(ghost.ToString(), p2!["data"]!["graphNode"]!["ref"]!.GetValue<string>());
    }

    // an edge parsed from an unseen card joins nothing, in any letter case of its source, now or in the past
    [Fact]
    public async Task EdgeOfAHiddenCard_BetweenTwoSeenNodes_NotWalked_NoPath_NoInstant()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var graph = h.Services.GetRequiredService<IGraphService>();
        var acme = await OrgAsync(h, MemoryHub.WorkOrg);
        var (fact, via) = (new NodeRef("fact", s.Facts[L].DisplayId), new NodeRef("doc", "via"));

        static NodeRef T(int n)
        {
            return new NodeRef("task", $"WK-{n}");
        }

        var p2Key = CardFingerprinter.NodeKey(s.Cards["p2-plan"].Path);
        Assert.NotEqual(p2Key, p2Key.ToUpperInvariant());
        // first the nodes and a route the scope sees: L - doc:via - WK-3
        await graph.UpsertNodesAsync(acme, [.. new[] { 2, 3, 4 }.Select(n => new NodeDraft(T(n), $"WK-{n}"))],
            ChangeContext.Owner, Ct);
        await graph.ReplaceEdgesAsync(acme, "parser:seed", "C:/seed/via.md",
            [new EdgeDraft(fact, "names", via), new EdgeDraft(via, "names", T(3))], ChangeContext.Owner, Ct);
        var before = h.Hub.Time.GetUtcNow().AddSeconds(1);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        // then edges parsed from P2's card: L's only tie to WK-2, a direct one to WK-3, one more to WK-1, and - under a source spelled in
        // another case - its only tie to WK-4
        await graph.ReplaceEdgesAsync(acme, "parser:seed", p2Key, [
            new EdgeDraft(fact, "cites", T(2)), new EdgeDraft(fact, "cites", T(3)),
            new EdgeDraft(fact, "references", T(1))
        ], ChangeContext.Owner, Ct);
        await graph.ReplaceEdgesAsync(acme, "parser:seed-case", p2Key.ToUpperInvariant(),
            [new EdgeDraft(fact, "cites", T(4))], ChangeContext.Owner, Ct);
        var after = h.Hub.Time.GetUtcNow().AddSeconds(1);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        const string AsOfQuery =
            "query($f: String!, $s: GraphScopeInput, $at: DateTime) { graphWalk(focus: $f, mode: NEIGHBOURHOOD, depth: 1, scope: $s, asOf: $at) "
            + "{ nodes { ref } edgesTotal asOf { addedNodes addedEdges after } } }";

        async Task<(string Tasks, int Edges, int AddedNodes, int AddedEdges, int After)> WalkAsync(object scope,
            DateTimeOffset? at)
        {
            var body = await h.QueryAsync(AsOfQuery, new { f = fact.ToString(), s = scope, at });
            NoErrors(body);
            var walk = body!["data"]!["graphWalk"]!;
            var tasks = string.Join(' ',
                Refs(walk["nodes"]).Where(r => r.StartsWith("task:", StringComparison.Ordinal))
                    .Order(StringComparer.Ordinal));
            return (tasks, walk["edgesTotal"]!.GetValue<int>(), walk["asOf"]?["addedNodes"]?.GetValue<int>() ?? 0,
                walk["asOf"]?["addedEdges"]?.GetValue<int>() ?? 0,
                walk["asOf"]?["after"]?.AsArray().Count ?? 0);
        }

        async Task<(int Paths, int Steps, int Others)> PathsAsync(object scope, int to)
        {
            var body = await h.QueryAsync(PathsQuery, new { a = fact.ToString(), b = T(to).ToString(), s = scope });
            NoErrors(body);
            var paths = body!["data"]!["graphPaths"]!;
            return (paths["paths"]!.AsArray().Count,
                paths["paths"]!.AsArray().FirstOrDefault()?["edges"]!.AsArray().Count ?? 0,
                paths["others"]!.AsArray().Count);
        }

        object wk = new { project = "WK" }, p2 = new { project = P2 };

        // WK: the walk now and as of the later instant reaches WK-1 by its own card's citation only; nothing of the edges is counted
        var (now, then, earlier) = (await WalkAsync(wk, null), await WalkAsync(wk, after), await WalkAsync(wk, before));
        Assert.Equal(("task:WK-1", "task:WK-1", "task:WK-1"), (now.Tasks, then.Tasks, earlier.Tasks));
        Assert.Equal((now.Edges, 0, 0, 0), (then.Edges, then.AddedNodes, then.AddedEdges, then.After));
        // as of the earlier instant nothing was added since and no instant is shown: the edges' instant is none of the scope's
        Assert.Equal((0, 0, 0), (earlier.AddedNodes, earlier.AddedEdges, earlier.After));
        // no path over the hidden edge; the path the scope sees, without the hidden direct edge among its other edges
        Assert.Equal(((0, 0, 0), (1, 2, 0)), (await PathsAsync(wk, 2), await PathsAsync(wk, 3)));
        // positive control - P2 sees the card: its edges are walked, are paths and give the instant
        var (theirs, theirsEarlier) = (await WalkAsync(p2, null), await WalkAsync(p2, before));
        Assert.Equal("task:WK-1 task:WK-2 task:WK-3 task:WK-4", theirs.Tasks);
        Assert.Equal((3, 1), (theirsEarlier.AddedNodes, theirsEarlier.After));
        Assert.True(theirsEarlier.AddedEdges >= 4, $"added edges {theirsEarlier.AddedEdges}");
        Assert.Equal(((1, 1, 0), 2), (await PathsAsync(p2, 2), (await PathsAsync(p2, 3)).Paths));
    }
}
