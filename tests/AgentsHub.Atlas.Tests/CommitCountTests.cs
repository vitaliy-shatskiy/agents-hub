using System.Reflection;
using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Atlas.Tests;

/// <summary>The commit overlay over a fake commit history; the git read itself is pinned by <c>CommitHistoryTests</c>.</summary>
public sealed class CommitCountTests
{
    internal const string Repo = @"C:\work\tea";
    internal const string Key = "C:/work/tea";

    internal const string Moved = @"C:\work\tea-house";
    internal const string Coffee = @"C:\work\coffee";

    internal static readonly DateTimeOffset Noon = new(2026, 10, 10, 12, 0, 0, TimeSpan.Zero);

    private static readonly NodeRef Project = new(NodeKinds.SolutionProject, Key + "/src/Tea.Core/Tea.Core.csproj");
    private static readonly NodeRef Elsewhere = new(NodeKinds.SolutionProject, "C:/work/coffee/src/Bean/Bean.csproj");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static NodeRef PotNode => new(NodeKinds.File, Key + "/src/Tea.Core/Pot.cs");
    internal static NodeRef BeanNode => new(NodeKinds.File, "C:/work/coffee/src/Bean/Bean.cs");

    internal static DateTimeOffset Day(int october, int hour = 9)
    {
        return new DateTimeOffset(2026, 10, october, hour, 0, 0, TimeSpan.Zero);
    }

    internal static FakeCommitHistory History()
    {
        return new FakeCommitHistory
        {
            Repos =
            {
                [Repo] = new Dictionary<string, DateTimeOffset[]>(StringComparer.Ordinal)
                {
                    ["src/Tea.Core/Pot.cs"] = [Day(1), Day(3), Day(3, 15)],
                    ["src/Tea.Core/Cup.cs"] = [Day(5)],
                    ["README.md"] = [Day(2)],
                    ["old/Gone.cs"] = [new DateTimeOffset(2026, 8, 1, 9, 0, 0, TimeSpan.Zero)]
                }
            }
        };
    }

    internal static CommitCounts Counts(ICommitHistory? history, Clock clock, long org = 5)
    {
        return new CommitCounts(history, [new IndexRoot(Repo, org)], clock);
    }

    private static Task<IReadOnlyList<NodeRef>> ProjectsAsync(long org, CancellationToken ct)
    {
        return Task.FromResult<IReadOnlyList<NodeRef>>([Elsewhere, Project]);
    }

    internal static async Task<List<string>> RowsAsync(AtlasTestHost h, long org)
    {
        return
        [
            .. (await h.Graph.ParsedSetAsync([CommitCounts.Origin], null, [org], AtlasViews.NodeCap, 1, Ct)).Nodes
            .SelectMany(n => n.Attrs.Select(a => $"{n.Node.Ref.Kind} {n.Node.Ref.Key} {a.SourcePath} {a.Json}"))
            .Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public async Task Commits_FilesAndProjects_DatesNeverCounts()
    {
        var history = History();

        var (slots, notes) = await Counts(history, new Clock(Noon)).ReadAsync(ProjectsAsync, Ct);

        Assert.Empty(notes);
        var slot = Assert.Single(slots);
        Assert.Equal((5L, "parser:overlay-commits", "git:" + Key, 0, 0),
            (slot.OrgId, slot.Origin, slot.SourcePath, slot.Edges.Count, slot.Nodes.Count));
        Assert.Equal(new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.Zero),
            Assert.Single(history.Asked).Since);
        Assert.Equal(
        [
            $$"""file {{Key}}/README.md {"commitDays":["2026-10-02"],"lastCommitAt":"2026-10-02T09:00:00Z"}""",
            $$"""file {{Key}}/src/Tea.Core/Cup.cs {"commitDays":["2026-10-05"],"lastCommitAt":"2026-10-05T09:00:00Z"}""",
            $$"""file {{Key}}/src/Tea.Core/Pot.cs {"commitDays":["2026-10-01","2026-10-03"],"lastCommitAt":"2026-10-03T15:00:00Z"}""",
            $$"""solution-project {{Project.Key}} {"commitDays":["2026-10-01","2026-10-03","2026-10-05"],"lastCommitAt":"2026-10-05T09:00:00Z"}"""
        ], slot.Attrs!.Select(a => $"{a.Node.Kind} {a.Node.Key} {a.Json}").Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task Commits_GitMissing_NoteNoAttrs()
    {
        await using var h = await AtlasTestHost.CreateAsync();

        var run = await Counts(null, new Clock(Noon), h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.Equal((false, 0), (run.Wrote, run.Files));
        Assert.Contains("git is not configured", Assert.Single(run.Notes), StringComparison.Ordinal);
        Assert.Empty(await RowsAsync(h, h.Personal));
    }

    [Fact]
    public async Task Commits_NoNewCommit_NextDay_SameAttrs()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        var counts = Counts(History(), clock, h.Personal);

        var first = await counts.WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        var rows = await RowsAsync(h, h.Personal);
        clock.Now = Noon.AddHours(5);
        var sameDay = await counts.WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        clock.Now = Noon.AddDays(1);
        var nextDay = await counts.WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.Equal((true, 3), (first.Wrote, first.Files));
        Assert.Equal(3, rows.Count);
        Assert.Equal((false, false),
            (sameDay.Wrote, nextDay.Wrote));
        Assert.Equal(rows, await RowsAsync(h, h.Personal));
        clock.Now = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var later = await counts.WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        Assert.True(later.Wrote);
        Assert.DoesNotContain(await RowsAsync(h, h.Personal), r => r.Contains("2026-10-01", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Refresh_WritesTheCommitOverlay_AsAPushedSlotWouldBe()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        const string Origin = "parser:decision-citations";
        Assert.Contains(Origin, AtlasIngest.Origins);
        var pot = new NodeRef(NodeKinds.File, PathKeys.Canonical(Path.Combine(Repo, "src", "Tea.Core", "Pot.cs"))!);
        var pushed = new AtlasSlot(h.Personal, Origin, pot.Key,
            [new EdgeDraft(pot, EdgeKinds.Cites, new NodeRef(NodeKinds.Decision, "D175"))],
            [new NodeDraft(pot, "Pot.cs")]);
        await AtlasIngest.IngestAsync(h.Graph, new AtlasSnapshot([], [pushed], 1, [], [], [], HarnessOrgId: h.Personal),
            ChangeContext.Owner, Ct, true);

        await Counts(History(), new Clock(Noon), h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        var files = (await h.Graph.ParsedSetAsync([Origin, CommitCounts.Origin], [NodeKinds.File], [h.Personal],
            AtlasViews.NodeCap, 10, Ct)).Nodes;
        var node = Assert.Single(files, n => n.Node.Ref.Key.EndsWith("/Pot.cs", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(pot, node.Node.Ref);
        Assert.Equal("Pot.cs", node.Node.Label);
        var row = Assert.Single(node.Attrs);
        Assert.Equal(
            ("git:" + Key, """{"commitDays":["2026-10-01","2026-10-03"],"lastCommitAt":"2026-10-03T15:00:00Z"}"""),
            (row.SourcePath, row.Json));
        Assert.Equal(3, files.Count);
        await AtlasIngest.IngestAsync(h.Graph, new AtlasSnapshot([], [], 0, [], [], [], HarnessOrgId: h.Personal),
            ChangeContext.Owner, Ct, true);
        Assert.Equal(3, (await RowsAsync(h, h.Personal)).Count);
    }

    [Fact]
    public async Task Push_HubOriginSlot_Refused()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var slot = Assert.Single((await Counts(History(), new Clock(Noon), h.Personal).ReadAsync(null, Ct)).Slots);
        var snapshot = new AtlasSnapshot([], [slot], 0, [], [], [], HarnessOrgId: h.Personal);

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            AtlasIngest.IngestAsync(h.Graph, snapshot, ChangeContext.Owner, Ct, true));

        Assert.Contains("parser:overlay-commits", refused.Message, StringComparison.Ordinal);
        Assert.Empty(await RowsAsync(h, h.Personal));
    }

    [Fact]
    public async Task Push_CatchUp_KeepsHubOriginSlots()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await Counts(History(), new Clock(Noon), h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        var rows = await RowsAsync(h, h.Personal);
        var (hook, script) = (new NodeRef(NodeKinds.Hook, "Stop:x"), new NodeRef(NodeKinds.Script, "/t/x.js"));

        AtlasSnapshot Push(string source)
        {
            return new AtlasSnapshot([],
                [
                    new AtlasSlot(h.Personal, "parser:settings-hooks", source,
                        [new EdgeDraft(hook, EdgeKinds.Runs, script)], [])
                ], 1, [], [], [],
                HarnessOrgId: h.Personal);
        }

        await AtlasIngest.IngestAsync(h.Graph, Push("/t/a.json"), ChangeContext.Owner, Ct, true);
        var second = await AtlasIngest.IngestAsync(h.Graph, Push("/t/b.json"), ChangeContext.Owner, Ct, true);

        Assert.Equal(1, second.Dropped);
        Assert.Equal(3, rows.Count);
        Assert.Equal(rows, await RowsAsync(h, h.Personal));
    }

    [Fact]
    public async Task Refresh_NotConfiguredToReadTheAtlas_StillWritesCommits()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var counts = Counts(History(), new Clock(Noon), h.Personal);

        var outcome = await AtlasRefreshJob.CommitsOnlyAsync(counts, h.Graph, h.Generations,
            "skipped: this hub reads no Atlas sources itself", Ct);
        var again = await AtlasRefreshJob.CommitsOnlyAsync(counts, h.Graph, h.Generations,
            "skipped: this hub reads no Atlas sources itself", Ct);

        Assert.True(outcome.Ok);
        Assert.Equal("skipped: this hub reads no Atlas sources itself; commit overlay: 3 files", outcome.Detail);
        Assert.Equal(outcome.Detail, again.Detail);
        Assert.Equal(3, (await RowsAsync(h, h.Personal)).Count);
        var generation = Assert.Single((await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items);
        Assert.Equal("refresh", generation.By);
    }

    [Fact]
    public async Task Commits_ARepositoryGitCannotRead_NoteItsRowsStay()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var history = History();
        var counts = Counts(history, new Clock(Noon), h.Personal);
        await counts.WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        var rows = await RowsAsync(h, h.Personal);
        history.Broken.Add(Repo);

        var run = await counts.WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.False(run.Wrote);
        Assert.Equal(
            $"commit overlay: {Key}: git could not read the repository {Repo}; its commit dates stay as they were",
            Assert.Single(run.Notes));
        Assert.Equal(3, rows.Count);
        Assert.Equal(rows, await RowsAsync(h, h.Personal));
    }

    /// <summary>The hub is the overlay's only writer, so it retires its own slots: a push's catch-up never sees a hub origin.</summary>
    [Fact]
    public async Task Overlay_ARepositoryThatLeftTheConfiguration_ItsRowsGo()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        var first = await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        Assert.Equal(3, (await RowsAsync(h, h.Personal)).Count);
        IndexRoot[] remaining = [new(@"C:\work\coffee", h.Personal)];

        var run = await new CommitCounts(History(), remaining, clock).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        var again = await new CommitCounts(History(), remaining, clock).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.True(first.Wrote);
        Assert.Empty(await RowsAsync(h, h.Personal));
        Assert.Equal((true, 0), (run.Wrote, run.Files));
        Assert.Equal([h.Personal], run.Orgs);
        Assert.Equal(2, run.Notes.Count);
        Assert.Equal($"commit overlay: {Key}: no longer a configured repository; its commit dates are removed",
            run.Notes[1]);
        Assert.Equal((false, 1), (again.Wrote, again.Notes.Count));
    }

    [Fact]
    public async Task Overlay_ProjectNodesPastTheCap_SaysTheOrganisation()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var capped = DispatchProxy.Create<IGraphService, CappedGraph>();
        ((CappedGraph)capped).Inner = h.Graph;

        var run = await Counts(History(), new Clock(Noon), h.Personal).WriteAsync(capped, ChangeContext.Hub, Ct);

        Assert.Equal(
        [
            $"commit overlay: organisation {h.Personal} holds over {AtlasViews.NodeCap} project nodes; the projects past that get no merged commit dates"
        ], run.Notes);
        Assert.Equal(3, run.Files);
    }

    [Fact]
    public async Task Overlay_TheTreeListingCut_SaysTheFilesWereNotFilteredByTheTree()
    {
        var history = History();
        history.TreeCut = true;

        var (slots, notes) = await Counts(history, new Clock(Noon)).ReadAsync(null, Ct);

        Assert.Equal(3, Assert.Single(slots).Attrs!.Count);
        Assert.Equal(
        [
            $"commit overlay: {Key}: the tree of HEAD lists over 200000 lines; the committed files were not checked against it (a deleted or renamed file of the window may be among them)"
        ], notes);
    }

    [Fact]
    public async Task Overlay_NoRepositoryConfigured_RetiresNothing_AndSaysSo()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        var run = await new CommitCounts(History(), [], clock).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.Equal(3, (await RowsAsync(h, h.Personal)).Count);
        Assert.Equal((false, 0), (run.Wrote, run.Files));
        Assert.Equal(
        [
            $"commit overlay: no repository is configured: nothing is retired; the stored commit dates of {Key} stay as they were"
        ], run.Notes);
    }

    [Fact]
    public async Task Overlay_ARepositoryLeftOutOfTheSetup_RetiresNothing_AndSaysSo()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        var history = History();
        history.Repos[Moved] = history.Repos[Repo];
        await Counts(history, clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        const string LeftOut =
            "commit overlay: C:\\work\\tea: organisation Nobody is not in the hub; the repository is left out";

        var run =
            await new CommitCounts(history, [new IndexRoot(Moved, h.Personal)], clock, [LeftOut], 1).WriteAsync(h.Graph,
                ChangeContext.Hub, Ct);

        var rows = await RowsAsync(h, h.Personal);
        Assert.Equal(6, rows.Count);
        Assert.Equal(
        [
            LeftOut,
            $"commit overlay: a configured repository was left out: nothing is retired; the stored commit dates of {Key} stay as they were"
        ], run.Notes);
    }

    [Fact]
    public async Task Overlay_ARepositoryRenamed_TheOldFoldersRowsGo_TheNewOnesAreWritten()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        var history = History();
        history.Repos[Moved] = history.Repos[Repo];
        await Counts(history, clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        var run = await new CommitCounts(history, [new IndexRoot(Moved, h.Personal)], clock).WriteAsync(h.Graph,
            ChangeContext.Hub, Ct);

        var rows = await RowsAsync(h, h.Personal);
        Assert.Equal((true, 3, 3), (run.Wrote, run.Files, rows.Count));
        Assert.All(rows,
            r => Assert.Contains(" git:C:/work/tea-house ", r,
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task Overlay_AConfiguredRepositoryGitCannotRead_IsNotRetired()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        var history = History();
        history.Repos[Moved] = history.Repos[Repo];
        IReadOnlyList<IndexRoot> both = [new(Repo, h.Personal), new(Moved, h.Personal)];
        await new CommitCounts(history, both, clock).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        var rows = await RowsAsync(h, h.Personal);
        history.Broken.Add(Repo);

        var run = await new CommitCounts(history, both, clock).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.False(run.Wrote);
        Assert.Equal(6, rows.Count);
        Assert.Equal(rows, await RowsAsync(h, h.Personal));
        Assert.Contains("its commit dates stay as they were", Assert.Single(run.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Overlay_ASetupNoteThatLeavesNoRepositoryOut_StillRetires()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        var history = History();
        history.Repos[Moved] = history.Repos[Repo];
        await Counts(history, clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        const string Note = "commit overlay: a note of the setup that leaves no repository out";

        var run = await new CommitCounts(history, [new IndexRoot(Moved, h.Personal)], clock, [Note]).WriteAsync(h.Graph,
            ChangeContext.Hub, Ct);

        var rows = await RowsAsync(h, h.Personal);
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Contains(" git:C:/work/tea-house ", r, StringComparison.Ordinal));
        Assert.Equal([Note, $"commit overlay: {Key}: no longer a configured repository; its commit dates are removed"],
            run.Notes);
    }

    /// <summary>
    /// The overlay's file key (<c>&lt;repository key&gt;/&lt;git path&gt;</c>) equals the C4 parser's key to the character, over a mixed-case repository whose root is configured upper-cased with backslashes.
    /// </summary>
    [Fact]
    public async Task Overlay_FileKeys_AreTheC4ParsersFileKeys()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Heat-" + Guid.NewGuid().ToString("N")[..8], "Tea-Repo");
        var core = Directory.CreateDirectory(Path.Combine(dir, "src", "Tea.Core", "Brewing")).Parent!.FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(core, "Tea.Core.csproj"), """<Project Sdk="Microsoft.NET.Sdk" />""", Ct);
            await File.WriteAllTextAsync(Path.Combine(core, "Program.cs"),
                "namespace Tea.Core;\n\nstatic class Program\n{\n    static void Main(string[] args)\n    {\n"
                + "        var builder = WebApplication.CreateBuilder(args);\n        builder.Services.AddSingleton<Kettle>();\n        builder.Services.AddSingleton<Infuser>();\n"
                + "        builder.Build().Run();\n    }\n}\n", Ct);
            await File.WriteAllTextAsync(Path.Combine(core, "Kettle.cs"),
                "namespace Tea.Core;\n\npublic sealed class Kettle\n{\n}\n", Ct);
            await File.WriteAllTextAsync(Path.Combine(core, "Brewing", "Infuser.cs"),
                "namespace Tea.Core.Brewing;\n\npublic sealed class Infuser\n{\n}\n", Ct);
            var root = TextRefScan.NormalizePath(dir)!;
            var setup = new ProjectSetup(new ProjectOptions([root], ["tests"]));
            _ = setup.Refresh();
            var c4 = new C4Parser(setup);
            var declared = Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
                .Select(f => TextRefScan.NormalizePath(f)!).Where(c4.Accepts)
                .SelectMany(f => c4.Parse(new ParseInput(f, File.ReadAllText(f), 1, RepoPath: root)).Edges)
                .Where(e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal) &&
                            string.Equals(e.From.Kind, NodeKinds.File, StringComparison.Ordinal) &&
                            string.Equals(e.To.Kind, NodeKinds.Component, StringComparison.Ordinal))
                .Select(e => e.From.Key).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            Assert.Equal([root + "/src/Tea.Core/Brewing/Infuser.cs", root + "/src/Tea.Core/Kettle.cs"], declared);
            var configured = dir.ToUpperInvariant();
            var history = new FakeCommitHistory();
            history.Repos[configured] = new Dictionary<string, DateTimeOffset[]>(StringComparer.Ordinal)
            { ["src/Tea.Core/Kettle.cs"] = [Day(5)], ["src/Tea.Core/Brewing/Infuser.cs"] = [Day(6)] };

            var (slots, notes) =
                await new CommitCounts(history, [new IndexRoot(configured, 5)], new Clock(Noon)).ReadAsync(null, Ct);

            Assert.Empty(notes);
            Assert.Equal(declared, Assert.Single(slots).Attrs!.Select(a => a.Node.Key).Order(StringComparer.Ordinal),
                StringComparer.Ordinal);
        }
        finally
        {
            TempDirs.DeleteTree(Path.GetDirectoryName(dir)!);
        }
    }

    [Fact]
    public void Origin_IsTheHubsOwn_NeverAPushs()
    {
        Assert.Equal(CommitCounts.Origin, Assert.Single(AtlasIngest.HubOrigins));
        Assert.DoesNotContain(CommitCounts.Origin, AtlasIngest.Origins);
    }

    internal sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow()
        {
            return Now;
        }
    }
}
