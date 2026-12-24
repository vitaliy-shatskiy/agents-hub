using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Ubt.Domain;
using static AgentsHub.Atlas.Tests.CommitCountTests;

namespace AgentsHub.Atlas.Tests;

public sealed class CommitOverlayOrganisationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Overlay_TwoOrganisations_EachGetsItsRows()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var history = History();
        history.Repos[Moved] = history.Repos[CommitCountTests.Repo];

        var run = await new CommitCounts(history, [new IndexRoot(CommitCountTests.Repo, h.Personal), new IndexRoot(Moved, h.Work)],
            new Clock(Noon)).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.Equal((true, 6), (run.Wrote, run.Files));
        Assert.Equal([h.Personal, h.Work], run.Orgs.Order());
        Assert.Equal((3, 3), ((await RowsAsync(h, h.Personal)).Count, (await RowsAsync(h, h.Work)).Count));
    }

    [Fact]
    public async Task Overlay_ARepositoryMovedToAnotherOrganisation_TheNewOneGetsTheRows()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        var first = await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        Assert.Equal((true, 3, 3), (first.Wrote, first.Files, (await RowsAsync(h, h.Personal)).Count));

        var run = await Counts(History(), clock, h.Work).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.Equal((true, 3, 3), (run.Wrote, run.Files, (await RowsAsync(h, h.Work)).Count));
        Assert.Empty(await RowsAsync(h, h.Personal));
        var again = await Counts(History(), clock, h.Work).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        Assert.False(again.Wrote);
    }

    /// <summary>Rows on work nodes stay work-class; <c>SlotOrgId</c> tells which organisation's slot wrote each row.</summary>
    [Fact]
    public async Task Overlay_ARepositoryMovedBackFromWork_TheRowsComeBack()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        await Counts(History(), clock, h.Work).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        var back = await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.Equal((true, 3, 3), (back.Wrote, back.Files, (await RowsAsync(h, h.Personal)).Count));
        Assert.Empty(await RowsAsync(h, h.Work));
    }

    [Fact]
    public async Task Overlay_ARepositoryMovedBackFromWork_AnotherWorkRepositoryStays()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        var history = History();
        history.Repos[Coffee] = new Dictionary<string, DateTimeOffset[]>(StringComparer.Ordinal)
        {
            ["src/Bean/Bean.cs"] = [Day(4)]
        };

        await Both(h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        var coffee = await RowsAsync(h, h.Work);
        await Both(h.Work).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        var back = await Both(h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.True(back.Wrote);
        Assert.Equal(3, (await RowsAsync(h, h.Personal)).Count);
        Assert.NotEmpty(coffee);
        Assert.All(coffee, r => Assert.Contains(" git:C:/work/coffee ", r, StringComparison.Ordinal));
        Assert.Equal(coffee, await RowsAsync(h, h.Work));
        Assert.Equal(h.Work, (await h.Graph.NodeAsync(BeanNode, Ct))!.OrgId);
        return;

        CommitCounts Both(long teaOrg)
        {
            return new CommitCounts(history, [new IndexRoot(CommitCountTests.Repo, teaOrg), new IndexRoot(Coffee, h.Work)], clock);
        }
    }

    [Fact]
    public async Task Overlay_ARepositoryMovedBackFromWork_NoWorkNodeReachableFromPersonal()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        var decision = new NodeRef(NodeKinds.Decision, "D900");
        await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        await Counts(History(), clock, h.Work).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:decision-citations", "C:/acme/notes.md",
            [new EdgeDraft(PotNode, EdgeKinds.Cites, decision)], ChangeContext.Hub, Ct);

        var back = await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.True(back.Wrote);
        Assert.Equal((h.Work, h.Work, h.Personal),
            ((await h.Graph.NodeAsync(PotNode, Ct))!.OrgId, (await h.Graph.NodeAsync(decision, Ct))!.OrgId,
                (await h.Graph.NodeAsync(new NodeRef(NodeKinds.File, Key + "/src/Tea.Core/Cup.cs"), Ct))!.OrgId));
        var personal = await h.Graph.ParsedSetAsync(["parser:decision-citations", CommitCounts.Origin], null,
            [h.Personal], AtlasViews.NodeCap, 10, Ct);
        Assert.Empty(personal.Edges);
        Assert.DoesNotContain(personal.Nodes, n => n.Node.Ref == PotNode || n.Node.Ref == decision);
        Assert.Equal(2, (await RowsAsync(h, h.Personal)).Count);
    }

    [Fact]
    public async Task Overlay_ARepositoryMovedBetweenTwoPersonalOrganisations_AndBack()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var home = await h.Ubt.CreateOrgAsync("Home", DataClass.Personal, ChangeContext.Owner, Ct);
        var clock = new Clock(Noon);
        await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        var there = await Counts(History(), clock, home).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        var rowsThere = ((await RowsAsync(h, home)).Count, (await RowsAsync(h, h.Personal)).Count);
        var back = await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.Equal((true, 3, 0), (there.Wrote, rowsThere.Item1, rowsThere.Item2));
        Assert.Equal((true, 3, 0),
            (back.Wrote, (await RowsAsync(h, h.Personal)).Count, (await RowsAsync(h, home)).Count));
    }

    [Fact]
    public async Task Overlay_ARepositoryMoved_ANodeAnotherSlotNames_StaysWithThatSlot()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var clock = new Clock(Noon);
        await Counts(History(), clock, h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:decision-citations", "C:/work/notes.md",
            [new EdgeDraft(PotNode, EdgeKinds.Cites, new NodeRef(NodeKinds.Decision, "D175"))],
            ChangeContext.Hub, Ct);

        var run = await Counts(History(), clock, h.Work).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.True(run.Wrote);
        Assert.Equal(h.Personal, (await h.Graph.NodeAsync(PotNode, Ct))!.OrgId);
        Assert.Equal(h.Work,
            (await h.Graph.NodeAsync(new NodeRef(NodeKinds.File, Key + "/src/Tea.Core/Cup.cs"), Ct))!.OrgId);
        Assert.Equal(2,
            (await RowsAsync(h, h.Work))
            .Count);
        Assert.Single((await h.Graph.ParsedSetAsync(["parser:decision-citations"], null, [h.Personal],
            AtlasViews.NodeCap, 10, Ct)).Edges);
    }

    [Fact]
    public async Task Overlay_AWorkNodeNamedFirstByAPersonalRepository_StaysWork()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(PotNode, "Pot.cs")], ChangeContext.Owner, Ct);

        await Counts(History(), new Clock(Noon), h.Personal).WriteAsync(h.Graph, ChangeContext.Hub, Ct);

        Assert.Equal(h.Work, (await h.Graph.NodeAsync(PotNode, Ct))!.OrgId);
        Assert.Equal(2, (await RowsAsync(h, h.Personal)).Count);
    }
}
