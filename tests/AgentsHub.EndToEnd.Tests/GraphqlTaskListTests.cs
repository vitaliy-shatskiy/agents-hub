using System.Text.Json.Nodes;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The task list's GraphQL reads.</summary>
public sealed class GraphqlTaskListTests(SharedTaskHub shared) : IClassFixture<SharedTaskHub>
{
    private const string Page =
        "query($f: TaskFilterInput!, $first: Int, $after: String) { tasks(filter: $f, first: $first, after: $after) "
        + "{ edges { cursor node { rowId displayId } } pageInfo { hasNextPage endCursor } totalCount } }";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tasks_FirstPage100_ThenMore_TotalStable()
    {
        var dev = shared.Hub;
        var key = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 250, key);
        using var site = await SiteSession.SignInAsync(dev);
        var seen = new HashSet<long>();
        string? after = null;
        foreach (var (count, more) in new[] { (100, true), (100, true), (50, false) })
        {
            var tasks =
                (await site.QueryAsync(Page, new { f = new { projects = new[] { key } }, after }))?["data"]?["tasks"];
            Assert.Equal(count, tasks?["edges"]?.AsArray().Count);
            Assert.Equal(more, tasks?["pageInfo"]?["hasNextPage"]?.GetValue<bool>());
            Assert.Equal(250, tasks?["totalCount"]?.GetValue<int>());
            foreach (var e in tasks!["edges"]!.AsArray())
                Assert.True(seen.Add(e!["node"]!["rowId"]!.GetValue<long>()));
            after = tasks["pageInfo"]?["endCursor"]?.GetValue<string>();
        }

        Assert.Equal(250, seen.Count);
    }

    [Fact]
    public async Task Tasks_FirstOver100_Clamped()
    {
        var dev = shared.Hub;
        var key = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 120, key);
        using var site = await SiteSession.SignInAsync(dev);
        var tasks =
            (await site.QueryAsync(Page, new { f = new { projects = new[] { key } }, first = 500 }))?["data"]?["tasks"];
        Assert.Equal(100, tasks?["edges"]?.AsArray().Count);
        Assert.True(tasks?["pageInfo"]?["hasNextPage"]?.GetValue<bool>());
    }

    [Fact]
    public async Task Tasks_BadCursor_Refused()
    {
        var dev = shared.Hub;
        var key = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 2, key);
        using var site = await SiteSession.SignInAsync(dev);
        var f = new { projects = new[] { key } };
        foreach (var after in new[] { "x", "bm90LWEtY3Vyc29y" }) // garbage; base64url of a text no list gave out
        {
            var body = await site.QueryAsync(Page, new { f, after });
            Assert.Equal("BAD_CURSOR", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        }

        // positive control: no cursor runs
        Assert.Equal(2, (await site.QueryAsync(Page, new { f }))?["data"]?["tasks"]?["totalCount"]?.GetValue<int>());
    }

    [Fact]
    public async Task TaskCounts_EqualConnectionTotal()
    {
        var dev = shared.Hub;
        var key = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 6, key);

        TaskRef T(int n)
        {
            return TaskRef.Parse($"{key}-{n}");
        }

        await ubt.SetStatusAsync(T(2), ItemStatus.InProgress, null, null, ChangeContext.Owner, Ct);
        await ubt.SetStatusAsync(T(3), ItemStatus.Done, null, null, ChangeContext.Owner, Ct);
        await ubt.AddLinkAsync(T(4), T(2), "blocks", ChangeContext.Owner, Ct); // a started blocked task
        await ubt.AddLinkAsync(T(4), T(5), "blocks", ChangeContext.Owner, Ct); // an open blocked one
        await ubt.SetLabelAsync(T(6), "xy", true, ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        const string Query =
            "query($f: TaskFilterInput!) { tasks(filter: $f) { totalCount } taskCounts(filter: $f) { total byStatus { status count } byBoardColumn { status count } } }";
        var p = new[] { key };
        foreach (var f in new object[]
                 {
                     new { projects = p }, new { projects = p, statuses = new[] { "OPEN" } },
                     new { projects = p, statuses = new[] { "BLOCKED", "IN_PROGRESS" } },
                     new { projects = p, labels = new[] { "xy" } }
                 })
        {
            var data = (await site.QueryAsync(Query, new { f }))?["data"];
            var total = data?["taskCounts"]?["total"]?.GetValue<int>();
            Assert.Equal(data?["tasks"]?["totalCount"]?.GetValue<int>(), total);
            Assert.Equal(total, Sum(data?["taskCounts"]?["byStatus"]));
            Assert.Equal(total, Sum(data?["taskCounts"]?["byBoardColumn"]));
        }

        var all = (await site.QueryAsync(Query, new { f = new { projects = p } }))?["data"]?["taskCounts"];
        Assert.Equal(6, all?["total"]?.GetValue<int>());
        // the board places the started blocked task under in progress
        Assert.Equal(2, Count(all?["byStatus"], "BLOCKED"));
        Assert.Equal(1, Count(all?["byBoardColumn"], "BLOCKED"));
        Assert.Equal(1, Count(all?["byBoardColumn"], "IN_PROGRESS"));
    }

    [Fact]
    public async Task ViewCounts_SixViews_MatchFilters()
    {
        var dev = shared.Hub;
        var key = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 5, key);

        TaskRef T(int n)
        {
            return TaskRef.Parse($"{key}-{n}");
        }

        await ubt.CreateTaskAsync(new NewTask(key, "by an agent"), new ChangeContext("s1", null, null, "codex", 10),
            Ct);
        await ubt.SetLabelAsync(T(1), TaskNodeLabels.NeedsOwner, true, ChangeContext.Owner, Ct);
        await ubt.SetStatusAsync(T(2), ItemStatus.InProgress, null, null, ChangeContext.Owner, Ct);
        await ubt.AddLinkAsync(T(4), T(3), "blocks", ChangeContext.Owner, Ct);
        await ubt.SetStatusAsync(T(5), ItemStatus.Done, null, null, ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var views =
            (await site.QueryAsync($"{{ viewCounts(projects: [\"{key}\"]) {{ view count }} }}"))?["data"]?["viewCounts"]
            ?.AsArray()
            ?? throw new InvalidOperationException("no viewCounts");
        Assert.Equal(["waiting", "ready", "in-progress", "blocked", "by-agent", "recent"],
            views.Select(v => v!["view"]!.GetValue<string>()), StringComparer.Ordinal);
        string[] live = ["OPEN", "IN_PROGRESS", "BLOCKED", "WAITING", "DEFERRED", "WATCH"];
        var p = new[] { key };
        var filters = new object[]
        {
            new { projects = p, labels = new[] { "needs-owner" }, statuses = live },
            new { projects = p, readyOnly = true },
            new { projects = p, statuses = new[] { "IN_PROGRESS" } },
            new { projects = p, statuses = new[] { "BLOCKED" } },
            new { projects = p, labels = new[] { "by-agent" }, statuses = live },
            new { projects = p, changedSince = dev.Time.GetUtcNow().AddHours(-24) }
        };
        for (var i = 0; i < filters.Length; i++)
        {
            var count = (await site.QueryAsync("query($f: TaskFilterInput!) { taskCounts(filter: $f) { total } }",
                new { f = filters[i] }))?["data"]?["taskCounts"]?["total"]?.GetValue<int>();
            Assert.Equal(count, views[i]!["count"]!.GetValue<int>());
        }

        // ready: open, unblocked, not waiting for the owner: the fourth task and the agent's (the first waits, the third is blocked)
        Assert.Equal(2, views[1]!["count"]!.GetValue<int>());
        Assert.Equal([1, 1, 1, 1, 6], new[] { 0, 2, 3, 4, 5 }.Select(i => views[i]!["count"]!.GetValue<int>()));
    }

    [Fact]
    public async Task Task_ByDisplayId_AndNode_Same()
    {
        var dev = shared.Hub;
        var key = await shared.ProjectAsync();
        var created = await TaskHub.Ubt(dev).CreateTaskAsync(new NewTask(key, "the title"), ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var byId = (await site.QueryAsync(
                $"{{ task(displayId: \"{key.Replace("T", "t", StringComparison.Ordinal)}-1\") {{ id rowId title }} }}"))
            ?
            ["data"]?["task"];
        Assert.Equal(created.Id, byId?["rowId"]?.GetValue<long>());
        var node = (await site.QueryAsync("query($id: ID!) { node(id: $id) { ... on Task { rowId title } } }",
            new { id = byId?["id"]?.GetValue<string>() }))?["data"]?["node"];
        Assert.Equal(created.Id, node?["rowId"]?.GetValue<long>());
        Assert.Equal("the title", node?["title"]?.GetValue<string>());
        Assert.Equal("the title", byId?["title"]?.GetValue<string>());
        // none: null, not an error
        var none = await site.QueryAsync($"{{ task(displayId: \"{key}-99\") {{ rowId }} }}");
        Assert.Null(none?["errors"]);
        Assert.Null(none?["data"]?["task"]);
    }

    /// <summary>The hub's own personal project DM is slot 1: this test reads every project's slot, so it starts its own hub.</summary>
    [Fact]
    public async Task Project_ColourSlotWorkConfirmed()
    {
        await using var dev = await TaskHub.StartAsync();
        await TaskHub.Ubt(dev).AddProjectAsync(new NewProject("Acme", DataClass.Work, "WK", "Work project"),
            ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var nodes =
            (await site.QueryAsync("{ projects { edges { node { key colourSlot work confirmed } } } }"))?["data"]?
            ["projects"]?["edges"]?.AsArray()
            .Select(e => e!["node"]!).ToDictionary(n => n["key"]!.GetValue<string>(), StringComparer.Ordinal);
        Assert.Equal(1, nodes!["DM"]["colourSlot"]?.GetValue<int>());
        Assert.False(nodes["DM"]["work"]?.GetValue<bool>());
        Assert.True(nodes["DM"]["confirmed"]?.GetValue<bool>());
        Assert.Equal(2, nodes["WK"]["colourSlot"]?.GetValue<int>());
        Assert.True(nodes["WK"]["work"]?.GetValue<bool>());
    }

    [Fact]
    public async Task TasksPage_NoNPlusOne()
    {
        CountingProxy<IUbtService>? calls = null;
        await using var dev = await TaskHub.StartAsync(b => calls = CountingProxy.Replace<IUbtService>(b.Services));
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 110);
        for (var i = 2; i <= 20; i += 2)
            await ubt.AddLinkAsync(TaskRef.Parse("DM-1"), TaskRef.Parse($"DM-{i}"), "blocks", ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        calls!.Reset();
        var body = await site.QueryAsync(
            "query($f: TaskFilterInput!) { tasks(filter: $f) { edges { node { displayId blockedReason "
            + "project { key colourSlot work } stats { versions created { agent } lastChange { at } } } } } }",
            new { f = new { } });
        Assert.Null(body?["errors"]);
        var edges = body?["data"]?["tasks"]?["edges"]?.AsArray();
        Assert.Equal(100, edges?.Count);
        Assert.Contains(edges!, e => e!["node"]!["blockedReason"]!.AsArray().Count > 0);
        // the exact counts have their goldens in WorkGoldens; these two batch reads may be served from a cache, so a range
        Assert.InRange(calls["ExplainBlockedManyAsync"], 0, 1);
        Assert.InRange(calls["ProjectsAsync"], 0, 1);
        Assert.Empty(new[] { "QueryTasksAsync", "ProvenanceAsync", "GetTaskAsync", "ExplainBlockedAsync" }
            .Select(m => WorkGoldens.Problem($"graphql tasks page: {m}", calls[m])).OfType<string>());
    }

    private static int Sum(JsonNode? counts)
    {
        return counts!.AsArray().Sum(c => c!["count"]!.GetValue<int>());
    }

    private static int Count(JsonNode? counts, string status)
    {
        return counts!.AsArray().Single(c => string.Equals(c!["status"]!.GetValue<string>(), status, StringComparison.Ordinal))!["count"]!.GetValue<int>();
    }
}
