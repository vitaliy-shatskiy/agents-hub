using System.Text.Json.Nodes;
using AgentsHub.Atlas;
using AgentsHub.Atlas.Domain;
using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     Atlas reads obey the memory scope: an organisation has projects WK and P2, each with a card; the WK scope never
///     sees, counts or searches anything of P2's card, and the organisation's scope is the positive control.
/// </summary>
public sealed class GraphqlAtlasMemoryScopeTests(SharedWorld world) : IClassFixture<SharedWorld>
{
    private const string Citations = "parser:decision-citations",
        P2 = "P2",
        Spec = "C:/acme/docs/spec.md",
        Hidden = "p2-notes",
        Notes = "C:/acme/notes";

    private const string ViewQuery =
        "query($s: GraphScopeInput, $at: DateTime) { atlasView(view: DECISIONS, scope: $s, asOf: $at) { nodes { ref "
        + "attrs { origin sourcePath json } sourcePath sourceChanged { path at } projectKeys } edges { from to kind sourcePath } nodesCapped edgesCapped edgesTotal } }";

    private const string HomeQuery =
        "query($s: GraphScopeInput) { atlasHome(scope: $s) { views { view units { unit count } capped stale } } }";

    private const string SearchQuery =
        "query($t: String!, $s: GraphScopeInput) { atlasSearch(text: $t, scope: $s) { view total hits { ref } } }";

    private const string NodeQuery =
        "query($r: String!, $s: GraphScopeInput, $at: DateTime, $first: Int) { atlasNode(view: DECISIONS, ref: $r, scope: $s, asOf: $at) { "
        + "node { ref attrs { sourcePath json } sourcePath } edges(first: $first) { total byKind { kind count } edges { node { edge { kind sourcePath } other { ref } } } } } }";

    private const string OverlayQuery =
        "query($c: [String!]!, $s: GraphScopeInput) { atlasTaskOverlay(project: \"WK\", containers: $c, scope: $s) { containers { "
        + "container counts { status count } } total } }";

    private static readonly object Wk = new { project = "WK" }, Acme = new { org = "Acme" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Card(string slug, string body)
    {
        return $"---\nname: {slug}\ndescription: The {slug} card\nmetadata:\n  type: project\n---\n\n- {body}\n";
    }

    private static NodeRef File(string key)
    {
        return new NodeRef(NodeKinds.File, key);
    }

    private static NodeRef Decision(string key)
    {
        return new NodeRef(NodeKinds.Decision, key);
    }

    private static JsonNode Data(JsonNode? body, string field)
    {
        Assert.True(body?["errors"] is null, body?["errors"]?.ToJsonString());
        return body!["data"]![field]!;
    }

    private static List<string> Refs(JsonNode? list)
    {
        return [.. list!.AsArray().Select(n => n!["ref"]!.GetValue<string>()).Order(StringComparer.Ordinal)];
    }

    private static void Clean(JsonNode? body, string read)
    {
        Assert.False(body!.ToJsonString().Contains(Hidden, StringComparison.OrdinalIgnoreCase),
            $"{read} shows P2's card: {body.ToJsonString()}");
    }

    private static async Task<Seeded> SeedAsync()
    {
        var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Projects = [new NewProject(MemoryHub.WorkOrg, DataClass.Work, P2, "Second project")],
            ExtraRoots = [new ExtraRoot("second", MemoryHub.WorkOrg, P2)],
            Cards = new Dictionary<string, IReadOnlyList<(string, string)>>(StringComparer.Ordinal)
            {
                ["second"] = [(Hidden + ".md", Card("p2-plan", "The P2 secret plan is green."))],
                ["work"] = [("wk-notes.md", Card("wk-plan", "The WK rollout goes by region."))]
            }
        });
        try
        {
            var ubt = h.Services.GetRequiredService<IUbtService>();
            await ubt.CreateTaskAsync(new NewTask("WK", "Client rollout"), ChangeContext.Owner, Ct);
            await ubt.CreateTaskAsync(new NewTask("WK", "Second rollout"), ChangeContext.Owner, Ct);
            var acme = (await ubt.OrgsAsync(Ct)).Single(o => string.Equals(o.Name, MemoryHub.WorkOrg, StringComparison.Ordinal)).Id;
            var paths = (await h.Services.GetRequiredService<HubReader>()
                    .ReadAsync<MemoryDbContext, List<(string Slug, string RealPath)>>(async (db, c) =>
                        (await db.Cards.Select(k => new { k.Slug, k.RealPath }).ToListAsync(c))
                        .Select(k => (k.Slug, k.RealPath)).ToList(), Ct))
                .ToDictionary(k => k.Slug, k => CardFingerprinter.NodeKey(k.RealPath), StringComparer.Ordinal);
            var (p2, wk) = (paths["p2-plan"], paths["wk-plan"]);
            var graph = h.Services.GetRequiredService<IGraphService>();
            var (task, second) = (new NodeRef(NodeKinds.Task, "WK-1"), new NodeRef(NodeKinds.Task, "WK-2"));
            await graph.UpsertNodesAsync(acme, [new NodeDraft(task, "WK-1"), new NodeDraft(second, "WK-2")],
                ChangeContext.Owner, Ct);
            // parsed from P2's card: its file node, a decision only it names, an edge between plain nodes, an attribute row
            await graph.ReplaceEdgesAsync(acme, Citations, p2,
                [
                    new EdgeDraft(File(p2), EdgeKinds.Cites, Decision("p2@D1")),
                    new EdgeDraft(File("C:/acme/src/a.cs"), EdgeKinds.Cites, Decision("acme@D8")),
                    new EdgeDraft(File(Notes + "/plain.md"), EdgeKinds.Cites, second)
                ],
                null, [new NodeAttrDraft(Decision("acme@D9"), """{"title":"Nine"}""")], ChangeContext.Owner, Ct);
            // a plain source: the spec implements D1, and P2's card file cites D1 and WK-1
            await graph.ReplaceEdgesAsync(acme, Citations, Spec,
                [
                    new EdgeDraft(File(Spec), EdgeKinds.Implements, Decision("acme@D1")),
                    new EdgeDraft(File(p2), EdgeKinds.Cites, Decision("acme@D1")),
                    new EdgeDraft(File(p2), EdgeKinds.Cites, task)
                ],
                null, [new NodeAttrDraft(Decision("acme@D1"), """{"title":"One"}""")], ChangeContext.Owner, Ct);
            await graph.ReplaceEdgesAsync(acme, Citations, wk,
                [new EdgeDraft(File(wk), EdgeKinds.Cites, Decision("acme@D1"))], ChangeContext.Owner, Ct);
            var at = h.Hub.Time.GetUtcNow();
            h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
            return new Seeded(h, p2, wk, at.AddSeconds(1), acme);
        }
        catch
        {
            await h.DisposeAsync();
            throw;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtlasView_HiddenCard_NoFileNodeEdgeAttrOrCount(bool asOf)
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        DateTimeOffset? at = asOf ? s.At : null;

        var body = await h.QueryAsync(ViewQuery, new { s = Wk, at });
        var view = Data(body, "atlasView");
        var whole = Data(await h.QueryAsync(ViewQuery, new { s = Acme, at }), "atlasView");

        Clean(body, "atlasView");
        Assert.Equal(new[] { "decision:acme@D1", "file:" + Spec, "file:" + s.WkCard }.Order(StringComparer.Ordinal),
            Refs(view["nodes"]), StringComparer.Ordinal);
        Assert.Equal(2, view["edges"]!.AsArray().Count);
        Assert.Equal((2, false, false),
            (view["edgesTotal"]!.GetValue<int>(), view["nodesCapped"]!.GetValue<bool>(),
                view["edgesCapped"]!.GetValue<bool>()));
        // positive control: the organisation's scope sees both cards, so every seeded node and edge of the view
        Assert.Equal(8, whole["nodes"]!.AsArray().Count);
        Assert.Contains("file:" + s.P2Card, Refs(whole["nodes"]), StringComparer.Ordinal);
        Assert.Equal(5, whole["edgesTotal"]!.GetValue<int>());
    }

    [Fact]
    public async Task AtlasHome_HiddenCard_NotCounted()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;

        static List<(string, int)> Units(JsonNode home)
        {
            return
            [
                .. home["views"]!.AsArray().Single(v => string.Equals(v!["view"]!.GetValue<string>(), "DECISIONS", StringComparison.Ordinal))!["units"]!
                    .AsArray()
                    .Select(u => (u!["unit"]!.GetValue<string>(), u["count"]!.GetValue<int>()))
            ];
        }

        Assert.Equal([("nodes", 3), ("edges", 2)],
            Units(Data(await h.QueryAsync(HomeQuery, new { s = Wk }), "atlasHome")));
        Assert.Equal([("nodes", 8), ("edges", 5)],
            Units(Data(await h.QueryAsync(HomeQuery, new { s = Acme }), "atlasHome"))); // positive control
    }

    [Fact]
    public async Task AtlasSearch_HiddenCard_NoHitNoTotal()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;

        // the card's file by name, the decisions and the file only its slot names
        foreach (var text in new[] { Hidden + ".md", "D9", "D8", "a.cs" })
        {
            var body = await h.QueryAsync(SearchQuery, new { t = text, s = Wk });
            Assert.True(Data(body, "atlasSearch").AsArray().Count == 0, $"atlasSearch({text}): {body!.ToJsonString()}");
            Assert.NotEmpty(Data(await h.QueryAsync(SearchQuery, new { t = text, s = Acme }), "atlasSearch")
                .AsArray()); // positive control
        }

        // two decisions end with D1: the scope finds and counts its own
        var found = Assert.Single(Data(await h.QueryAsync(SearchQuery, new { t = "D1", s = Wk }), "atlasSearch")
            .AsArray())!;
        Assert.Equal((1, "decision:acme@D1"), (found["total"]!.GetValue<int>(), Assert.Single(Refs(found["hits"]))));
        Assert.Equal(2,
            Assert.Single(Data(await h.QueryAsync(SearchQuery, new { t = "D1", s = Acme }), "atlasSearch")
                .AsArray())!["total"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtlasNode_HiddenCard_NullAndNoEdgeOfIt(bool asOf)
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        DateTimeOffset? at = asOf ? s.At : null;

        Task<JsonNode?> NodeAsync(string r, object scope, int? first = null)
        {
            return h.QueryAsync(NodeQuery, new { r, s = scope, at, first });
        }

        // the card's file, and the nodes only its slot holds: as a node that does not exist
        foreach (var r in new[]
                 {
                     "file:" + s.P2Card, "decision:p2@D1", "decision:acme@D9", "decision:acme@D8",
                     "file:C:/acme/src/a.cs"
                 })
        {
            Assert.Equal("{\"data\":{\"atlasNode\":null}}", (await NodeAsync(r, Wk))!.ToJsonString());
            Assert.NotNull(Data(await NodeAsync(r, Acme), "atlasNode")["node"]); // positive control
        }

        // a node the scope sees: its edges and their counts without the hidden file's citation, on the first page and on a page read again
        foreach (var first in new int?[] { null, 1 })
        {
            var body = await NodeAsync("decision:acme@D1", Wk, first);
            var edges = Data(body, "atlasNode")["edges"]!;
            Clean(body, "atlasNode");
            Assert.Equal(2, edges["total"]!.GetValue<int>());
            Assert.Equal(2, edges["byKind"]!.AsArray().Sum(k => k!["count"]!.GetValue<int>()));
            Assert.All(edges["edges"]!.AsArray(),
                e => Assert.Contains(e!["node"]!["other"]!["ref"]!.GetValue<string>(),
                    new[] { "file:" + Spec, "file:" + s.WkCard }, StringComparer.Ordinal));
        }

        Assert.Equal(3,
            Data(await NodeAsync("decision:acme@D1", Acme), "atlasNode")["edges"]!["total"]!
                .GetValue<int>()); // positive control
    }

    [Fact]
    public async Task AtlasTaskOverlay_HiddenCardCitesTheTask_NotCounted()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        var folder = s.P2Card[..s.P2Card.LastIndexOf('/')];

        async Task<(int Total, List<int> PerContainer)> OverlayAsync(object scope)
        {
            var overlay = Data(await h.QueryAsync(OverlayQuery, new { c = new[] { folder, Notes }, s = scope }),
                "atlasTaskOverlay");
            return (overlay["total"]!.GetValue<int>(),
            [
                .. overlay["containers"]!.AsArray()
                    .Select(c => c!["counts"]!.AsArray().Sum(n => n!["count"]!.GetValue<int>()))
            ]);
        }

        var (total, counts) = await OverlayAsync(Wk);
        var (wholeTotal, wholeCounts) = await OverlayAsync(Acme);

        Assert.Equal((0, 0, 0), (total, counts[0], counts[1]));
        Assert.Equal((2, 1, 1), (wholeTotal, wholeCounts[0], wholeCounts[1])); // positive control
    }

    [Fact]
    public async Task AtlasHome_HiddenCardChangedAfterTheGeneration_NoCheck()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        await h.Services.GetRequiredService<AtlasGenerations>().RecordAsync(new AtlasGenerationDraft(
            AtlasGeneration.ByPush, h.Hub.Time.GetUtcNow(),
            new Dictionary<long, AtlasOrgCounts> { [s.AcmeId] = new(1, 2, 0, 0, 0) }, 0, 0), ChangeContext.Owner, Ct);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Services.GetRequiredService<IGraphService>()
            .SetFingerprintAsync(File(s.P2Card), "changed", ChangeContext.Owner, Ct);

        static string? Stale(JsonNode home)
        {
            return home["views"]!.AsArray().Single(v => string.Equals(v!["view"]!.GetValue<string>(), "DECISIONS", StringComparison.Ordinal))!["stale"]
                ?.GetValue<string>();
        }

        Assert.Null(Stale(Data(await h.QueryAsync(HomeQuery, new { s = Wk }), "atlasHome")));
        Assert.Equal(AtlasCard.StaleSourceChanged,
            Stale(Data(await h.QueryAsync(HomeQuery, new { s = Acme }), "atlasHome"))); // positive control
    }

    // a push's slot parsed from the hidden card is not counted in any generation a scope without the card reads, and is
    // counted in the scope that sees it
    [Fact]
    public async Task AtlasGenerations_PushWithAHiddenCardsSlot_CountedOnlyWhereTheCardIsSeen()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var edge = new EdgeDraft(new NodeRef(NodeKinds.Skill, "scope-skill"), EdgeKinds.References,
            new NodeRef(NodeKinds.Script, "C:/acme/scope-skill.js"));
        await h.Services.GetRequiredService<AtlasPushService>()
            .PushAsync(Push(s.AcmeId, (s.P2Card, edge), (Spec, edge)), ChangeContext.Owner, Ct);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        var at = h.Hub.Time.GetUtcNow();

        async Task<(int Page, int View, int ViewAsOf)> SlotsAsync(object scope)
        {
            var page = Data(await h.QueryAsync(
                "query($s: GraphScopeInput) { atlasGenerations(scope: $s, first: 1) { edges { node { slots } } } }",
                new { s = scope }), "atlasGenerations");
            const string view =
                "query($s: GraphScopeInput, $at: DateTime) { atlasView(view: DECISIONS, scope: $s, asOf: $at) { generation { slots } } }";
            var live = Data(await h.QueryAsync(view, new { s = scope, at = (DateTimeOffset?)null }), "atlasView");
            var then = Data(await h.QueryAsync(view, new { s = scope, at }), "atlasView");
            return (page["edges"]![0]!["node"]!["slots"]!.GetValue<int>(),
                live["generation"]!["slots"]!.GetValue<int>(), then["generation"]!["slots"]!.GetValue<int>());
        }

        Assert.Equal((1, 1, 1), await SlotsAsync(Wk));
        Assert.Equal((2, 2, 2), await SlotsAsync(Acme)); // positive control: the organisation's scope sees the card
    }

    /// <summary>The owner's push as <c>aghub atlas push --config &lt;file&gt; --write</c> sends it: one <c>parser:skills</c> slot per source.</summary>
    private static AtlasPushRequest Push(long org, params (string Source, EdgeDraft Edge)[] slots)
    {
        var request = new AtlasPushRequest
        {
            HarnessOrg = MemoryHub.WorkOrg, Write = true, Format = AtlasPushLimits.Format, AllowLargeDrop = true
        };
        foreach (var (source, e) in slots)
        {
            var slot = new AtlasPushSlot { OrgId = org, Origin = S("parser:skills"), SourcePath = S(source) };
            slot.Edges.Add(new AtlasPushEdge
            {
                FromKind = S(e.From.Kind), FromKey = S(e.From.Key), Kind = S(e.Kind), ToKind = S(e.To.Kind),
                ToKey = S(e.To.Key)
            });
            request.Slots.Add(slot);
        }

        return request;

        int S(string text)
        {
            if (request.Strings.IndexOf(text) is var i and >= 0)
                return i;
            request.Strings.Add(text);
            return request.Strings.Count - 1;
        }
    }

    /// <summary><c>At</c> is an instant after every write.</summary>
    private sealed record Seeded(MemoryHub Hub, string P2Card, string WkCard, DateTimeOffset At, long AcmeId);
}
