using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Scheduling;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.Atlas.Tests;

public sealed partial class AtlasViewTests
{
    [Fact]
    public async Task Node_SourceFileAndLine()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteAsync(h, h.Personal, EfModel, "C:/home/Model.cs",
            [new EdgeDraft(T("ord_Order"), EdgeKinds.References, T("ord_Customer"), Line: 30)],
            [new NodeAttrDraft(T("ord_Order"), """{"module":"Orders"}""", 12)]);

        var detail = await Service(h).NodeAsync(AtlasView.DataModel, T("ord_Order"), Personal(h), null, null, 100, Ct);

        Assert.NotNull(detail);
        Assert.Equal(("C:/home/Model.cs", 12), (detail.Node.SourcePath, detail.Node.Line));
        Assert.Equal("""{"module":"Orders"}""", Assert.Single(detail.Node.Attrs).Json);
        Assert.Equal(30, (await Service(h).ViewAsync(AtlasView.DataModel, Personal(h), null, Ct)).Edges.Single().Line);
        Assert.Equal(1, detail.Edges.Total);
        Assert.Null(await Service(h).NodeAsync(AtlasView.Hooks, T("ord_Order"), Personal(h), null, null, 100, Ct));
    }

    [Fact]
    public async Task Node_SourceChanged_AfterGeneration()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        const string Source = "C:/home/Model.cs";
        await WriteAsync(h, h.Personal, EfModel, Source,
            [new EdgeDraft(T("ord_Order"), EdgeKinds.References, T("ord_Customer"))],
            [new NodeAttrDraft(T("ord_Order"), """{"module":"Orders"}""")]);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(new NodeRef(NodeKinds.File, Source), Source)],
            ChangeContext.Owner, Ct);
        await h.Graph.SetFingerprintAsync(new NodeRef(NodeKinds.File, Source), "a", ChangeContext.Owner,
            Ct);
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await GenerationAsync(h, h.Personal);
        var service = Service(h);
        Assert.Null((await service.NodeAsync(AtlasView.DataModel, T("ord_Order"), Personal(h), null, null, 100, Ct))!
            .SourceChanged);
        Assert.All(await service.HomeAsync(Personal(h), Ct), c => Assert.Null(c.Stale));

        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Graph.SetFingerprintAsync(new NodeRef(NodeKinds.File, Source), "b", ChangeContext.Owner, Ct);
        var changedAt = h.Db.Time.GetUtcNow();

        var detail = await service.NodeAsync(AtlasView.DataModel, T("ord_Order"), Personal(h), null, null, 100, Ct);
        var set = await service.ViewAsync(AtlasView.DataModel, Personal(h), null, Ct);
        var cards = await service.HomeAsync(Personal(h), Ct);

        Assert.Equal(Source, detail!.SourceChanged!.Path);
        Assert.True(Math.Abs((detail.SourceChanged.At - changedAt).TotalSeconds) < 1);
        Assert.Equal(Source, set.Nodes.Single(n => n.Node.Ref == T("ord_Order")).SourceChanged?.Path);
        Assert.Equal(Source,
            set.Nodes.Single(n => n.Node.Ref == T("ord_Customer")).SourceChanged
                ?.Path);
        Assert.Equal(AtlasCard.StaleSourceChanged, cards.Single(c => c.View == AtlasView.DataModel).Stale);
        Assert.Null(cards.Single(c => c.View == AtlasView.Hooks).Stale);
    }

    [Fact]
    public async Task DataModel_FeatureOffModule_Planned()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteAsync(h, h.Personal, EfModel, "C:/home/Model.cs",
            [new EdgeDraft(T("srch_Doc"), EdgeKinds.References, T("ord_Order"))],
            [
                new NodeAttrDraft(T("srch_Doc"), """{"module":"Search"}"""),
                new NodeAttrDraft(T("ord_Order"), """{"module":"Orders"}""")
            ]);
        var service = Service(h,
            options: new AtlasViewOptions(new Dictionary<string, string>(StringComparer.Ordinal) { ["Search"] = "Search:Enabled" },
                Time: h.Db.Time));

        var set = await service.ViewAsync(AtlasView.DataModel, Personal(h), null, Ct);

        Assert.Equal("Search:Enabled", set.Nodes.Single(n => n.Node.Ref == T("srch_Doc")).OffSwitch);
        Assert.Null(set.Nodes.Single(n => n.Node.Ref == T("ord_Order")).OffSwitch);
        Assert.Null((await Service(h).ViewAsync(AtlasView.DataModel, Personal(h), null, Ct)).Nodes
            .Single(n => n.Node.Ref == T("srch_Doc")).OffSwitch);
    }

    [Fact]
    public async Task NodeEdges_OriginsFilter()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteAsync(h, h.Personal, EfModel, "C:/home/Model.cs",
            [new EdgeDraft(T("a"), EdgeKinds.References, T("b")), new EdgeDraft(T("a"), EdgeKinds.Implements, T("c"))]);
        await WriteAsync(h, h.Personal, "parser:log-entities", "C:/home/Log.cs",
            [new EdgeDraft(T("a"), EdgeKinds.References, T("d"))]);
        await WriteAsync(h, h.Personal, EfModel, "C:/home/Pkg.cs",
            [new EdgeDraft(T("a"), EdgeKinds.References, new NodeRef(NodeKinds.Package, "Steam"))]);

        var all = await h.Graph.NodeEdgesAsync(T("a"), [h.Personal], null, 1, Ct);
        var page = await h.Graph.NodeEdgesAsync(T("a"), [h.Personal], null, 1, Ct, origins: [EfModel],
            otherKinds: [NodeKinds.Table]);
        var next = await h.Graph.NodeEdgesAsync(T("a"), [h.Personal], page.Edges[0].Edge.Id, 1, Ct, origins: [EfModel],
            otherKinds: [NodeKinds.Table]);

        Assert.Equal(4, all.Total);
        var tables = await h.Graph.NodeEdgesAsync(T("a"), [h.Personal], null, 10, Ct, origins: [EfModel],
            otherKinds: [NodeKinds.Table]);
        Assert.Equal(2, tables.Total);
        Assert.Equal(["b", "c"], tables.Edges.Select(e => e.Other.Ref.Key).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal((2, true), (page.Total, page.HasMore));
        Assert.Equal(new Dictionary<string, int>(StringComparer.Ordinal) { ["references"] = 1, ["implements"] = 1 }, page.ByKind);
        Assert.Equal((false, "c"), (next.HasMore, Assert.Single(next.Edges).Other.Ref.Key));
        Assert.All(page.Edges.Concat(next.Edges), e => Assert.Equal(EfModel, e.Edge.Origin));
    }

    [Fact]
    public async Task Deployment_DeployScriptNodes_InTheSetAndTheCard()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var (service, dir) = (new NodeRef(NodeKinds.Service, "Cafe"),
            new NodeRef(NodeKinds.Directory, @"%ProgramData%\Cafe"));
        await WriteAsync(h, h.Personal, "parser:deploy-script", "C:/home/repo/deploy/install-service.ps1",
            [new EdgeDraft(service, EdgeKinds.References, dir, Attrs: """{"access":"M","quiet":true}""")],
            [
                new NodeAttrDraft(service,
                    """{"declared":{"start":"automatic"},"installed":null,"observed":null,"state":"declared"}""", 22)
            ]);

        var set = await Service(h).ViewAsync(AtlasView.Deployment, Personal(h), null, Ct);
        Assert.Equal([dir, service], set.Nodes.Select(n => n.Node.Ref).OrderBy(r => r.Kind, StringComparer.Ordinal));
        Assert.Single(set.Edges);
        var card = (await Service(h).HomeAsync(Personal(h), Ct)).Single(c => c.View == AtlasView.Deployment);
        Assert.Equal(2, card.Units[0].Count);
    }

    [Fact]
    public async Task Landscape_DeployAccountsAndServices_InTheSet()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var (service, account, dir, probed) = (new NodeRef(NodeKinds.Service, "Cafe"),
            new NodeRef(NodeKinds.Account, @"NT SERVICE\Cafe"),
            new NodeRef(NodeKinds.Directory, @"%ProgramData%\Cafe"), new NodeRef(NodeKinds.Service, "Grinder"));
        var (script, binary) = (new NodeRef(NodeKinds.File, "C:/home/repo/deploy/install-service.ps1"),
            new NodeRef(NodeKinds.File, @"C:\Program Files\Cafe\Cafe.exe"));
        await WriteAsync(h, h.Personal, "parser:deploy-script", "C:/home/repo/deploy/install-service.ps1",
            [
                new EdgeDraft(script, EdgeKinds.Implements, service),
                new EdgeDraft(service, EdgeKinds.References, account),
                new EdgeDraft(service, EdgeKinds.References, dir, Attrs: """{"access":"M","quiet":true}"""),
                new EdgeDraft(service, EdgeKinds.References, binary)
            ],
            [
                new NodeAttrDraft(service,
                    """{"declared":{"start":"automatic"},"installed":null,"observed":null,"state":"declared"}""", 22),
                new NodeAttrDraft(binary,
                    """{"declared":{"path":"C:\\Program Files\\Cafe\\Cafe.exe"},"state":"declared"}""", 30)
            ]);
        await WriteAsync(h, h.Personal, "parser:deploy-probe", "probe:cafe-pc", [],
            [new NodeAttrDraft(probed, """{"state":"observed"}""")]);

        var set = await Service(h).ViewAsync(AtlasView.Landscape, Personal(h), null, Ct);
        Assert.Equal([account.ToString(), service.ToString(), probed.ToString()],
            set.Nodes.Select(n => n.Node.Ref.ToString()).Order(StringComparer.Ordinal).ToList());
        var edge = Assert.Single(set.Edges).Edge;
        Assert.Equal((service, EdgeKinds.References, account), (edge.From, edge.Kind, edge.To));
        Assert.All(set.Nodes.Single(n => n.Node.Ref == service).Attrs,
            a => Assert.Equal("parser:deploy-script", a.Origin));
        var card = (await Service(h).HomeAsync(Personal(h), Ct)).Single(c => c.View == AtlasView.Landscape);
        Assert.Equal([3, 1], card.Units.Select(u => u.Count));
    }

    [Fact]
    public async Task Landscape_FrameGroups_AccountsCommandsServicesConfigs()
    {
        Assert.Superset(
            new HashSet<string>([NodeKinds.Account, NodeKinds.Command, NodeKinds.Service, NodeKinds.Config], StringComparer.Ordinal),
            AtlasViews.Def(AtlasView.Landscape).NodeKinds!.ToHashSet(StringComparer.Ordinal));
        await using var h = await AtlasTestHost.CreateAsync();
        await PushCafeAsync(h);

        var set = await Service(h).ViewAsync(AtlasView.Landscape, Personal(h), null, Ct);

        var configs = set.Nodes.Where(n => string.Equals(n.Node.Ref.Kind, NodeKinds.Config, StringComparison.Ordinal)).Select(n => n.Node.Ref).ToList();
        Assert.NotEmpty(configs);
        Assert.All(configs, c => Assert.Contains(set.Edges,
            e => e.Edge.To == c && string.Equals(e.Edge.Kind, EdgeKinds.Implements, StringComparison.Ordinal) && string.Equals(e.Edge.Origin, "parser:configs", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Landscape_DeployOrigins_EveryReadAgreesWithTheSet()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var (service, account) = (new NodeRef(NodeKinds.Service, "Cafe"),
            new NodeRef(NodeKinds.Account, @"NT SERVICE\Cafe"));
        var (script, binary, home) = (new NodeRef(NodeKinds.File, "C:/home/repo/deploy/install-service.ps1"),
            new NodeRef(NodeKinds.File, @"C:\Program Files\Cafe\Cafe.exe"),
            new NodeRef(NodeKinds.File, "C:/opt/Cafe"));
        await WriteAsync(h, h.Personal, "parser:deploy-script", "C:/home/repo/deploy/install-service.ps1",
            [
                new EdgeDraft(script, EdgeKinds.Implements, service),
                new EdgeDraft(service, EdgeKinds.References, account),
                new EdgeDraft(service, EdgeKinds.References, binary), new EdgeDraft(service, EdgeKinds.References, home)
            ],
            [
                new NodeAttrDraft(service, """{"state":"declared"}""", 22),
                new NodeAttrDraft(binary, """{"state":"declared"}""", 30)
            ]);
        var at = h.Db.Time.GetUtcNow();
        var svc = Service(h);

        static string Show(IEnumerable<EdgeView> edges)
        {
            return string.Join(", ", edges.Select(e => $"{e.From}-{e.Kind}->{e.To}").Order(StringComparer.Ordinal));
        }

        var expected = $"{service}-{EdgeKinds.References}->{account}";

        foreach (var asOf in new DateTimeOffset?[] { null, at })
        {
            Assert.Equal(expected,
                Show((await svc.ViewAsync(AtlasView.Landscape, Personal(h), asOf, Ct)).Edges.Select(e => e.Edge)));
            var detail = await svc.NodeAsync(AtlasView.Landscape, service, Personal(h), asOf, null, 100, Ct);
            Assert.Equal((expected, 1), (Show(detail!.Edges.Edges.Select(e => e.Edge)), detail.Edges.Total));
            Assert.Equal([$"{EdgeKinds.References}=1"], detail.Edges.ByKind.Select(p => $"{p.Key}={p.Value}"), StringComparer.Ordinal);
            foreach (var file in new[] { script, binary, home })
                Assert.Null(await svc.NodeAsync(AtlasView.Landscape, file, Personal(h), asOf, null, 100, Ct));
        }

        foreach (var text in new[] { "install-service.ps1", binary.Key })
            Assert.DoesNotContain(await svc.SearchAsync(text, Personal(h), Ct), g => g.View == AtlasView.Landscape);
        var cafeGroup = Assert.Single(await svc.SearchAsync("Cafe", Personal(h), Ct), g => g.View == AtlasView.Landscape);
        Assert.Equal([service], cafeGroup.Hits.Select(x => x.Ref));
        Assert.Equal(1, cafeGroup.Total);
        Assert.Contains(await svc.SearchAsync("install-service.ps1", Personal(h), Ct),
            g => g.View == AtlasView.Deployment);
    }

    [Fact]
    public async Task View_NodeProjectKeys_FromUbtRepos()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await h.Ubt.CreateProjectAsync(h.Personal, "DM", "Sandbox", ChangeContext.Owner, Ct);
        await h.Ubt.CreateProjectAsync(h.Personal, "AG", "Hub", ChangeContext.Owner, Ct);
        await h.Ubt.AddRepoAsync("DM", @"C:\repos\sandbox", ChangeContext.Owner, Ct);
        await h.Ubt.AddRepoAsync("DM", @"C:\repos\sandbox-tools", ChangeContext.Owner, Ct);
        await h.Ubt.AddRepoAsync("AG", @"C:\repos\sandbox\hub", ChangeContext.Owner, Ct);
        await WriteAsync(h, h.Personal, EfModel, "C:/repos/sandbox/src/A.cs", [], [new NodeAttrDraft(T("cs_a"), "{}")]);
        await WriteAsync(h, h.Personal, EfModel, "C:/repos/sandbox-tools/B.cs", [], [new NodeAttrDraft(T("cs_b"), "{}")]);
        await WriteAsync(h, h.Personal, EfModel, "C:/repos/sandbox/hub/src/C.cs", [], [new NodeAttrDraft(T("ah_c"), "{}")]);
        await WriteAsync(h, h.Personal, EfModel, "C:/repos/sandbox/D.cs",
            [new EdgeDraft(T("both"), EdgeKinds.References, T("cs_a"))]);
        await WriteAsync(h, h.Personal, EfModel, "C:/repos/sandbox/hub/D.cs",
            [new EdgeDraft(T("both"), EdgeKinds.References, T("ah_c"))]);
        await WriteAsync(h, h.Personal, EfModel, "C:/elsewhere/E.cs", [], [new NodeAttrDraft(T("none"), "{}")]);

        var set = await Service(h).ViewAsync(AtlasView.DataModel, Personal(h), null, Ct);

        IReadOnlyList<string> Keys(string key)
        {
            return set.Nodes.Single(n => n.Node.Ref == T(key)).ProjectKeys;
        }

        Assert.Equal(["DM"], Keys("cs_a"));
        Assert.Equal(["DM"], Keys("cs_b"));
        Assert.Equal(["AG"], Keys("ah_c"));
        Assert.Equal(["AG", "DM"], Keys("both"));
        Assert.Empty(Keys("none"));
        Assert.Equal(["AG", "DM"],
            (await Service(h).NodeAsync(AtlasView.DataModel, T("both"), Personal(h), null, null, 100, Ct))!.Node
            .ProjectKeys);
    }

    [Fact]
    public async Task View_PlannedNode_ProjectKeyFromItsAttribute_NotFromTheSourcePath()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await h.Ubt.CreateProjectAsync(h.Personal, "DM", "Sandbox", ChangeContext.Owner, Ct);
        await h.Ubt.AddRepoAsync("DM", @"C:\repos\sandbox", ChangeContext.Owner, Ct);
        var web = new NodeRef(NodeKinds.Container, "agents-hub:hub:web");
        var gh = new NodeRef(NodeKinds.System, "agents-hub:hub:gh");
        const string attrs = """{"c4":"container","planned":true,"projectKey":"agents-hub"}""";
        await WriteAsync(h, h.Personal, "parser:planned", "C:/repos/sandbox/tools/landscape/planned/agents-hub.json",
            [new EdgeDraft(gh, EdgeKinds.References, web, Attrs: """{"planned":true}""")],
            [
                new NodeAttrDraft(web, attrs),
                new NodeAttrDraft(gh, """{"c4":"external","planned":true,"projectKey":"agents-hub"}""")
            ]);
        var set = await Service(h).ViewAsync(AtlasView.Project, Personal(h), null, Ct);
        Assert.Equal(["agents-hub"], set.Nodes.Single(n => n.Node.Ref == web).ProjectKeys);
        Assert.Equal(["agents-hub"], set.Nodes.Single(n => n.Node.Ref == gh).ProjectKeys);
        Assert.Equal(["agents-hub"],
            (await Service(h).NodeAsync(AtlasView.Project, web, Personal(h), null, null, 100, Ct))!.Node.ProjectKeys);
    }

    [Fact]
    public async Task Dynamic_HoldsNoEdge_ScenariosNamingANodeAreReadFromTheNamesEdges()
    {
        // scenarios are the view's only nodes, so a `names` edge never has both ends in it: the view declares no edge kind
        await using var h = await AtlasTestHost.CreateAsync();
        var other = h.Work;
        var write = new NodeRef(NodeKinds.Scenario, "R@scenario:write");
        var read = new NodeRef(NodeKinds.Scenario, "R@scenario:read");
        var foreign = new NodeRef(NodeKinds.Scenario, "X@scenario:foreign");
        var rpc = new NodeRef(NodeKinds.Rpc, "R@cafe.Orders.Place");
        var table = new NodeRef(NodeKinds.Table, "R@ord_Order");
        const string steps = """{"name":"S","actors":[],"steps":[{"n":1}]}""";
        const string writeSteps = """
                                  {"name":"W","actors":[],"steps":[{"n":1,"node":"cli-verb:R@cafe OrderVerbs.Place"},{"n":2,"node":"rpc:R@cafe.Orders.Place"},
                                  {"n":3,"tables":["ord_Line","ord_Order"]},{"n":4,"node":"table:R@ord_Order"},{"n":5,"node":"table:R@ord_Line"},{"n":6,"tables":["ord_Line"]}]}
                                  """;
        await WriteAsync(h, h.Personal, "parser:proto", "C:/r/orders.proto",
            [new EdgeDraft(new NodeRef(NodeKinds.File, "C:/r/orders.proto"), EdgeKinds.Implements, rpc)]);
        await WriteAsync(h, h.Personal, "parser:ef-model", "C:/r/Snapshot.cs",
            [new EdgeDraft(new NodeRef(NodeKinds.File, "C:/r/Snapshot.cs"), EdgeKinds.Implements, table)]);
        await WriteAsync(h, h.Personal, "parser:scenarios", "C:/r/planned/scenarios.json",
            [
                new EdgeDraft(write, EdgeKinds.Names, rpc), new EdgeDraft(write, EdgeKinds.Names, table),
                new EdgeDraft(read, EdgeKinds.Names, table)
            ],
            [new NodeAttrDraft(write, writeSteps), new NodeAttrDraft(read, steps)]);
        await WriteAsync(h, h.Personal, "parser:c4", "C:/r/Many.cs",
        [
            .. Enumerable.Range(0, 201).Select(i =>
                new EdgeDraft(new NodeRef(NodeKinds.Component, $"A{i:000}"), EdgeKinds.Names, table))
        ]);
        await WriteAsync(h, other, "parser:scenarios", "C:/x/planned/scenarios.json",
            [new EdgeDraft(foreign, EdgeKinds.Names, table)], [new NodeAttrDraft(foreign, steps)]);

        Assert.Empty(AtlasViews.Def(AtlasView.Dynamic).EdgeKinds);
        var set = await Service(h).ViewAsync(AtlasView.Dynamic, Personal(h), null, Ct);
        Assert.Equal([read, write], set.Nodes.Select(n => n.Node.Ref).OrderBy(r => r.Key, StringComparer.Ordinal));
        Assert.Empty(set.Edges);

        var s = Service(h);

        static string Show(IEnumerable<ScenarioNaming> named)
        {
            return string.Join(" | ", named.Select(n => $"{n.Scenario.Ref.Key} [{string.Join(',', n.Steps)}]"));
        }

        Assert.Equal("R@scenario:write [2]", Show(await s.ScenariosNamingAsync(rpc, Personal(h), Ct)));
        Assert.Equal("R@scenario:read [] | R@scenario:write [3,4]",
            Show(await s.ScenariosNamingAsync(table, Personal(h), Ct)));
        Assert.Empty(await s.ScenariosNamingAsync(new NodeRef(NodeKinds.Rpc, "R@cafe.Orders.Ghost"), Personal(h), Ct));
        Assert.Empty(await s.ScenariosNamingAsync(table, Scope(other), Ct));
        var hiding = Personal(h) with { HiddenSources = ["C:/r/planned/scenarios.json"] };
        Assert.Empty(await s.ScenariosNamingAsync(table, hiding, Ct));
        Assert.Empty(await s.ScenariosNamingAsync(rpc, hiding, Ct));
        AdmitNodes noWrite = async (nodes, c) =>
            (await All(nodes, c)).Where(id => nodes.Single(n => n.Id == id).Ref != write).ToHashSet();
        Assert.Equal("R@scenario:read []",
            Show(await s.ScenariosNamingAsync(table, new AtlasScope([h.Personal], noWrite, "no-write"), Ct)));

        var (graph, recorder) = Recording<IGraphService>(h.Graph);
        Assert.Equal("R@scenario:read [] | R@scenario:write [3,4]",
            Show(await Service(h, graph).ScenariosNamingAsync(table, Personal(h), Ct)));
        Assert.DoesNotContain(nameof(IGraphService.NodeSourcesNarrowedAsync), recorder.Calls, StringComparer.Ordinal);
        Assert.Single(recorder.Calls, c => string.Equals(c, "NodeAttrsAsync", StringComparison.Ordinal));

        await WriteAsync(h, h.Personal, "parser:scenarios", "C:/r/planned/more.json",
            [new EdgeDraft(write, EdgeKinds.Names, table)]);
        Assert.Equal("R@scenario:write []", Show(await s.ScenariosNamingAsync(table, hiding, Ct)));
        Assert.Equal("R@scenario:read [] | R@scenario:write [3,4]",
            Show(await s.ScenariosNamingAsync(table, Personal(h), Ct)));
    }

    [Fact]
    public async Task View_PlannedNode_PastTheAttributeCap_KeepsItsProjectKey_AnEmptyKeyIsNone()
    {
        // past the cap a row's JSON is cut to the counted fields; `projectKey` is kept, or the node would take the project of its file's repository
        await using var h = await AtlasTestHost.CreateAsync();
        await h.Ubt.CreateProjectAsync(h.Personal, "DM", "Sandbox", ChangeContext.Owner, Ct);
        await h.Ubt.AddRepoAsync("DM", @"C:\repos\sandbox", ChangeContext.Owner, Ct);
        var web = new NodeRef(NodeKinds.Container, "agents-hub:hub:web");
        var gh = new NodeRef(NodeKinds.System, "agents-hub:hub:gh");
        var blank = new NodeRef(NodeKinds.Component, "agents-hub:hub:blank");
        await WriteAsync(h, h.Personal, "parser:planned", "C:/repos/sandbox/tools/landscape/planned/agents-hub.json",
            [
                new EdgeDraft(gh, EdgeKinds.References, web, Attrs: """{"planned":true}"""),
                new EdgeDraft(gh, EdgeKinds.References, blank, Attrs: """{"planned":true}""")
            ],
            [
                new NodeAttrDraft(web, """{"c4":"container","planned":true,"projectKey":"agents-hub"}"""),
                new NodeAttrDraft(gh, """{"c4":"external","planned":true,"projectKey":"agents-hub"}"""),
                new NodeAttrDraft(blank, """{"planned":true,"projectKey":""}""")
            ]);
        h.Graph.SetAttrChars = 10;
        var set = await Service(h).ViewAsync(AtlasView.Project, Personal(h), null, Ct);
        Assert.True(set.AttrsCapped);
        Assert.Equal(["agents-hub"], set.Nodes.Single(n => n.Node.Ref == web).ProjectKeys);
        Assert.Equal(["agents-hub"], set.Nodes.Single(n => n.Node.Ref == gh).ProjectKeys);
        Assert.Equal("""{"projectKey":"agents-hub"}""", set.Nodes.Single(n => n.Node.Ref == web).Attrs.Single().Json);
        Assert.Equal(["DM"], set.Nodes.Single(n => n.Node.Ref == blank).ProjectKeys);
        h.Graph.SetAttrChars = GraphService.MaxSetAttrChars;
        Assert.Equal(["DM"],
            (await Service(h).ViewAsync(AtlasView.Project, Personal(h), null, Ct)).Nodes
            .Single(n => n.Node.Ref == blank).ProjectKeys);
    }

    private sealed class ListedJobs(params JobView[] jobs) : IHubJobs
    {
        public bool IsRunning => true;

        public Task<IReadOnlyList<JobView>> ListAsync(CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<JobView>>(jobs);
        }

        public Task<JobView> UpsertAsync(string name, string kind, string cron, string? argsJson, ChangeContext ctx,
            CancellationToken ct)
        {
            throw new NotSupportedException();
        }

        public Task<JobOutcome> RunNowAsync(string name, ChangeContext ctx, CancellationToken ct)
        {
            throw new NotSupportedException();
        }
    }
}
