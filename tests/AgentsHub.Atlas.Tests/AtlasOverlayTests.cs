using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Atlas.Tests;

public sealed class AtlasOverlayTests
{
    private const string C4 = "parser:c4";
    private const string Git = "git:C:/r";

    // ---- commit-count overlay rows: a view shows them on its own nodes and adds none

    private const string ServiceFile = "C:/r/src/Cafe/OrderService.cs";
    private const string PartFile = "C:/r/src/Cafe/OrderService.Part.cs";
    private const string StoreFile = "C:/r/src/Cafe/OrderStore.cs";

    private static readonly AdmitNodes All = (nodes, _) =>
        Task.FromResult<IReadOnlySet<long>>(nodes.Select(n => n.Id).ToHashSet());

    private static readonly NodeRef Busy = new(NodeKinds.Component, "Cafe.Orders.OrderService");
    private static readonly NodeRef Quiet = new(NodeKinds.Component, "Cafe.Orders.OrderStore");
    private static readonly NodeRef Project = new(NodeKinds.SolutionProject, "C:/r/src/Cafe/Cafe.csproj");
    private static readonly NodeRef Stray = new(NodeKinds.File, "C:/r/src/Cafe/Unlisted.cs");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AtlasScope Scope(params long[] orgs)
    {
        return new AtlasScope(orgs, All, "test");
    }

    private static AtlasService Service(AtlasTestHost h)
    {
        return new AtlasService(h.Graph, h.Ubt, h.Generations, new AtlasViewOptions(Time: h.Db.Time));
    }

    private static string Days(params string[] days)
    {
        return
            $$"""{"commitDays":[{{string.Join(",", days.Select(d => $"\"{d}\""))}}],"lastCommitAt":"{{days[^1]}}T09:00:00Z"}""";
    }

    private static async Task WriteProjectAsync(AtlasTestHost h)
    {
        await h.Graph.ReplaceEdgesAsync(h.Personal, C4, "C:/r/src/Cafe/Orders.cs",
            [new EdgeDraft(Busy, EdgeKinds.References, Quiet)], null,
            [
                new NodeAttrDraft(Busy, """{"namespace":"Cafe.Orders"}"""),
                new NodeAttrDraft(Quiet, """{"namespace":"Cafe.Orders"}""")
            ], ChangeContext.Owner, Ct);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:csproj", "C:/r/src/Cafe/Cafe.csproj", [], null,
            [new NodeAttrDraft(Project, """{"test":false}""")],
            ChangeContext.Owner, Ct);
    }

    private static Task<EdgeDiff> WriteOverlayAsync(AtlasTestHost h, params NodeAttrDraft[] rows)
    {
        return h.Graph.ReplaceEdgesAsync(h.Personal, CommitCounts.Origin, Git, [], null, rows, ChangeContext.Owner, Ct);
    }

    private static IReadOnlyList<GraphNodeAttrView> Overlay(AtlasSet set, NodeRef node)
    {
        return [.. set.Nodes.Single(n => n.Node.Ref == node).Attrs.Where(a => a.Origin == CommitCounts.Origin)];
    }

    private static string Shape(AtlasSet set)
    {
        return string.Join(" ",
                   set.Nodes.Select(n => $"{n.Node.Ref.Kind}:{n.Node.Ref.Key}@{n.SourcePath}")
                       .Order(StringComparer.Ordinal))
               + $" | {set.Edges.Count} edges of {set.EdgesTotal} | " + string.Join(", ",
                   AtlasViews.Units(set.View, AtlasViews.InputsOf(set)).Select(u => $"{u.Count} {u.Unit}"));
    }

    [Fact]
    public async Task ProjectView_CarriesTheOverlayRowsOfItsOwnNodes_NoNodeAdded_CountsUnchanged()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteProjectAsync(h);
        var before = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), null, Ct);
        var cardBefore = (await Service(h).HomeAsync(Scope(h.Personal), Ct)).Single(c => c.View == AtlasView.Project);
        Assert.Equal(3, before.Nodes.Count);
        Assert.All(before.Nodes, n => Assert.DoesNotContain(n.Attrs, a => a.Origin == CommitCounts.Origin));

        await WriteOverlayAsync(h, new NodeAttrDraft(Busy, Days("2026-10-01", "2026-10-09")),
            new NodeAttrDraft(Project, Days("2026-10-09")),
            new NodeAttrDraft(Stray, Days("2026-10-02")));
        var after = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), null, Ct);

        var row = Assert.Single(Overlay(after, Busy));
        Assert.Equal((Git, Days("2026-10-01", "2026-10-09")), (row.SourcePath, row.Json));
        Assert.Single(Overlay(after, Project));
        Assert.Empty(Overlay(after, Quiet));
        Assert.Equal([C4, CommitCounts.Origin],
            after.Nodes.Single(n => n.Node.Ref == Busy).Attrs.Select(a => a.Origin));
        Assert.Equal(Shape(before), Shape(after));
        Assert.DoesNotContain(after.Nodes, n => n.Node.Ref == Stray);
        var cardAfter = (await Service(h).HomeAsync(Scope(h.Personal), Ct)).Single(c => c.View == AtlasView.Project);
        Assert.Equal(cardBefore.Units, cardAfter.Units);
        Assert.DoesNotContain(await Service(h).SearchAsync("Unlisted.cs", Scope(h.Personal), Ct),
            g => g.View == AtlasView.Project);
        var matrix = await Service(h).ViewAsync(AtlasView.Matrix, Scope(h.Personal), null, Ct);
        Assert.Empty(Overlay(matrix, Project));
        Assert.Empty(AtlasViews.All.Where(d => d.View != AtlasView.Project).SelectMany(d => d.Overlays));
        Assert.DoesNotContain(AtlasViews.All, d => d.Origins.Intersect(d.Overlays).Any());
    }

    [Fact]
    public async Task Overlay_IsScopedAsTheSet_Organisations_HiddenSources_Admission()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteProjectAsync(h);
        await WriteOverlayAsync(h, new NodeAttrDraft(Busy, Days("2026-10-09")),
            new NodeAttrDraft(Quiet, Days("2026-10-08")));
        await h.Graph.ReplaceEdgesAsync(h.Personal, CommitCounts.Origin, "git:C:/other", [], null,
            [new NodeAttrDraft(Busy, Days("2026-10-03"))], ChangeContext.Owner, Ct);

        var seen = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), null, Ct);
        Assert.Equal(["git:C:/other", Git], Overlay(seen, Busy).Select(a => a.SourcePath));

        var hiding = Scope(h.Personal) with { HiddenSources = [Git] };
        var hidden = await Service(h).ViewAsync(AtlasView.Project, hiding, null, Ct);
        Assert.Equal(["git:C:/other"], Overlay(hidden, Busy).Select(a => a.SourcePath));
        Assert.Empty(Overlay(hidden, Quiet));
        Assert.Equal(Shape(seen), Shape(hidden));

        Assert.Empty((await Service(h).ViewAsync(AtlasView.Project, Scope(h.Work), null, Ct)).Nodes);

        AdmitNodes noBusy = async (nodes, c) =>
            (await All(nodes, c)).Where(id => nodes.Single(n => n.Id == id).Ref != Busy).ToHashSet();
        var refused = await Service(h)
            .ViewAsync(AtlasView.Project, new AtlasScope([h.Personal], noBusy, "no-busy"), null, Ct);
        Assert.DoesNotContain(refused.Nodes, n => n.Node.Ref == Busy);
        Assert.Single(Overlay(refused, Quiet));

        var busy = (await h.Graph.NodeAsync(Busy, Ct))!.Id;
        Assert.Empty(await h.Graph.NodeAttrsAsync([busy], [CommitCounts.Origin], [h.Work], null, Ct));
        Assert.Equal([busy],
            (await h.Graph.NodeAttrsAsync([busy], [CommitCounts.Origin], [h.Personal], null, Ct)).Keys);
    }

    [Fact]
    public async Task Overlay_AsOf_IsTheRowsOfThatInstant()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteProjectAsync(h);
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var none = h.Db.Time.GetUtcNow();
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await WriteOverlayAsync(h, new NodeAttrDraft(Busy, Days("2026-10-01")),
            new NodeAttrDraft(Quiet, Days("2026-10-01")));
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var first = h.Db.Time.GetUtcNow();
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await WriteOverlayAsync(h, new NodeAttrDraft(Busy, Days("2026-10-01", "2026-10-09")));

        var live = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), null, Ct);
        Assert.Equal(Days("2026-10-01", "2026-10-09"), Overlay(live, Busy).Single().Json);
        Assert.Empty(Overlay(live, Quiet));

        var then = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), first, Ct);
        Assert.Equal(Days("2026-10-01"), Overlay(then, Busy).Single().Json);
        Assert.Equal(Days("2026-10-01"), Overlay(then, Quiet).Single().Json);

        var earlier = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), none, Ct);
        Assert.Equal(3, earlier.Nodes.Count);
        Assert.All(earlier.Nodes, n => Assert.DoesNotContain(n.Attrs, a => a.Origin == CommitCounts.Origin));
        var hidden = await Service(h)
            .ViewAsync(AtlasView.Project, Scope(h.Personal) with { HiddenSources = [Git] }, first, Ct);
        Assert.Empty(Overlay(hidden, Busy));
    }

    private static NodeRef File(string path)
    {
        return new NodeRef(NodeKinds.File, path);
    }

    private static Task<EdgeDiff> DeclaresAsync(AtlasTestHost h, string file, NodeRef component)
    {
        return h.Graph.ReplaceEdgesAsync(h.Personal, C4, file,
            [new EdgeDraft(File(file), EdgeKinds.Implements, component)], null, [], ChangeContext.Owner, Ct);
    }

    private static async Task WriteFilesAsync(AtlasTestHost h)
    {
        await WriteProjectAsync(h);
        await DeclaresAsync(h, ServiceFile, Busy);
        await DeclaresAsync(h, PartFile, Busy);
        await DeclaresAsync(h, StoreFile, Quiet);
    }

    [Fact]
    public async Task Component_CarriesItsFilesCommits_EachDayOnce_TheLatestDate_NothingAddedToTheSet()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteFilesAsync(h);
        var before = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), null, Ct);
        var cardBefore = (await Service(h).HomeAsync(Scope(h.Personal), Ct)).Single(c => c.View == AtlasView.Project);

        // the hub's shape: rows on files only; the file with the latest commit is not the last one read
        await WriteOverlayAsync(h, new NodeAttrDraft(File(ServiceFile), Days("2026-10-03", "2026-10-11")),
            new NodeAttrDraft(File(PartFile), Days("2026-10-01", "2026-10-03")),
            new NodeAttrDraft(Stray, Days("2026-10-02")));
        var after = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), null, Ct);

        var row = Assert.Single(Overlay(after, Busy));
        Assert.Equal((CommitCounts.Origin, Git, Days("2026-10-01", "2026-10-03", "2026-10-11")),
            (row.Origin, row.SourcePath, row.Json));
        Assert.Equal([C4, CommitCounts.Origin],
            after.Nodes.Single(n => n.Node.Ref == Busy).Attrs.Select(a => a.Origin));
        Assert.Equal(Days("2026-10-03", "2026-10-11"), Overlay(after, File(ServiceFile)).Single().Json);
        Assert.Equal(Shape(before), Shape(after));
        Assert.DoesNotContain(after.Nodes, n => n.Node.Ref == Stray);
        Assert.Equal(cardBefore.Units,
            (await Service(h).HomeAsync(Scope(h.Personal), Ct)).Single(c => c.View == AtlasView.Project).Units);
        Assert.DoesNotContain(await Service(h).SearchAsync("Unlisted.cs", Scope(h.Personal), Ct),
            g => g.View == AtlasView.Project);
    }

    [Fact]
    public async Task Component_WhoseFilesHaveNoRow_GetsNone()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteFilesAsync(h);
        await WriteOverlayAsync(h, new NodeAttrDraft(File(ServiceFile), Days("2026-10-03")));
        var set = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), null, Ct);
        Assert.Single(Overlay(set, Busy));
        Assert.Empty(Overlay(set, Quiet));
        Assert.Empty(Overlay(set, File(StoreFile)));
    }

    [Fact]
    public async Task Component_FilesOutsideTheScope_AddNothing()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteFilesAsync(h);
        await WriteOverlayAsync(h, new NodeAttrDraft(File(ServiceFile), Days("2026-10-03", "2026-10-11")),
            new NodeAttrDraft(File(PartFile), Days("2026-10-01")));
        await h.Graph.ReplaceEdgesAsync(h.Work, CommitCounts.Origin, "git:C:/w", [], null,
            [new NodeAttrDraft(File(PartFile), Days("2026-10-20"))], ChangeContext.Owner, Ct);

        var seen = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), null, Ct);
        Assert.Equal(Days("2026-10-01", "2026-10-03", "2026-10-11"), Overlay(seen, Busy).Single().Json);

        var noFile = await Service(h).ViewAsync(AtlasView.Project,
            Scope(h.Personal) with { HiddenSources = [ServiceFile] }, null, Ct);
        Assert.Equal(Days("2026-10-01"), Overlay(noFile, Busy).Single().Json);

        var noRepository = await Service(h)
            .ViewAsync(AtlasView.Project, Scope(h.Personal) with { HiddenSources = [Git] }, null, Ct);
        Assert.Empty(Overlay(noRepository, Busy));

        var both = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal, h.Work), null, Ct);
        Assert.Equal(Days("2026-10-01", "2026-10-03", "2026-10-11", "2026-10-20"), Overlay(both, Busy).Single().Json);
    }

    [Fact]
    public async Task Component_AsOf_IsItsFilesRowsOfThatInstant()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteFilesAsync(h);
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var none = h.Db.Time.GetUtcNow();
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await WriteOverlayAsync(h, new NodeAttrDraft(File(ServiceFile), Days("2026-10-01")),
            new NodeAttrDraft(File(StoreFile), Days("2026-10-02")));
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var first = h.Db.Time.GetUtcNow();
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await WriteOverlayAsync(h, new NodeAttrDraft(File(ServiceFile), Days("2026-10-01")),
            new NodeAttrDraft(File(PartFile), Days("2026-10-09")));

        var live = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), null, Ct);
        Assert.Equal(Days("2026-10-01", "2026-10-09"), Overlay(live, Busy).Single().Json);
        Assert.Empty(Overlay(live, Quiet));

        var then = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), first, Ct);
        Assert.Equal(Days("2026-10-01"), Overlay(then, Busy).Single().Json);
        Assert.Equal(Days("2026-10-02"), Overlay(then, Quiet).Single().Json);

        var earlier = await Service(h).ViewAsync(AtlasView.Project, Scope(h.Personal), none, Ct);
        Assert.All(earlier.Nodes, n => Assert.DoesNotContain(n.Attrs, a => a.Origin == CommitCounts.Origin));
    }
}