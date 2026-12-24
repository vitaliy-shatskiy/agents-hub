using System.Diagnostics;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Shared by the GraphqlGraphScope test classes: the seeded hub and the four-scope table.</summary>
internal static class GraphqlGraphScopeKit
{
    internal const string P2 = "P2";

    internal const string L = "The deploy of WK-1 runs on Fridays.",
        G = "The P2 secret plan is green, see [[p2-ghost]].",
        W = "The WK rollout goes by region, see [[wk-ghost]].",
        O = "The org-wide rule holds.",
        U = "The owner likes short answers.",
        D = "The private plan stays home, see [[private-ghost]].";

    internal const string NodeQuery =
        "query($r: String!, $s: GraphScopeInput) { graphNode(ref: $r, scope: $s) { id ref key label fact { stale retired staleReason } "
        + "edges { total byKind { kind count } edges { node { outgoing edge { kind from to sourcePath } other { ref label } } } } } }";

    internal const string SearchQuery =
        "query($t: String!, $s: GraphScopeInput) { graphSearch(text: $t, scope: $s) { nodes { ref } capped } }";

    internal const string GraphWalkQuery =
        "query($f: String!, $d: Int!, $s: GraphScopeInput, $at: DateTime) { graphWalk(focus: $f, mode: NEIGHBOURHOOD, depth: $d, scope: $s, asOf: $at) "
        + "{ focus { ref } nodes { ref key label fact { stale retired staleReason } } edges { id from to kind sourcePath } nodesCapped edgesTotal edgesCapped "
        + "asOf { addedNodes removedNodes addedEdges removedEdges atLeast } } }";

    internal const string ImpactQuery =
        "query($f: String!, $s: GraphScopeInput) { graphWalk(focus: $f, mode: IMPACT, depth: 3, scope: $s) "
        + "{ nodes { ref key label fact { staleReason } } edges { from to kind sourcePath } nodesCapped edgesTotal edgesCapped } }";

    internal const string PathsQuery =
        "query($a: String!, $b: String!, $s: GraphScopeInput) { graphPaths(from: $a, to: $b, scope: $s) "
        + "{ from { ref } to { ref } paths { nodes { ref label } edges { from to sourcePath } } others { from to sourcePath } } }";

    internal const string AtlasQuery =
        "query($s: GraphScopeInput, $at: DateTime) { atlasView(view: DATA_MODEL, scope: $s, asOf: $at) { nodes { ref key } edges { from to sourcePath } } }";

    internal static readonly string[] AllCards = ["wk-plan", "p2-plan", "org-wide", "owner-prefs", "private-plan"];
    internal static readonly string[] AllFacts = [L, G, W, O, U, D];
    internal static readonly string[] AllGhosts = ["wk-ghost", "p2-ghost", "private-ghost"];

    internal static readonly View[] Table =
    [
        new("personal", null, "doc:desk", ["owner-prefs", "private-plan"], [U, D], ["private-ghost"]),
        // another project of P2's organisation, and a work view over the personal root: the user card only
        new("WK", new { project = "WK" }, "task:WK-1", ["wk-plan", "org-wide", "owner-prefs"], [L, W, O, U],
            ["wk-ghost"]),
        new("P2", new { project = P2 }, "task:WK-1", ["p2-plan", "org-wide", "owner-prefs"], [L, G, O, U],
            ["p2-ghost"]),
        new("Acme", new { org = "Acme" }, "task:WK-1", ["wk-plan", "p2-plan", "org-wide"], [L, G, W, O],
            ["wk-ghost", "p2-ghost"])
    ];

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static string Card(string slug, string type, string body)
    {
        return $"---\nname: {slug}\ndescription: The {slug} card\nmetadata:\n  type: {type}\n---\n\n{body}";
    }

    internal static string Ghost(string slug)
    {
        return "card-ref:" + slug;
    }

    internal static List<string> Refs(JsonNode? list)
    {
        return [.. list!.AsArray().Select(n => n!["ref"]!.GetValue<string>())];
    }

    internal static void NoErrors(JsonNode? body)
    {
        Assert.True(body?["errors"] is null, body?["errors"]?.ToJsonString());
    }

    internal static async Task<long> OrgAsync(MemoryHub h, string name)
    {
        return (await h.Services.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => o.Name == name).Id;
    }

    internal static async Task<Seeded> SeedAsync()
    {
        var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Projects = [new NewProject(MemoryHub.WorkOrg, DataClass.Work, P2, "Second project")],
            ExtraRoots = [new ExtraRoot("acme-org", MemoryHub.WorkOrg), new ExtraRoot("second", MemoryHub.WorkOrg, P2)],
            Cards = new Dictionary<string, IReadOnlyList<(string, string)>>
            {
                ["personal"] =
                [
                    ("owner.md", Card("owner-prefs", "user", U + "\n")),
                    ("diary.md", Card("private-plan", "project", $"- {D}\n"))
                ],
                ["acme-org"] = [("org-rule.md", Card("org-wide", "reference", O + "\n"))],
                ["second"] = [("p2-notes.md", Card("p2-plan", "project", $"- {L}\n- {G}\n"))]
            }
        });
        try
        {
            // L was cut from P2's card first; then WK's card takes the same line: one fact of two cards
            var roots = h.Services.GetRequiredService<MemoryConfig>().Roots;
            await File.WriteAllTextAsync(Path.Combine(h.Root("work"), "wk-notes.md"),
                Card("wk-plan", "project", $"- {L}\n- {W}\n"), Ct);
            await h.Services.GetRequiredService<IMemoryImporter>().ImportAsync(
                new MemoryImportOptions(roots, false) { Configured = roots },
                ChangeContext.Owner, Ct);
            await h.Services.GetRequiredService<IUbtService>()
                .CreateTaskAsync(new NewTask("WK", "Client rollout"), ChangeContext.Owner, Ct);

            var reader = h.Services.GetRequiredService<HubReader>();
            var paths = (await reader.ReadAsync<MemoryDbContext, List<(string Slug, string RealPath)>>(async (db, c) =>
                    (await db.Cards.Select(k => new { k.Slug, k.RealPath }).ToListAsync(c))
                    .Select(k => (k.Slug, k.RealPath)).ToList(), Ct))
                .ToDictionary(k => k.Slug, k => k.RealPath);
            var memory = h.Services.GetRequiredService<IMemoryService>();
            var facts = new Dictionary<string, FactView>(StringComparer.Ordinal);
            foreach (var id in await reader.ReadAsync<MemoryDbContext, List<long>>(
                         (db, c) => db.Facts.Select(f => f.Id).ToListAsync(c), Ct))
            {
                var fact = await memory.GetFactAsync(new FactRef(id), Ct);
                facts[fact.Text] = fact;
            }

            Assert.Equal(AllFacts.Order(StringComparer.Ordinal), facts.Keys.Order(StringComparer.Ordinal));

            var graph = h.Services.GetRequiredService<IGraphService>();
            var (personal, acme) = (await OrgAsync(h, MemoryHub.PersonalOrg), await OrgAsync(h, MemoryHub.WorkOrg));

            NodeRef C(string slug)
            {
                return MemoryImporter.CardNode(paths[slug]);
            }

            static NodeRef Doc(string key)
            {
                return new NodeRef("doc", key);
            }

            static EdgeDraft Names(NodeRef from, NodeRef to)
            {
                return new EdgeDraft(from, "names", to);
            }

            var task = new NodeRef("task", "WK-1");
            await graph.UpsertNodesAsync(acme, [new NodeDraft(task, "WK-1")], ChangeContext.Owner, Ct);
            await graph.ReplaceEdgesAsync(acme, "parser:seed", "C:/seed/acme.md", [
                Names(task, C("wk-plan")), Names(task, C("p2-plan")),
                Names(task, C("org-wide")), Names(C("p2-plan"), Doc("past-second")),
                Names(C("wk-plan"), Doc("past-work"))
            ], ChangeContext.Owner, Ct);
            await graph.ReplaceEdgesAsync(personal, "parser:seed", "C:/seed/personal.md", [
                Names(C("owner-prefs"), Doc("desk")),
                Names(C("private-plan"), Doc("desk")), Names(C("private-plan"), Doc("past-diary")),
                Names(C("owner-prefs"), task),
                Names(C("private-plan"), task)
            ], ChangeContext.Owner, Ct);
            // L is stale by P2's card: a reason that names a card
            await memory.MarkStaleAsync([facts[L].Id], $"{CardFingerprinter.NodeKey(paths["p2-plan"])} changed",
                ChangeContext.Hub, Ct);

            // the premises: the importer wrote each card, fact and unresolved link as a node, and L's citation once per card that holds it
            foreach (var slug in AllCards)
                Assert.NotNull(await graph.NodeAsync(C(slug), Ct));
            foreach (var ghost in AllGhosts)
                Assert.NotNull(await graph.NodeAsync(new NodeRef("card-ref", ghost), Ct));
            var cited = (await graph.EdgesToAsync([task], "cites", Ct))
                .Where(e => e.From.Ref.ToString() == "fact:" + facts[L].DisplayId).ToList();
            Assert.Contains(cited, e => e.SourcePath!.EndsWith("/p2-notes.md", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(cited, e => e.SourcePath!.EndsWith("/wk-notes.md", StringComparison.OrdinalIgnoreCase));

            var at = h.Hub.Time.GetUtcNow();
            h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
            return new Seeded(h,
                AllCards.ToDictionary(slug => slug,
                    slug => (C(slug).ToString(), Path.GetFileName(paths[slug]), paths[slug])), facts, at.AddSeconds(1));
        }
        catch
        {
            await h.DisposeAsync();
            throw;
        }
    }

    /// <summary>A ref of the same kind that no node answers.</summary>
    internal static string Missing(Seeded s, string hidden)
    {
        return hidden.Split(':')[0] switch
        {
            "card" => MemoryImporter
                .CardNode(Path.Combine(Path.GetDirectoryName(s.Cards.Values.Single(c => c.Ref == hidden).Path)!,
                    "no-such-card.md")).ToString(),
            "fact" => "fact:F-999999",
            _ => "card-ref:no-such-ghost"
        };
    }

    /// <summary>A hidden node's answer must equal a missing node's once the asked node is left out.</summary>
    internal static string Shape(JsonNode? body, string node)
    {
        return body!.ToJsonString().Replace(node, "<node>", StringComparison.Ordinal);
    }

    /// <summary>What a view must never show of hidden cards, facts and links.</summary>
    internal static List<string> Words(Seeded s, View v)
    {
        return
        [
            .. AllCards.Except(v.Cards).SelectMany(slug => new[] { s.Cards[slug].File, slug }),
            .. AllFacts.Except(v.Facts).Select(text => text[..24]),
            .. AllGhosts.Except(v.Ghosts)
        ];
    }

    internal static void Clean(View v, IEnumerable<string> words, JsonNode? body, string read)
    {
        var json = body!.ToJsonString();
        foreach (var word in words)
            Assert.False(json.Contains(word, StringComparison.OrdinalIgnoreCase),
                $"{v.Name}: {read} shows '{word}': {json}");
    }

    internal static Task ImportAsync(MemoryHub h)
    {
        var roots = h.Services.GetRequiredService<MemoryConfig>().Roots;
        return h.Services.GetRequiredService<IMemoryImporter>()
            .ImportAsync(new MemoryImportOptions(roots, false) { Configured = roots }, ChangeContext.Owner, Ct);
    }

    /// <summary>
    ///     An edge task:WK-1 -> doc:&lt;slug&gt; parsed from each card's file, of an origin the importer never clears: it
    ///     stays once the card is deleted.
    /// </summary>
    internal static async Task SourcedByAsync(MemoryHub h, Seeded s, params string[] slugs)
    {
        var (graph, acme) = (h.Services.GetRequiredService<IGraphService>(), await OrgAsync(h, MemoryHub.WorkOrg));
        foreach (var slug in slugs)
            await graph.ReplaceEdgesAsync(acme, "parser:seed", CardFingerprinter.NodeKey(s.Cards[slug].Path),
                [new EdgeDraft(new NodeRef("task", "WK-1"), "names", new NodeRef("doc", slug))], ChangeContext.Owner,
                Ct);
    }

    /// <summary>
    ///     What the walk from task:WK-1 shows of the cards: "slug" for its node, "slug-edge" for the edge parsed from its file
    ///     (<see cref="SourcedByAsync" />, found by its far end: a source the scope does not see is redacted).
    /// </summary>
    internal static async Task<string> PictureAsync(MemoryHub h, Seeded s, object scope, DateTimeOffset? at,
        params string[] slugs)
    {
        var body = await h.QueryAsync(GraphWalkQuery, new { f = "task:WK-1", d = 1, s = scope, at });
        NoErrors(body);
        var walk = body!["data"]!["graphWalk"]!;
        var (nodes, edges) = (Refs(walk["nodes"]),
            walk["edges"]!.AsArray().Select(e => e!["to"]!.GetValue<string>()).ToList());
        return string.Join(' ', slugs.SelectMany(slug => new[]
                { nodes.Contains(s.Card(slug)) ? slug : null, edges.Contains("doc:" + slug) ? slug + "-edge" : null })
            .OfType<string>());
    }

    internal static void Junction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in new[] { "/c", "mklink", "/J", link, target })
            start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"mklink /J failed: {p.StandardError.ReadToEnd()}");
    }

    /// <summary>
    ///     The data model view of a card: "org-wide" for a node at its file's path (a deleted card's node takes its edges
    ///     along), "org-wide-edge" for an edge parsed from it (left out by the hidden sources alone).
    /// </summary>
    internal static async Task<string> AtlasPictureAsync(MemoryHub h, Seeded s, object scope, DateTimeOffset? at)
    {
        var body = await h.QueryAsync(AtlasQuery, new { s = scope, at });
        NoErrors(body);
        var view = body!["data"]!["atlasView"]!;
        var key = CardFingerprinter.NodeKey(s.Cards["org-wide"].Path);
        var node = view["nodes"]!.AsArray().Any(n =>
            string.Equals(n!["key"]!.GetValue<string>(), key, StringComparison.OrdinalIgnoreCase));
        var edge = view["edges"]!.AsArray().Any(e =>
            string.Equals(e!["sourcePath"]?.GetValue<string>(), key, StringComparison.OrdinalIgnoreCase));
        return string.Join(' ', new[] { node ? "org-wide" : null, edge ? "org-wide-edge" : null }.OfType<string>());
    }

    /// <summary>Cards by slug, facts by text, and an instant after every write.</summary>
    internal sealed record Seeded(
        MemoryHub Hub,
        IReadOnlyDictionary<string, (string Ref, string File, string Path)> Cards,
        IReadOnlyDictionary<string, FactView> Facts,
        DateTimeOffset At)
    {
        public string Card(string slug)
        {
            return Cards[slug].Ref;
        }

        public string Fact(string text)
        {
            return "fact:" + Facts[text].DisplayId;
        }
    }

    /// <summary>One scope: the node every item hangs from and the cards, facts and unresolved links it sees.</summary>
    internal sealed record View(
        string Name,
        object? Scope,
        string Anchor,
        string[] Cards,
        string[] Facts,
        string[] Ghosts);
}
