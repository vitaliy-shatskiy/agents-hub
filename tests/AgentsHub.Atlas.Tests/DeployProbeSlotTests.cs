using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Atlas.Probe;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using Xunit.Sdk;

namespace AgentsHub.Atlas.Tests;

/// <summary>The probe's slot of a push and the per-view counts of a snapshot (<c>--json-counts</c>), over temp repositories and a fake machine, never the real one.</summary>
public sealed class DeployProbeSlotTests : IDisposable
{
    private static readonly string Deploy = Path.Combine(RepoRoot.Find(), "tests", "AgentsHub.Graph.Tests", "Fixtures",
        "project", "repo", "deploy");

    private static readonly NodeRef Service = new(NodeKinds.Service, "Cafe");

    private readonly string _tmp = Directory.CreateTempSubdirectory("aghub-probe-slot-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    private string Repo(string name, bool script = true)
    {
        var repo = Path.Combine(_tmp, name);
        Directory.CreateDirectory(Path.Combine(repo, "deploy"));
        File.WriteAllText(Path.Combine(repo, "README.md"), "# " + name + "\n");
        if (script)
            foreach (var file in new[] { "install-service.ps1", "_common.ps1" })
                File.Copy(Path.Combine(Deploy, file), Path.Combine(repo, "deploy", file));
        return repo;
    }

    private AtlasSources Sources(string? install, params (string Path, long Org)[] repos)
    {
        return new AtlasSources(new AtlasOptions(new HarnessOptions(Path.Combine(_tmp, "home")),
            new ProjectOptions(InstallScript: install, PipeSetting: "Cafe__PipeName"), 3,
            [.. repos.Select(r => new IndexRoot(r.Path, r.Org))]));
    }

    [Fact]
    public async Task Slot_OneAttributeOnlySlot_InTheRepositorysOrganisation_OnTheNodesTheScriptDeclares()
    {
        var sources = Sources("deploy/install-service.ps1", (Repo("cafe"), 5));
        var snapshot = AtlasSnapshot.Build(sources, TestContext.Current.CancellationToken);

        var (slot, notes) = await DeployProbeSlot.BuildAsync(sources, snapshot, new Machine(true),
            TestContext.Current.CancellationToken);

        Assert.Empty(notes);
        Assert.NotNull(slot);
        Assert.Equal((5L, "parser:deploy-probe", "probe:PC1", 0, 0, false),
            (slot.OrgId, slot.Origin, slot.SourcePath, slot.Edges.Count, slot.Nodes.Count, slot.Keep));
        var declared = Assert.Single(snapshot.Slots,
            s => s.Origin == "parser:deploy-script" && s.Attrs is { Count: > 0 });
        // the probe speaks of exactly the nodes the script's slot declares, under the same keys
        Assert.Equal(declared.Attrs!.Select(a => $"{a.Node.Kind} {a.Node.Key}").Order(StringComparer.Ordinal).ToList(),
            slot.Attrs!.Select(a => $"{a.Node.Kind} {a.Node.Key}").Order(StringComparer.Ordinal).ToList());
        using var row = JsonDocument.Parse(slot.Attrs!.Single(a => a.Node == Service).Json);
        Assert.Equal("installed, running", row.RootElement.GetProperty("observed").GetProperty("name").GetString());
        Assert.Contains(DeployProbe.Origin, AtlasIngest.Origins);
    }

    [Fact]
    public async Task Slot_NoInstallScriptNamed_OrNoneInTheRepository_NoSlot()
    {
        var none = Sources(null, (Repo("cafe"), 5));
        var absent = Sources("deploy/install-service.ps1", (Repo("bare", false), 5));

        var a = await DeployProbeSlot.BuildAsync(none, AtlasSnapshot.Build(none, TestContext.Current.CancellationToken),
            new Machine(true), TestContext.Current.CancellationToken);
        var b = await DeployProbeSlot.BuildAsync(absent,
            AtlasSnapshot.Build(absent, TestContext.Current.CancellationToken), new Machine(true),
            TestContext.Current.CancellationToken);

        Assert.Equal((null, 0), (a.Slot, a.Notes.Count));
        Assert.Equal((null, 0), (b.Slot, b.Notes.Count));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Slot_ASecondRepositoryWithTheScript_IsSaid_NotProbed_WhateverOrderTheTreesComeIn(bool reversed)
    {
        (string Path, long Org)[] repos = [(Repo("a-cafe"), 5), (Repo("b-cafe"), 9)];
        var sources = Sources("deploy/install-service.ps1", reversed ? [repos[1], repos[0]] : repos);
        var snapshot = AtlasSnapshot.Build(sources, TestContext.Current.CancellationToken);

        var (slot, notes) = await DeployProbeSlot.BuildAsync(sources, snapshot, new Machine(false),
            TestContext.Current.CancellationToken);

        Assert.Equal(5L, slot?.OrgId);
        var note = Assert.Single(notes);
        Assert.Contains("b-cafe/deploy/install-service.ps1: not probed", note, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The C# order of the Deployment view's origins is read against the line in web/packages/core/src/atlas/views.ts, so the two cannot drift apart unseen.</summary>
    [Fact]
    public void DeploymentOrigins_TheProbeFirst_AsTheSitesListHasThem()
    {
        var ts = File.ReadAllText(Path.Combine(RepoRoot.Find(), "web", "packages", "core", "src", "atlas", "views.ts"));
        var line = Regex.Match(ts, @"^\s*deployment:\s*\[(?<list>[^\]]+)\],", RegexOptions.Multiline);
        Assert.True(line.Success, "views.ts no longer lists the deployment origins on one line");
        var site = line.Groups["list"].Value
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(item =>
                item == "probeOrigin"
                    ? DeployProbe.Origin
                    : Regex.Match(item, @"^P\(""(?<name>[\w-]+)""\)$") is { Success: true } p
                        ? "parser:" + p.Groups["name"].Value
                        : throw new XunitException($"views.ts: an origin this test cannot read: {item}")).ToList();

        Assert.Equal(["parser:deploy-probe", "parser:deploy-script"], site);
        Assert.Equal(site, AtlasViews.Def(AtlasView.Deployment).Origins);
    }

    private static AtlasSnapshot Hand(bool reversed)
    {
        var orders = new NodeRef(NodeKinds.Table, "cafe_Order");
        var items = new NodeRef(NodeKinds.Table, "cafe_Item");
        var file = new NodeRef(NodeKinds.File, "/r/Model.cs");
        var stop = new NodeRef(NodeKinds.Hook, "Stop:b");
        var early = new NodeRef(NodeKinds.Hook, "Stop:a");
        var task = new NodeRef("task", "DM-1");
        List<AtlasSlot> slots =
        [
            new(1, "parser:ef-model", "/r/Model.cs",
                [
                    new EdgeDraft(items, EdgeKinds.References, orders),
                    new EdgeDraft(items, EdgeKinds.References, orders, 1, 9),
                    new EdgeDraft(file, EdgeKinds.Implements, orders),
                    new EdgeDraft(task, EdgeKinds.References, orders),
                    new EdgeDraft(new NodeRef(NodeKinds.File, "/r/Context.cs"), EdgeKinds.References, file)
                ],
                [],
                Attrs:
                [
                    new NodeAttrDraft(orders,
                        """{"columns":[{"name":"Id","type":"int","key":"pk"},{"name":"At","type":"text"}],"indexes":[{"columns":["At"],"unique":false}]}"""),
                    new NodeAttrDraft(items,
                        """{"columns":[{"name":"Id","type":"int","key":"pk"},{"name":"OrderId","type":"int","key":"fk"}],"indexes":[]}""")
                ]),
            new(1, "parser:deploy-script", "/r/deploy/install.ps1",
                [new EdgeDraft(new NodeRef(NodeKinds.File, "/r/deploy/install.ps1"), EdgeKinds.Implements, Service)],
                [],
                Attrs:
                [
                    new NodeAttrDraft(Service, """{"state":"declared"}"""),
                    new NodeAttrDraft(new NodeRef(NodeKinds.Account, "CafeSvc"), """{"state":"declared"}""")
                ]),
            new(1, "parser:deploy-probe", "probe:PC1", [], [],
                Attrs: [new NodeAttrDraft(Service, """{"state":"mismatch"}""")]),
            new(1, "parser:settings-hooks", "/h/settings.json", [], [],
                Attrs:
                [
                    new NodeAttrDraft(stop, """{"event":"Stop","order":2}"""),
                    new NodeAttrDraft(early, """{"event":"Stop","order":1}""")
                ])
        ];
        if (reversed)
            slots.Reverse();
        return new AtlasSnapshot([], slots, 3, [], [], []);
    }

    [Fact]
    public void Counts_PerView_TheViewsKindsOnly_OneEdgePerEnds_TheProbesStateOverTheScripts_HooksInTheirOrder()
    {
        using var doc = JsonDocument.Parse(AtlasViewCounts.Json(Hand(false)));
        var views = doc.RootElement.GetProperty("views");

        Assert.Equal(["data-model", "decisions", "deployment", "dynamic", "hooks", "landscape", "matrix", "project"],
            views.EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            """{"nodes":{"file":2,"table":2},"edges":{"implements":1,"references":2},"tables":2,"columns":4,"keys":2,"indexes":1,"references":1,"foreignKeys":0,"softReferences":0}""",
            views.GetProperty("data-model").GetRawText().ReplaceLineEndings("")
                .Replace(" ", "", StringComparison.Ordinal));
        Assert.Equal("""{"declared":1,"mismatch":1}""",
            views.GetProperty("deployment").GetProperty("byState").GetRawText().ReplaceLineEndings("")
                .Replace(" ", "", StringComparison.Ordinal));
        Assert.Equal("""{"Stop":["Stop:a","Stop:b"]}""",
            views.GetProperty("hooks").GetProperty("perEvent").GetRawText().ReplaceLineEndings("")
                .Replace(" ", "", StringComparison.Ordinal));
        Assert.Equal("{}",
            views.GetProperty("matrix").GetProperty("nodes").GetRawText().ReplaceLineEndings("")
                .Replace(" ", "", StringComparison.Ordinal));
    }

    [Fact]
    public void Counts_TheSlotsInAnotherOrder_TheSameText()
    {
        Assert.Equal(AtlasViewCounts.Json(Hand(false)), AtlasViewCounts.Json(Hand(true)));
    }

    private sealed class Machine(bool installed) : IDeployMachine
    {
        public string Name => "PC1";

        public string Expand(string path)
        {
            return path.Replace("%ProgramData%", @"C:\ProgramData", StringComparison.OrdinalIgnoreCase);
        }

        public Task<ProbedService?> ServiceAsync(string name, CancellationToken ct)
        {
            return Task.FromResult(installed
                ? new ProbedService("Cafe", "auto", false, @".\CafeSvc", @"""C:\ProgramData\Cafe\bin\Cafe.Core.exe""",
                    "RUNNING", ["Cafe__PipeName=cafe"])
                : null);
        }

        public Task<string?> FailureAsync(string name, CancellationToken ct)
        {
            return Task.FromResult<string?>(null);
        }

        public ProbedPath? Path(string path)
        {
            return null;
        }

        public bool? Pipe(string name)
        {
            return installed ? true : null;
        }

        public ProbedAccount? Account(string name)
        {
            return null;
        }

        public IReadOnlyList<string>? Versions(string directory)
        {
            return null;
        }
    }
}