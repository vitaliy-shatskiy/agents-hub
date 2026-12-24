using System.Globalization;
using System.Reflection;
using System.Text;
using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The task card's reads, each in the card's scope.</summary>
public sealed class GraphqlTaskCardTests(SharedTaskHub shared) : IClassFixture<SharedTaskHub>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task History_Paged_NewestFirst()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        var t = await ubt.CreateTaskAsync(new NewTask(p, "title 0"), ChangeContext.Owner, Ct);
        for (var i = 1; i < 25; i++)
            t = await ubt.UpdateTaskAsync(TaskRef.Parse($"{p}-1"), new TaskPatch($"title {i}"), t.Revision,
                ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var query = "query($after: String) { task(displayId: \"" + p +
                    "-1\") { history(after: $after) { edges { node { seq kind op by { agent } changes { field from to } } } pageInfo { hasNextPage endCursor } totalCount } } }";
        var history = (await site.QueryAsync(query, new { after = (string?)null }))?["data"]?["task"]?["history"];
        var edges = history?["edges"]?.AsArray();
        Assert.Equal(20, edges?.Count);
        Assert.True(history?["pageInfo"]?["hasNextPage"]?.GetValue<bool>());
        Assert.Equal(25, history?["totalCount"]?.GetValue<int>());
        var seqs = edges!.Select(e => e!["node"]!["seq"]!.GetValue<long>()).ToList();
        Assert.Equal(seqs.OrderDescending(), seqs);
        Assert.Contains(edges![0]!["node"]!["changes"]!.AsArray(),
            c => c!["field"]!.GetValue<string>() == "title" && c["to"]!.GetValue<string>() == "title 24");
        var next =
            (await site.QueryAsync(query, new { after = history?["pageInfo"]?["endCursor"]?.GetValue<string>() }))?
            ["data"]?["task"]?["history"];
        Assert.Equal(5, next?["edges"]?.AsArray().Count);
        Assert.False(next?["pageInfo"]?["hasNextPage"]?.GetValue<bool>());
        Assert.True(next!["edges"]![0]!["node"]!["seq"]!.GetValue<long>() < seqs[^1]);
    }

    [Fact]
    public async Task AsOf_ReadsTheOldVersion()
    {
        // moves the clock: its own hub (SharedTaskHub)
        await using var dev = await TaskHub.StartAsync();
        const string p = "DM";
        var ubt = TaskHub.Ubt(dev);
        var created = dev.Time.GetUtcNow();
        var t = await ubt.CreateTaskAsync(new NewTask(p, "old title"), ChangeContext.Owner, Ct);
        dev.Time.Advance(TimeSpan.FromMinutes(2));
        await ubt.UpdateTaskAsync(TaskRef.Parse($"{p}-1"), new TaskPatch("new title"), t.Revision, ChangeContext.Owner,
            Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var query = "query($at: DateTime!) { task(displayId: \"" + p +
                    "-1\") { title asOf(at: $at) { title revision status } } }";
        var then = (await site.QueryAsync(query, new { at = created.AddMinutes(1) }))?["data"]?["task"];
        Assert.Equal("new title", then?["title"]?.GetValue<string>());
        Assert.Equal("old title", then?["asOf"]?["title"]?.GetValue<string>());
        Assert.Equal(t.Revision, then?["asOf"]?["revision"]?.GetValue<long>());
        var before = await site.QueryAsync(query, new { at = created.AddMinutes(-1) });
        Assert.Null(before?["errors"]);
        Assert.Null(before?["data"]?["task"]?["asOf"]);
    }

    [Fact]
    public async Task AsOf_Links_OtherStatusThen()
    {
        // moves the clock: its own hub (SharedTaskHub)
        await using var dev = await TaskHub.StartAsync();
        const string p = "DM";
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 2);
        await ubt.AddLinkAsync(TaskRef.Parse($"{p}-1"), TaskRef.Parse($"{p}-2"), "blocks", ChangeContext.Owner, Ct);
        var linked = dev.Time.GetUtcNow();
        dev.Time.Advance(TimeSpan.FromMinutes(2));
        await ubt.SetStatusAsync(TaskRef.Parse($"{p}-1"), ItemStatus.Done, null, null, ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var query = "query($at: DateTime!) { task(displayId: \"" + p +
                    "-2\") { status asOf(at: $at) { status links { linkId otherDisplayId otherTitle otherStatus outgoing readiness type } } } }";
        var task = (await site.QueryAsync(query, new { at = linked.AddMinutes(1) }))?["data"]?["task"];
        Assert.Equal("OPEN", task?["status"]?.GetValue<string>()); // unblocked now
        Assert.Equal("BLOCKED", task?["asOf"]?["status"]?.GetValue<string>());
        var link = task?["asOf"]?["links"]?[0];
        Assert.Equal($"{p}-1", link?["otherDisplayId"]?.GetValue<string>());
        Assert.Equal("OPEN", link?["otherStatus"]?.GetValue<string>());
        Assert.Equal("task 1", link?["otherTitle"]?.GetValue<string>());
        Assert.False(link?["outgoing"]?.GetValue<bool>());
        Assert.True(link?["readiness"]?.GetValue<bool>());
    }

    [Fact]
    public async Task Notes_Paged50()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 1, p);
        for (var i = 1; i <= 55; i++)
            await ubt.AddNoteAsync(TaskRef.Parse($"{p}-1"), $"note {i}", ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var query = "query($after: String) { task(displayId: \"" + p +
                    "-1\") { notes(first: 500, after: $after) { edges { cursor node { noteId text by } } pageInfo { hasNextPage hasPreviousPage startCursor endCursor } totalCount } } }";
        var notes = (await site.QueryAsync(query, new { after = (string?)null }))?["data"]?["task"]?["notes"];
        Assert.Equal(50, notes?["edges"]?.AsArray().Count);
        Assert.Equal(55, notes?["totalCount"]?.GetValue<int>());
        Assert.True(notes?["pageInfo"]?["hasNextPage"]?.GetValue<bool>());
        // Relay's connection contract: startCursor = the first edge's cursor; every list here pages forward only
        Assert.Equal(notes?["edges"]?[0]?["cursor"]?.GetValue<string>(),
            notes?["pageInfo"]?["startCursor"]?.GetValue<string>());
        Assert.False(notes?["pageInfo"]?["hasPreviousPage"]?.GetValue<bool>());
        Assert.False(string.IsNullOrEmpty(notes?["edges"]?[0]?["node"]?["noteId"]?.GetValue<string>()));
        Assert.Equal("note 1", notes?["edges"]?[0]?["node"]?["text"]?.GetValue<string>());
        var next =
            (await site.QueryAsync(query, new { after = notes?["pageInfo"]?["endCursor"]?.GetValue<string>() }))?
            ["data"]?["task"]?["notes"];
        Assert.Equal(["note 51", "note 52", "note 53", "note 54", "note 55"],
            next!["edges"]!.AsArray().Select(e => e!["node"]!["text"]!.GetValue<string>()));
        // a cursor of another list is refused
        var bad = await site.QueryAsync(query, new { after = TaskCursorOf("h") });
        Assert.Equal("BAD_CURSOR", bad?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
    }

    // the card's scope: a work task's card sees its own organisation; a personal card never a work task's title
    [Fact]
    public async Task Links_ReadinessFirst_Total()
    {
        await using var dev = await TaskHub.StartAsync();
        var ubt = TaskHub.Ubt(dev);
        await ubt.AddProjectAsync(new NewProject("Acme", DataClass.Work, "WK", "Work project"), ChangeContext.Owner,
            Ct);
        await TaskHub.ManyAsync(dev, 3);
        await ubt.CreateTaskAsync(new NewTask("WK", "client secret plan"), ChangeContext.Owner, Ct);
        await ubt.CreateTaskAsync(new NewTask("WK", "client second plan"), ChangeContext.Owner, Ct);
        await ubt.AddLinkAsync(TaskRef.Parse("DM-1"), TaskRef.Parse("DM-2"), "relates", ChangeContext.Owner, Ct);
        await ubt.AddLinkAsync(TaskRef.Parse("DM-1"), TaskRef.Parse("DM-3"), "blocks", ChangeContext.Owner, Ct);
        await ubt.AddLinkAsync(TaskRef.Parse("DM-1"), TaskRef.Parse("WK-1"), "relates", ChangeContext.Owner, Ct);
        await ubt.AddLinkAsync(TaskRef.Parse("WK-2"), TaskRef.Parse("WK-1"), "relates", ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        const string Query =
            "query($id: String!) { task(displayId: $id) { links { items { linkId type readiness outgoing otherDisplayId other { title } } totalCount } } }";
        var body = await site.QueryAsync(Query, new { id = "DM-1" });
        var links = body?["data"]?["task"]?["links"];
        Assert.Equal(3, links?["totalCount"]?.GetValue<int>());
        Assert.True(links?["items"]?[0]?["linkId"]?.GetValue<long>() > 0);
        Assert.Equal("blocks", links?["items"]?[0]?["type"]?.GetValue<string>());
        Assert.True(links?["items"]?[0]?["readiness"]?.GetValue<bool>());
        var work = links!["items"]!.AsArray().Single(l => l!["otherDisplayId"]!.GetValue<string>() == "WK-1");
        Assert.Null(work!["other"]);
        Assert.DoesNotContain("secret", body!.ToJsonString(), StringComparison.Ordinal);
        // the work task's own card: its organisation is in its scope, whatever the toolbar's
        var own = (await site.QueryAsync(Query, new { id = "WK-1" }))?["data"]?["task"]?["links"]?["items"]?.AsArray();
        Assert.Equal("client second plan",
            own!.Single(l => l!["otherDisplayId"]!.GetValue<string>() == "WK-2")!["other"]?["title"]
                ?.GetValue<string>());
        Assert.Equal("task 1",
            own!.Single(l => l!["otherDisplayId"]!.GetValue<string>() == "DM-1")!["other"]?["title"]
                ?.GetValue<string>());
    }

    [Fact]
    public async Task Neighbours_GraphOff_Empty()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 1, p);
        using var site = await SiteSession.SignInAsync(dev);
        var body = await site.QueryAsync("{ task(displayId: \"" + p + "-1\") { neighbours { key } } }");
        Assert.Null(body?["errors"]);
        Assert.Empty(body!["data"]!["task"]!["neighbours"]!.AsArray());
    }

    // the task card's graph snippet hides itself on exactly this message (GraphSnippet.tsx `graphOff`); any other text
    // puts an error line on every task card
    [Fact]
    public async Task GraphWalk_GraphOff_RefusedWithTheMessageTheCardHides()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 1, p);
        using var site = await SiteSession.SignInAsync(dev);
        var focus = $"{p}-1";
        // the focus is the test's own task: the refusal is for the graph, never for a missing task
        Assert.NotNull((await site.QueryAsync("{ task(displayId: \"" + focus + "\") { title } }"))?["data"]?["task"]);
        var body = await site.QueryAsync("{ graphWalk(focus: \"task:" + focus +
                                         "\", mode: NEIGHBOURHOOD, depth: 1) { readAt } }");
        Assert.Equal("REFUSED", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        Assert.Equal("the graph is not enabled on this hub (Graph:Enabled)",
            body?["errors"]?[0]?["message"]?.GetValue<string>());
    }

    [Fact]
    public async Task Neighbours_InvisibleFact_NotListedNorTakesASlot()
    {
        await using var dev = await TaskHub.StartAsync(b => b.Services.AddSingleton(HidingMemory.Hiding(5)),
            ["--Graph:Enabled=true"]);
        await TaskHub.ManyAsync(dev, 1);
        var graph = dev.App.Services.GetRequiredService<IGraphService>();
        var personal = (await TaskHub.Ubt(dev).OrgsAsync(Ct)).Single(o => o.DataClass == DataClass.Personal).Id;
        var task = new NodeRef("task", "DM-1");
        // the hidden facts first: the lowest node ids, so a filter after the cap would lose visible ones to them
        var drafts = new List<NodeDraft> { new(task, "DM-1") };
        drafts.AddRange(Enumerable.Range(1, 25).Select(i =>
            new NodeDraft(new NodeRef("fact", $"F-{i}"), i <= 5 ? $"secret {i}" : $"fact {i}")));
        await graph.UpsertNodesAsync(personal, drafts, ChangeContext.Owner, Ct);
        for (var i = 1; i <= 25; i++)
            await graph.LinkAsync(task, "relates", new NodeRef("fact", $"F-{i}"), ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var body = await site.QueryAsync(
            "{ task(displayId: \"DM-1\") { neighbours { kind key label edge outgoing } } }");
        var listed = body?["data"]?["task"]?["neighbours"]?.AsArray();
        Assert.Equal(20, listed?.Count);
        Assert.DoesNotContain(listed!,
            n => int.Parse(n!["key"]!.GetValue<string>()[2..], CultureInfo.InvariantCulture) <= 5);
        Assert.DoesNotContain("secret", body!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("relates", listed![0]!["edge"]?.GetValue<string>());
        Assert.True(listed[0]!["outgoing"]?.GetValue<bool>());
    }

    [Fact]
    public async Task Neighbours_OtherOrgNode_NotListed()
    {
        await using var dev = await TaskHub.StartAsync(args: ["--Graph:Enabled=true"]);
        var ubt = TaskHub.Ubt(dev);
        await ubt.AddProjectAsync(new NewProject("Acme", DataClass.Work, "WK", "Work project"), ChangeContext.Owner,
            Ct);
        await TaskHub.ManyAsync(dev, 1);
        var orgs = await ubt.OrgsAsync(Ct);
        var graph = dev.App.Services.GetRequiredService<IGraphService>();
        var task = new NodeRef("task", "DM-1");
        await graph.UpsertNodesAsync(orgs.Single(o => o.DataClass == DataClass.Personal).Id,
            [new NodeDraft(task, "DM-1"), new NodeDraft(new NodeRef("doc", "open.md"), "open doc")],
            ChangeContext.Owner, Ct);
        await graph.UpsertNodesAsync(orgs.Single(o => o.DataClass == DataClass.Work).Id,
            [new NodeDraft(new NodeRef("doc", "client.md"), "client secret doc")], ChangeContext.Owner, Ct);
        await graph.LinkAsync(task, "relates", new NodeRef("doc", "client.md"), ChangeContext.Owner, Ct);
        await graph.LinkAsync(task, "relates", new NodeRef("doc", "open.md"), ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var body = await site.QueryAsync("{ task(displayId: \"DM-1\") { neighbours { key label } } }");
        Assert.Equal(["open.md"],
            body!["data"]!["task"]!["neighbours"]!.AsArray().Select(n => n!["key"]!.GetValue<string>()));
        Assert.DoesNotContain("secret", body.ToJsonString(), StringComparison.Ordinal);
    }

    private static string TaskCursorOf(string kind)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(kind + ":1")).TrimEnd('=').Replace('+', '-')
            .Replace('/', '_');
    }
}

/// <summary>A memory that sees every fact but the first <c>n</c>; any other call throws.</summary>
public class HidingMemory : DispatchProxy
{
    private int _hidden;

    public static IMemoryService Hiding(int n)
    {
        var proxy = Create<IMemoryService, HidingMemory>();
        ((HidingMemory)proxy)._hidden = n;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        return targetMethod?.Name == nameof(IMemoryService.VisibleFactsAsync)
            ? Task.FromResult<IReadOnlyList<long>>([.. ((IReadOnlyList<long>)args![0]!).Where(id => id > _hidden)])
            : throw new NotSupportedException(targetMethod?.Name);
    }
}
