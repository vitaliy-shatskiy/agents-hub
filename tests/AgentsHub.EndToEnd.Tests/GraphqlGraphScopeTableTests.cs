using System.Buffers.Text;
using System.Text;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Core.Graphql;
using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Memory.Freshness;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlGraphScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The Graph reads under the memory scope: each shows only what the scope allows and answers for a hidden item as for
///     a missing one. One seeded hub, imported by the hub's own importer.
/// </summary>
public sealed class GraphqlGraphScopeTableTests(SharedWorld world) : IClassFixture<SharedWorld>
{
    private const string Nothing = "{\"nodes\":[],\"capped\":false}";

    [Fact]
    public async Task EveryGraphRead_FourScopes_OnlyWhatTheScopeSees_HiddenAsMissing()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        await Task.WhenAll(Table.Select(v => CheckViewAsync(s, v))); // the scopes only read the one world
    }

    /// <summary>One scope of the table: each read over what it sees and what it hides.</summary>
    private static async Task CheckViewAsync(Seeded s, View v)
    {
        var seen = v.Cards.Select(s.Card).Concat(v.Facts.Select(s.Fact)).Concat(v.Ghosts.Select(Ghost)).ToList();
        var hidden = AllCards.Select(s.Card).Concat(AllFacts.Select(s.Fact)).Concat(AllGhosts.Select(Ghost))
            .Except(seen, StringComparer.Ordinal).ToList();
        var words = Words(s, v);
        await SeenNodesAsync(s, v, words, seen, hidden);
        await HiddenNodesAsync(s, v, hidden);
        await SearchesAsync(s, v);
        await WalksAsync(s, v, words, seen, hidden);
    }

    private static async Task SeenNodesAsync(Seeded s, View v, List<string> words, List<string> seen, List<string> hidden)
    {
        // each seen item by its own ref, and with its edges: nothing of a hidden one beside it, counts over what is listed
        foreach (var r in seen.Append(v.Anchor))
        {
            var body = await ScopedNodeAsync(s, v, r);
            NoErrors(body);
            var node = body!["data"]!["graphNode"];
            Assert.True(node is not null, $"{v.Name}: graphNode({r}) is null");
            Assert.Equal(r, node["ref"]!.GetValue<string>());
            Clean(v, words, body, $"graphNode({r})");
            var edges = node["edges"]!;
            var others = edges["edges"]!.AsArray().Select(e => e!["node"]!["other"]!["ref"]!.GetValue<string>())
                .ToList();
            Assert.Empty(others.Intersect(hidden, StringComparer.Ordinal));
            Assert.Equal(others.Count, edges["total"]!.GetValue<int>());
            Assert.Equal(others.Count, edges["byKind"]!.AsArray().Sum(k => k!["count"]!.GetValue<int>()));
        }
    }

    // each hidden item: every read that takes a node answers as for a node that does not exist
    private static async Task HiddenNodesAsync(Seeded s, View v, List<string> hidden)
    {
        foreach (var r in hidden)
        {
            var none = Missing(s, r);
            Assert.Equal(Shape(await ScopedNodeAsync(s, v, none), none), Shape(await ScopedNodeAsync(s, v, r), r));
            Assert.Equal("{\"data\":{\"graphNode\":null}}", (await ScopedNodeAsync(s, v, r))!.ToJsonString());
            var walked = await ScopedWalkAsync(s, v, r);
            Assert.Equal("NOT_FOUND", walked?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
            Assert.Equal(Shape(await ScopedWalkAsync(s, v, none), none), Shape(walked, r));
            Assert.Equal(Shape(await ScopedWalkAsync(s, v, none, 1, s.At), none), Shape(await ScopedWalkAsync(s, v, r, 1, s.At), r));
            Assert.Equal(Shape(await ScopedPathsAsync(s, v, v.Anchor, none), none), Shape(await ScopedPathsAsync(s, v, v.Anchor, r), r));
            Assert.Equal(Shape(await ScopedPathsAsync(s, v, none, v.Anchor), none), Shape(await ScopedPathsAsync(s, v, r, v.Anchor), r));
        }
    }

    // the search: by slug, by file name, by a fact's label, by an unresolved link's slug
    private static async Task SearchesAsync(Seeded s, View v)
    {
        foreach (var slug in AllCards)
            foreach (var text in new[] { slug, s.Cards[slug].File })
                Found(v, text, await ScopedSearchAsync(s, v, text), v.Cards.Contains(slug), s.Card(slug));
        foreach (var text in AllFacts)
            Found(v, text, await ScopedSearchAsync(s, v, text), v.Facts.Contains(text), s.Fact(text));
        foreach (var ghost in AllGhosts)
            Found(v, ghost, await ScopedSearchAsync(s, v, ghost), v.Ghosts.Contains(ghost), Ghost(ghost));
    }

    /// <summary>A search the scope sees lists <paramref name="r" />; one it does not see finds nothing at all.</summary>
    private static void Found(View v, string text, JsonNode found, bool shown, string r)
    {
        if (shown)
            Assert.Contains(r, Refs(found["nodes"]), StringComparer.Ordinal);
        else
            Assert.True(string.Equals(found.ToJsonString(), Nothing, StringComparison.Ordinal),
                $"{v.Name}: graphSearch({text}) {found.ToJsonString()}");
    }

    private static async Task WalksAsync(Seeded s, View v, List<string> words, List<string> seen, List<string> hidden)
    {
        // the walk from the node everything hangs from, now and as of the seeding: every seen item, no hidden one, nothing reached
        // through a hidden card, no flag or total set by one
        var now = await ScopedWalkAsync(s, v, v.Anchor, 3);
        var then = await ScopedWalkAsync(s, v, v.Anchor, 3, s.At);
        NoErrors(now);
        NoErrors(then);
        foreach (var (body, read) in new[] { (now, "graphWalk"), (then, "graphWalk asOf") })
        {
            var walk = body!["data"]!["graphWalk"]!;
            var nodes = Refs(walk["nodes"]);
            Clean(v, words, body, read);
            Assert.Empty(nodes.Intersect(hidden, StringComparer.Ordinal));
            Assert.Empty(seen.Except(nodes, StringComparer.Ordinal));
            foreach (var (slug, doc) in new[]
                     {
                         ("wk-plan", "doc:past-work"), ("p2-plan", "doc:past-second"),
                         ("private-plan", "doc:past-diary")
                     })
                Assert.True(v.Cards.Contains(slug) == nodes.Contains(doc),
                    $"{v.Name}: {read} {(nodes.Contains(doc) ? "reaches" : "misses")} {doc}");
            Assert.False(walk["nodesCapped"]!.GetValue<bool>());
            Assert.False(walk["edgesCapped"]!.GetValue<bool>());
            Assert.Equal(walk["edges"]!.AsArray().Count, walk["edgesTotal"]!.GetValue<int>());
        }

        // Impact mode: what depends on the anchor, under the same scope
        var impact = await s.Hub.QueryAsync(ImpactQuery, new { f = v.Anchor, s = v.Scope });
        NoErrors(impact);
        var depends = impact!["data"]!["graphWalk"]!;
        Clean(v, words, impact, "graphWalk IMPACT");
        Assert.Empty(Refs(depends["nodes"]).Intersect(hidden, StringComparer.Ordinal));
        Assert.Equal(v.Facts.Contains(L) && string.Equals(v.Anchor, "task:WK-1", StringComparison.Ordinal), Refs(depends["nodes"]).Contains(s.Fact(L)));
        Assert.Equal((false, false, depends["edges"]!.AsArray().Count), (depends["nodesCapped"]!.GetValue<bool>(),
            depends["edgesCapped"]!.GetValue<bool>(),
            depends["edgesTotal"]!.GetValue<int>()));
        Assert.Equal(Refs(now!["data"]!["graphWalk"]!["nodes"]).Order(StringComparer.Ordinal),
            Refs(then!["data"]!["graphWalk"]!["nodes"]).Order(StringComparer.Ordinal));
        var asOf = then["data"]!["graphWalk"]!["asOf"]!;
        Assert.Equal((0, 0, 0, 0, false), (asOf["addedNodes"]!.GetValue<int>(),
            asOf["removedNodes"]!.GetValue<int>(), asOf["addedEdges"]!.GetValue<int>(),
            asOf["removedEdges"]!.GetValue<int>(), asOf["atLeast"]!.GetValue<bool>()));
    }

    private static Task<JsonNode?> ScopedNodeAsync(Seeded s, View v, string r)
    {
        return s.Hub.QueryAsync(NodeQuery, new { r, s = v.Scope });
    }

    private static Task<JsonNode?> ScopedWalkAsync(Seeded s, View v, string f, int d = 1, DateTimeOffset? at = null)
    {
        return s.Hub.QueryAsync(GraphWalkQuery, new { f, d, s = v.Scope, at });
    }

    private static Task<JsonNode?> ScopedPathsAsync(Seeded s, View v, string a, string b)
    {
        return s.Hub.QueryAsync(PathsQuery, new { a, b, s = v.Scope });
    }

    private static async Task<JsonNode> ScopedSearchAsync(Seeded s, View v, string t)
    {
        var body = await s.Hub.QueryAsync(SearchQuery, new { t, s = v.Scope });
        NoErrors(body);
        return body!["data"]!["graphSearch"]!;
    }

    [Fact]
    public async Task StaleReason_SourcePath_AndPaths_OfAHiddenCard_RedactedOrNotFollowed()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        var k2 = CardFingerprinter.NodeKey(s.Cards["p2-plan"].Path);

        async Task<JsonNode> NodeAsync(object scope)
        {
            var body = await h.QueryAsync(NodeQuery, new { r = s.Fact(L), s = scope });
            NoErrors(body);
            return body!["data"]!["graphNode"]!;
        }

        static List<string?> Sources(JsonNode node)
        {
            return
            [
                .. node["edges"]!["edges"]!.AsArray()
                    .Select(e => e!["node"]!["edge"]!["sourcePath"]?.GetValue<string>())
            ];
        }

        var (wk, p2, acme) = (await NodeAsync(new { project = "WK" }), await NodeAsync(new { project = P2 }),
            await NodeAsync(new { org = "Acme" }));

        Assert.Equal((true, "(outside this scope) changed"),
            (wk["fact"]!["stale"]!.GetValue<bool>(), wk["fact"]!["staleReason"]!.GetValue<string>()));
        Assert.Equal($"{k2} changed", p2["fact"]!["staleReason"]!.GetValue<string>());
        Assert.Equal($"{k2} changed", acme["fact"]!["staleReason"]!.GetValue<string>());

        // L cites WK-1 once per card that holds it: each view names only the card it sees as the edge's source
        static bool Names(JsonNode node, string file)
        {
            return Sources(node).Any(p => p is not null && p.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase));
        }

        Assert.Equal((true, false), (Names(wk, "wk-notes.md"), Names(wk, "p2-notes.md")));
        Assert.Equal((false, true), (Names(p2, "wk-notes.md"), Names(p2, "p2-notes.md")));
        Assert.Equal((true, true), (Names(acme, "wk-notes.md"), Names(acme, "p2-notes.md")));
        // a source that is no card stays (the seeded edges' own file)
        var anchor = await h.QueryAsync(NodeQuery, new { r = "task:WK-1", s = new { project = "WK" } });
        NoErrors(anchor);
        Assert.Contains("C:/seed/acme.md", Sources(anchor!["data"]!["graphNode"]!), StringComparer.Ordinal);

        // L and the document behind P2's card: one path through the card where it is seen, none where it is hidden
        async Task<(int Paths, string Json)> PathsAsync(object scope)
        {
            var body = await h.QueryAsync(PathsQuery, new { a = s.Fact(L), b = "doc:past-second", s = scope });
            NoErrors(body);
            return (body!["data"]!["graphPaths"]!["paths"]!.AsArray().Count, body.ToJsonString());
        }

        var (inWk, inP2) = (await PathsAsync(new { project = "WK" }), await PathsAsync(new { project = P2 }));
        Assert.Equal((0, 1), (inWk.Paths, inP2.Paths));
        Assert.DoesNotContain("p2-notes.md", inWk.Json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("p2-plan", inWk.Json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("p2-plan", inP2.Json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CitationOfAFactTwoCardsHold_OnceForTheScope_NoTraceOfTheHiddenHolder()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        const string Task1 = "task:WK-1";

        async Task<(int Total, string ByKind, int Cites, int NoSource)> EdgesAsync(object scope)
        {
            var body = await h.QueryAsync(NodeQuery, new { r = s.Fact(L), s = scope });
            NoErrors(body);
            var edges = body!["data"]!["graphNode"]!["edges"]!;
            var cites = edges["edges"]!.AsArray().Where(e => string.Equals(e!["node"]!["edge"]!["kind"]!.GetValue<string>(), "cites", StringComparison.Ordinal)
                                                             && string.Equals(e["node"]!["other"]!["ref"]!.GetValue<string>(),
                                                             Task1, StringComparison.Ordinal)).ToList();
            return (edges["total"]!.GetValue<int>(), edges["byKind"]!.ToJsonString(), cites.Count,
                cites.Count(e => e!["node"]!["edge"]!["sourcePath"] is null));
        }

        async Task<(List<string> Cites, int Edges, int Total, string AsOf)> WalkAsync(object scope, DateTimeOffset? at)
        {
            var body = await h.QueryAsync(GraphWalkQuery, new { f = s.Fact(L), d = 1, s = scope, at });
            NoErrors(body);
            var walk = body!["data"]!["graphWalk"]!;
            var cites = walk["edges"]!.AsArray().Where(e =>
                    string.Equals(e!["from"]!.GetValue<string>(), s.Fact(L), StringComparison.Ordinal) && string.Equals(e["to"]!.GetValue<string>(), Task1, StringComparison.Ordinal))
                .Select(e => e!["id"]!.GetValue<string>()).ToList();
            return (cites, walk["edges"]!.AsArray().Count, walk["edgesTotal"]!.GetValue<int>(),
                walk["asOf"]?.ToJsonString() ?? "");
        }

        const string One = "[{\"kind\":\"cites\",\"count\":1},{\"kind\":\"holds\",\"count\":1}]";
        Assert.Equal((2, One, 1, 0), await EdgesAsync(new { project = "WK" }));
        Assert.Equal((2, One, 1, 0), await EdgesAsync(new { project = P2 }));
        Assert.Equal((4, "[{\"kind\":\"cites\",\"count\":2},{\"kind\":\"holds\",\"count\":2}]", 2, 0),
            await EdgesAsync(new { org = "Acme" }));
        // the walk, now and as of the seeding: one citation each, each project its own card's, the total over what is listed
        const string Same =
            "{\"addedNodes\":0,\"removedNodes\":0,\"addedEdges\":0,\"removedEdges\":0,\"atLeast\":false}";
        var (wk, p2, wkThen) = (await WalkAsync(new { project = "WK" }, null),
            await WalkAsync(new { project = P2 }, null), await WalkAsync(new { project = "WK" }, s.At));
        Assert.Equal((1, 1, 1), (wk.Cites.Count, p2.Cites.Count, wkThen.Cites.Count));
        Assert.NotEqual(wk.Cites[0], p2.Cites[0], StringComparer.Ordinal);
        Assert.Equal(wk.Cites, wkThen.Cites);
        Assert.Equal((wk.Edges, p2.Edges, wkThen.Edges, Same), (wk.Total, p2.Total, wkThen.Total, wkThen.AsOf));
        // the module asked without a view, as the pipe's services ask it, reads every edge; a view leaves out its sources' only
        var graph = h.Services.GetRequiredService<IGraphService>();
        var fact = new NodeRef("fact", s.Facts[L].DisplayId);
        long[] acme = [await OrgAsync(h, MemoryHub.WorkOrg)];
        var whole = await graph.NodeEdgesAsync(fact, acme, null, 100, Ct);
        var view = await graph.WithoutSources([CardFingerprinter.NodeKey(s.Cards["p2-plan"].Path)])
            .NodeEdgesAsync(fact, acme, null, 100, Ct);
        Assert.Equal((4, 2), (whole.Total, whole.ByKind["cites"]));
        // P2's card is the source of its holds edge and of its citation
        Assert.Equal((2, 1, 1), (view.Total, view.ByKind["cites"], view.ByKind["holds"]));
    }

    // a page spent on a hidden item would move the total
    [Fact]
    public async Task NodeEdges_PagedOneByOne_OnlyTheScopesEdges_TotalOnEveryPage()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        var scope = new { project = "WK" };
        const string Page =
            "query($r: String!, $s: GraphScopeInput, $a: String) { graphNode(ref: $r, scope: $s) { edges(first: 1, after: $a) "
            + "{ total edges { node { edge { sourcePath } other { ref } } } pageInfo { hasNextPage endCursor } } } }";

        var paged = new List<string>();
        string? after = null;
        for (var more = true; more;)
        {
            var body = await h.QueryAsync(Page, new { r = "task:WK-1", s = scope, a = after });
            NoErrors(body);
            var edges = body!["data"]!["graphNode"]!["edges"]!;
            Assert.Equal(4, edges["total"]!.GetValue<int>());
            var edge = Assert.Single(edges["edges"]!.AsArray())!["node"]!;
            Assert.NotNull(edge["edge"]!["sourcePath"]);
            paged.Add(edge["other"]!["ref"]!.GetValue<string>());
            (more, after) = (edges["pageInfo"]!["hasNextPage"]!.GetValue<bool>(),
                edges["pageInfo"]!["endCursor"]?.GetValue<string>());
        }

        Assert.Equal(
            new[] { s.Card("wk-plan"), s.Card("org-wide"), s.Card("owner-prefs"), s.Fact(L) }.Order(StringComparer
                .Ordinal), paged.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void MemoryView_OffOnlyWhenTheHubSaysMemoryIsOff()
    {
        var memory = HidingMemory.Hiding(0);

        Assert.True(SiteScopes.Applies(memory, null));
        Assert.True(SiteScopes.Applies(memory, new HubFeatures(true, true, false, false)));
        Assert.False(SiteScopes.Applies(memory, new HubFeatures(false, true, false, false)));
        Assert.False(SiteScopes.Applies(null, new HubFeatures(true, true, false, false)));
    }

    // the scope loads cards and card paths in one read: the same answer as the per-card reads
    [Fact]
    public async Task SiteCardSet_SameCardsAsSiteCards_EveryCardsPath_UnknownProjectRefused()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        var memory = h.Services.GetRequiredService<IMemoryService>();
        var ubt = h.Services.GetRequiredService<IUbtService>();
        var (orgs, projects) = (await ubt.OrgsAsync(Ct), await ubt.ProjectsAsync(Ct));
        OrgScope[] scopes =
        [
            OrgScope.PersonalOnly, OrgScope.Project(projects.Single(p => string.Equals(p.Key, "WK", StringComparison.Ordinal)).Id),
            OrgScope.Project(projects.Single(p => string.Equals(p.Key, P2, StringComparison.Ordinal)).Id),
            OrgScope.Organisation(orgs.Single(o => string.Equals(o.Name, MemoryHub.WorkOrg, StringComparison.Ordinal)).Id)
        ];

        foreach (var scope in scopes)
        {
            var set = await memory.SiteCardSetAsync(scope, orgs, projects, Ct);
            Assert.NotEmpty(set.Seen);
            Assert.Equal(await memory.SiteCardsAsync(null, scope, Ct), set.Seen);
            Assert.Equal(AllCards.Select(slug => s.Cards[slug].Path).Order(StringComparer.Ordinal),
                set.Paths.Select(k => k.RealPath).Order(StringComparer.Ordinal));
        }

        await Assert.ThrowsAsync<NotFoundException>(() =>
            memory.SiteCardSetAsync(OrgScope.Project(long.MaxValue), orgs, projects, Ct));
    }

    [Fact]
    public async Task TaskNeighbours_HiddenCards_NotListed()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        var wk = Table.Single(v => string.Equals(v.Name, "WK", StringComparison.Ordinal));

        var body = await h.QueryAsync("{ task(displayId: \"WK-1\") { neighbours { kind key label edge outgoing } } }");

        NoErrors(body);
        var listed = body!["data"]!["task"]!["neighbours"]!.AsArray()
            .Select(n => n!["kind"]!.GetValue<string>() + ":" + n["key"]!.GetValue<string>()).ToList();
        Assert.Equal(
            new[] { s.Card("wk-plan"), s.Card("org-wide"), s.Card("owner-prefs"), s.Fact(L) }.Order(StringComparer
                .Ordinal), listed.Order(StringComparer.Ordinal));
        Clean(wk, Words(s, wk), body, "neighbours");
    }

    [Fact]
    public async Task RelayRefetch_HiddenCard_Null()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        const string Refetch = "query($id: ID!) { node(id: $id) { ... on GraphNode { ref label } } }";
        var seen = await h.QueryAsync(NodeQuery, new { r = s.Card("wk-plan"), s = new { project = "WK" } });
        NoErrors(seen);
        // the id of (scope WK, wk-plan's node), re-made for P2's card in the same scope
        var outer = Encoding.UTF8.GetString(
            Convert.FromBase64String(seen!["data"]!["graphNode"]!["id"]!.GetValue<string>()));
        var colon = outer.IndexOf(':', StringComparison.Ordinal);
        var inner = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(outer.AsSpan(colon + 1)));
        Assert.EndsWith(s.Card("wk-plan"), inner, StringComparison.Ordinal);

        string Id(string node)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(
                outer[..(colon + 1)] +
                Base64Url.EncodeToString(Encoding.UTF8.GetBytes(inner[..^s.Card("wk-plan").Length] + node))));
        }

        var own = await h.QueryAsync(Refetch, new { id = Id(s.Card("wk-plan")) });
        var other = await h.QueryAsync(Refetch, new { id = Id(s.Card("p2-plan")) });

        NoErrors(own);
        Assert.Equal(s.Card("wk-plan"), own!["data"]!["node"]!["ref"]!.GetValue<string>());
        Assert.Equal("{\"data\":{\"node\":null}}", other!.ToJsonString());
    }
}
