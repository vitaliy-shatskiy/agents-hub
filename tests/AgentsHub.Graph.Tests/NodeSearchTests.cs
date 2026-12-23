using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Tests;

/// <summary>The store's reads for the Atlas: bounded, ordered and scoped by organisation.</summary>
public sealed class NodeSearchTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static async Task<GraphTestHost> SeedAsync()
    {
        var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal,
        [
            new NodeDraft(new NodeRef(NodeKinds.Decision, "/r@D84"), "D84"),
            new NodeDraft(new NodeRef(NodeKinds.Decision, "/r@D184"), "D184"),
            new NodeDraft(new NodeRef(NodeKinds.File, "/r/src/A/A.csproj"), "A.csproj"),
            new NodeDraft(new NodeRef(NodeKinds.SolutionProject, "/r/src/A/A.csproj"), "A"),
            new NodeDraft(new NodeRef(NodeKinds.File, "/r/src/A/x_y.cs"), "x_y.cs"),
            new NodeDraft(new NodeRef(NodeKinds.File, "/r/src/A/xzy.cs"), "xzy.cs"),
            new NodeDraft(new NodeRef(NodeKinds.File, "/r/src/AB/b.cs"), "b.cs"),
            new NodeDraft(new NodeRef(NodeKinds.Hook, "Stop:notify"), "notify"),
            new NodeDraft(new NodeRef(NodeKinds.HookVerb, "/r@tea hook end"), "tea hook end"),
            new NodeDraft(new NodeRef(NodeKinds.Skill, "100%"), "100%")
        ], ChangeContext.Hub, None);
        await h.Graph.UpsertNodesAsync(h.Work,
            [
                new NodeDraft(new NodeRef(NodeKinds.File, "/w/src/A/A.csproj"), "A.csproj"),
                new NodeDraft(new NodeRef(NodeKinds.Decision, "/w@D84"), "D84")
            ],
            ChangeContext.Hub, None);
        return h;
    }

    private static async Task<string[]> Find(GraphTestHost h, string text, int limit = 50, bool work = false)
    {
        return
        [
            .. (await h.Graph.FindNodesAsync(text, limit, work ? [h.Personal, h.Work] : [h.Personal], None)).Select(m =>
                $"{m.Node.Ref}{(m.ByKey ? "" : " (label)")}")
        ];
    }

    private static async Task<long> Id(GraphTestHost h, NodeRef r)
    {
        return (await h.Graph.NodeAsync(r, None))!.Id;
    }

    [Fact]
    public async Task FindNodes_KeyEndsAtASeparator_ThenLabels()
    {
        await using var h = await SeedAsync();
        Assert.Equal(["decision:/r@D84"], await Find(h, "D84")); // never /r@D184, never the work organisation's /w@D84
        Assert.Equal(["decision:/r@D84", "decision:/w@D84"], await Find(h, "D84", work: true));
        Assert.Equal(["decision:/r@D84"], await Find(h, "d84")); // ASCII case-insensitive
        Assert.Equal(["file:/r/src/A/A.csproj", "solution-project:/r/src/A/A.csproj"], await Find(h, "A.csproj"));
        Assert.Equal(["file:/r/src/A/A.csproj", "solution-project:/r/src/A/A.csproj"],
            await Find(h, "csproj")); // after a dot
        Assert.Equal(["hook:Stop:notify"], await Find(h, "notify")); // after a colon
        Assert.Equal(["hook-verb:/r@tea hook end"], await Find(h, "end")); // after a space
        Assert.Equal(["solution-project:/r/src/A/A.csproj (label)"], await Find(h, "A"));
        Assert.Equal(["file:/r/src/A/x_y.cs"], await Find(h, "x_y.cs")); // _ and % are literal
        Assert.Equal(["skill:100%"], await Find(h, "100%"));
        Assert.Empty(await Find(h, "src/A")); // a key's end, not its middle
        Assert.Equal(["file:/r/src/A/A.csproj"], await Find(h, "A.csproj", 1));
        Assert.Equal(["solution-project:/r/src/A/A.csproj"],
            (await h.Graph.FindNodesAsync("A.csproj", 1, [h.Personal], None, NodeKinds.SolutionProject)).Select(m =>
                m.Node.Ref.ToString())); // the kind before the limit
        Assert.Empty(await h.Graph.FindNodesAsync("D84", 5, [], None)); // no organisation, no node
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.FindNodesAsync("x", 5, [h.Personal], None, "nonsense"));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.FindNodesAsync("x", 0, [h.Personal], None));
        await Assert.ThrowsAsync<ArgumentException>(() => h.Graph.FindNodesAsync(" ", 5, [h.Personal], None));
    }

    [Fact]
    public async Task Adjacent_OneRowANode_ByKey_CutAndCountedInTheStore()
    {
        await using var h = await SeedAsync();
        NodeRef a = new(NodeKinds.SolutionProject, "/r/src/A/A.csproj"),
            d84 = new(NodeKinds.Decision, "/r@D84"),
            d184 = new(NodeKinds.Decision, "/r@D184");
        NodeRef x = new(NodeKinds.File, "/r/src/A/x_y.cs"), w = new(NodeKinds.File, "/w/src/A/A.csproj");
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", "/r/src/A/x_y.cs",
            [new EdgeDraft(x, EdgeKinds.Cites, d84), new EdgeDraft(x, EdgeKinds.Cites, d184)], ChangeContext.Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:u", "/r/src/A/x_y.cs",
            [new EdgeDraft(x, EdgeKinds.Cites, d84)], ChangeContext.Hub, None); // a second edge to D84
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", "/r/src/A/A.csproj",
            [new EdgeDraft(a, EdgeKinds.References, d84)], ChangeContext.Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:t", "/w/src/A/A.csproj",
            [new EdgeDraft(w, EdgeKinds.Cites, d84)], ChangeContext.Hub, None);
        long[] personal = [h.Personal], both = [h.Personal, h.Work];
        var (xId, d84Id) = (await Id(h, x), await Id(h, d84));
        var cited = await h.Graph.AdjacentAsync(xId, EdgeKinds.Cites, true, personal, 50, None);
        Assert.Equal(["/r@D184", "/r@D84"], cited.Nodes.Select(n => n.Ref.Key));
        Assert.Equal(2, cited.Total);
        var cut = await h.Graph.AdjacentAsync(xId, EdgeKinds.Cites, true, personal, 1, None);
        Assert.Equal(["/r@D184"], cut.Nodes.Select(n => n.Ref.Key));
        Assert.Equal(2, cut.Total);
        Assert.Equal(["/r/src/A/x_y.cs"],
            (await h.Graph.AdjacentAsync(d84Id, EdgeKinds.Cites, false, personal, 50, None)).Nodes
            .Select(n => n.Ref.Key));
        Assert.Equal(["/r/src/A/x_y.cs", "/w/src/A/A.csproj"],
            (await h.Graph.AdjacentAsync(d84Id, EdgeKinds.Cites, false, both, 50, None)).Nodes.Select(n => n.Ref.Key));
        Assert.Equal(0, (await h.Graph.AdjacentAsync(d84Id, EdgeKinds.Cites, false, [], 50, None)).Total);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", "/r/src/A/x_y.cs",
            [new EdgeDraft(x, EdgeKinds.Cites, d84)], ChangeContext.Hub, None);
        Assert.Equal(["/r@D84"],
            (await h.Graph.AdjacentAsync(xId, EdgeKinds.Cites, true, personal, 50, None)).Nodes
            .Select(n => n.Ref.Key)); // the removed edge is gone
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.AdjacentAsync(xId, "nonsense", true, personal, 5, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.AdjacentAsync(xId, EdgeKinds.Cites, true, personal, 201, None));
    }

    [Fact]
    public async Task Step_NewNodesOfALevel_EachWithItsFirstEdgesSource()
    {
        await using var h = await SeedAsync();
        NodeRef hook = new(NodeKinds.Hook, "Stop:notify"),
            s1 = new(NodeKinds.Script, "/r/a.js"),
            s2 = new(NodeKinds.Script, "/r/b.js"),
            s3 = new(NodeKinds.Script, "/w/c.js");
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", "/r/hooks.json",
            [new EdgeDraft(hook, EdgeKinds.Runs, s2), new EdgeDraft(hook, EdgeKinds.Runs, s1)], ChangeContext.Hub,
            None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", "/r/a.js",
            [new EdgeDraft(s1, EdgeKinds.Runs, s2), new EdgeDraft(s1, EdgeKinds.Runs, hook)], ChangeContext.Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:t", "/w/x.json", [new EdgeDraft(s1, EdgeKinds.Runs, s3)],
            ChangeContext.Hub, None);
        long[] personal = [h.Personal];
        var (hookId, s1Id, s2Id) = (await Id(h, hook), await Id(h, s1), await Id(h, s2));
        var first = await h.Graph.StepAsync([hookId], EdgeKinds.Runs, [hookId], personal, 50, None);
        Assert.Equal([("/r/a.js", hookId), ("/r/b.js", hookId)], first.Nodes.Select(r => (r.Node.Ref.Key, r.ViaId)));
        Assert.Equal(2, first.Total);
        var cut = await h.Graph.StepAsync([hookId], EdgeKinds.Runs, [hookId], personal, 1, None);
        Assert.Equal(["/r/a.js"], cut.Nodes.Select(r => r.Node.Ref.Key));
        Assert.Equal(2, cut.Total);
        Assert.Equal(0,
            (await h.Graph.StepAsync([s1Id, s2Id], EdgeKinds.Runs, [hookId, s1Id, s2Id], personal, 50, None))
            .Total); // all seen; the work script is not there
        var work = await h.Graph.StepAsync([s1Id, s2Id], EdgeKinds.Runs, [hookId, s1Id, s2Id], [h.Personal, h.Work], 50,
            None);
        Assert.Equal([("/w/c.js", s1Id)], work.Nodes.Select(r => (r.Node.Ref.Key, r.ViaId)));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.StepAsync([.. Enumerable.Range(1, 201).Select(i => (long)i)], EdgeKinds.Runs, [], personal, 5,
                None));
    }

    [Fact]
    public async Task Citations_OfAFileAFolderOrTheImplementers_MostCitedFirst()
    {
        await using var h = await SeedAsync();
        NodeRef d84 = new(NodeKinds.Decision, "/r@D84"),
            d184 = new(NodeKinds.Decision, "/r@D184"),
            wd = new(NodeKinds.Decision, "/w@D84");
        NodeRef x = new(NodeKinds.File, "/r/src/A/x_y.cs"),
            z = new(NodeKinds.File, "/r/src/A/xzy.cs"),
            b = new(NodeKinds.File, "/r/src/AB/b.cs");
        NodeRef skill = new(NodeKinds.Skill, "100%");
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", x.Key,
            [
                new EdgeDraft(x, EdgeKinds.Cites, d184), new EdgeDraft(x, EdgeKinds.Cites, d84),
                new EdgeDraft(x, EdgeKinds.Implements, skill)
            ],
            ChangeContext.Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", z.Key,
            [new EdgeDraft(z, EdgeKinds.Cites, d184), new EdgeDraft(z, EdgeKinds.Cites, wd)], ChangeContext.Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", b.Key, [new EdgeDraft(b, EdgeKinds.Cites, d84)],
            ChangeContext.Hub, None);
        long[] personal = [h.Personal];

        static (string, int, string)[] Rows(CitationPage p)
        {
            return [.. p.Cited.Select(c => (c.Node.Ref.Key, c.Files, c.FirstFile))];
        }

        var folder =
            await h.Graph.CitationsAsync(FileSet.Under("/r/src/A"), NodeKinds.Decision, personal, 50,
                None); // not /r/src/AB; the work decision is not there
        Assert.Equal((3, 2), (folder.Files, folder.Total));
        Assert.Equal([("/r@D184", 2, "/r/src/A/x_y.cs"), ("/r@D84", 1, "/r/src/A/x_y.cs")], Rows(folder));
        var repo = await h.Graph.CitationsAsync(FileSet.Under("/r/"), NodeKinds.Decision, personal, 1, None);
        Assert.Equal((4, 2), (repo.Files, repo.Total));
        Assert.Equal([("/r@D84", 2, "/r/src/A/x_y.cs")], Rows(repo)); // two files each: the shorter key first
        Assert.Equal(3,
            (await h.Graph.CitationsAsync(FileSet.Under("/r/src/A"), NodeKinds.Decision, [h.Personal, h.Work], 50,
                None)).Total);
        Assert.Equal(0,
            (await h.Graph.CitationsAsync(FileSet.Under("/r/src/x_"), NodeKinds.Decision, personal, 50, None))
            .Files); // _ is literal
        var one = await h.Graph.CitationsAsync(FileSet.Of(await Id(h, z)), NodeKinds.Decision, personal, 50, None);
        Assert.Equal(1, one.Files);
        Assert.Equal([("/r@D184", 1, "/r/src/A/xzy.cs")], Rows(one));
        var implementers = await h.Graph.CitationsAsync(FileSet.Implementing(await Id(h, skill)), NodeKinds.Decision,
            personal, 50, None);
        Assert.Equal(1, implementers.Files);
        Assert.Equal([("/r@D84", 1, "/r/src/A/x_y.cs"), ("/r@D184", 1, "/r/src/A/x_y.cs")], Rows(implementers));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.CitationsAsync(FileSet.Under("/r"), "nonsense", personal, 5, None));
    }
}
