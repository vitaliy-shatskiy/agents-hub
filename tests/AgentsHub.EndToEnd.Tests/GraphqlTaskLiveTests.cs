using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A test that reads every project's queue starts its own hub; the others take their own project.</summary>
public sealed class GraphqlTaskLiveTests(SharedTaskHub shared) : IClassFixture<SharedTaskHub>
{
    private static readonly ChangeContext Agent = new("s-agent", null, null, "codex", 5);

    private static readonly IReadOnlyList<string> TaskListQueriesLive =
        ["open", "in_progress", "blocked", "waiting", "deferred", "watch"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WaitingForMe_Count_EqualsDecisionSet()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 4, p);
        foreach (var n in new[] { 1, 2, 3 })
            await ubt.SetLabelAsync(TaskRef.Parse($"{p}-{n}"), "needs-owner", true, Agent, Ct);
        await ubt.SetStatusAsync(TaskRef.Parse($"{p}-3"), ItemStatus.Done, null, null, ChangeContext.Owner, Ct);
        await ubt.SetPriorityOfAsync($"{p}-2", Priority.P0, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var waiting =
            (await site.QueryAsync(
                $$"""{ waitingForMe(projects: ["{{p}}"]) { edges { node { task { displayId } } } totalCount } }"""))?
            ["data"]?["waitingForMe"];
        var decisions =
            await ubt.CountTasksAsync(new TaskFilter([p], Labels: ["needs-owner"], Statuses: TaskListQueriesLive), Ct);
        Assert.Equal(decisions.Total, waiting?["totalCount"]?.GetValue<int>());
        Assert.Equal(2, decisions.Total);
        // P0 first
        Assert.Equal([$"{p}-2", $"{p}-1"],
            waiting!["edges"]!.AsArray().Select(e => e!["node"]!["task"]!["displayId"]!.GetValue<string>()));
    }

    [Fact]
    public async Task WaitingForMe_QuestionAndContext()
    {
        // reads the whole queue (no project filter): a hub of its own
        await using var dev = await TaskHub.StartAsync();
        var ubt = TaskHub.Ubt(dev);
        await ubt.CreateTaskAsync(
            new NewTask("DM", "pick a port", Description: "Which port should the site use?\n\nThe default is taken."),
            ChangeContext.Owner, Ct);
        await ubt.AddNoteAsync(TaskRef.Parse("DM-1"), "8080 and 8443 are free.", Agent, Ct);
        await ubt.SetLabelAsync(TaskRef.Parse("DM-1"), "needs-owner", true, Agent, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var item = (await site.QueryAsync(
                "{ waitingForMe { edges { node { question contextNote since askedBy { agent session } } } } }"))?[
                "data"]?
            ["waitingForMe"]?["edges"]?[0]?["node"];
        Assert.Equal("Which port should the site use?", item?["question"]?.GetValue<string>());
        Assert.Equal("8080 and 8443 are free.", item?["contextNote"]?.GetValue<string>());
        Assert.Equal("codex", item?["askedBy"]?["agent"]?.GetValue<string>());
        Assert.Equal("s-agent", item?["askedBy"]?["session"]?.GetValue<string>());
        Assert.NotNull(item?["since"]);
    }

    [Fact]
    public async Task ChangedTasks_NoteOnTask_ReturnsTask_WithMatches()
    {
        // the class's tests run one after another: the seq range holds only this test's writes
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 3, p);
        var after = dev.Scalar("SELECT max(Seq) FROM log_Change");
        await ubt.AddNoteAsync(TaskRef.Parse($"{p}-1"), "a note", Agent, Ct);
        await ubt.SetStatusAsync(TaskRef.Parse($"{p}-2"), ItemStatus.Done, null, null, Agent, Ct);
        var until = dev.Scalar("SELECT max(Seq) FROM log_Change");
        using var site = await SiteSession.SignInAsync(dev);
        var changed = (await site.QueryAsync(
            "query($a: Long!, $u: Long!) { changedTasks(afterSeq: $a, untilSeq: $u, filter: { statuses: [OPEN] }) "
            + "{ tasks { matches task { displayId status } } untilSeq truncated } }",
            new { a = after, u = until }))?["data"]?["changedTasks"];
        var tasks = changed!["tasks"]!.AsArray().ToDictionary(t => t!["task"]!["displayId"]!.GetValue<string>(),
            t => t!["matches"]!.GetValue<bool>());
        Assert.Equal(2, tasks.Count);
        Assert.True(tasks[$"{p}-1"]);
        Assert.False(tasks[$"{p}-2"]);
        Assert.Equal(until, changed["untilSeq"]?.GetValue<long>());
        Assert.False(changed["truncated"]?.GetValue<bool>());
    }

    [Fact]
    public async Task ChangedTasks_UntilBeforeAfter_Refused()
    {
        using var site = await SiteSession.SignInAsync(shared.Hub);
        var body = await site.QueryAsync("{ changedTasks(afterSeq: 5, untilSeq: 4, filter: { }) { untilSeq } }");
        Assert.Equal("REFUSED", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        // positive control: an empty range answers
        Assert.Null(
            (await site.QueryAsync("{ changedTasks(afterSeq: 5, untilSeq: 5, filter: { }) { untilSeq } }"))?["errors"]);
    }

    [Fact]
    public async Task Activity_Paged50_NewestFirst()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 1, p);
        for (var i = 1; i <= 55; i++)
            await ubt.AddNoteAsync(TaskRef.Parse($"{p}-1"), $"note {i}", Agent, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var query =
            $$"""query($after: String) { activity(projects: ["{{p}}"], first: 500, after: $after) { edges { node { entry { seq kind text by { agent } } taskDisplayId project { key } } } pageInfo { hasNextPage endCursor } } }""";
        var first = (await site.QueryAsync(query, new { after = (string?)null }))?["data"]?["activity"];
        var edges = first!["edges"]!.AsArray();
        Assert.Equal(50, edges.Count);
        Assert.True(first["pageInfo"]?["hasNextPage"]?.GetValue<bool>());
        var seqs = edges.Select(e => e!["node"]!["entry"]!["seq"]!.GetValue<long>()).ToList();
        Assert.Equal(seqs.OrderDescending(), seqs);
        Assert.Equal("note 55", edges[0]!["node"]!["entry"]!["text"]?.GetValue<string>());
        Assert.Equal($"{p}-1", edges[0]!["node"]!["taskDisplayId"]?.GetValue<string>());
        Assert.Equal(p, edges[0]!["node"]!["project"]!["key"]?.GetValue<string>());
        var next =
            (await site.QueryAsync(query, new { after = first["pageInfo"]?["endCursor"]?.GetValue<string>() }))?["data"]
            ?["activity"];
        Assert.Equal(6, next!["edges"]!.AsArray().Count); // the other 5 notes and the task's creation
        Assert.False(next["pageInfo"]?["hasNextPage"]?.GetValue<bool>());
    }

    [Fact]
    public async Task Activity_ItemIds_StableAcrossReadsAndUniqueInAPage()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 1, p);
        for (var i = 1; i <= 10; i++)
            await ubt.AddNoteAsync(TaskRef.Parse($"{p}-1"), $"note {i}", Agent, Ct);
        await ubt.SetLabelAsync(TaskRef.Parse($"{p}-1"), "needs-owner", true, Agent, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var query = $$"""{ activity(projects: ["{{p}}"], first: 50) { edges { node { id entry { seq kind } } } } }""";

        async Task<List<(string Id, long Seq)>> Read()
        {
            return
            [
                .. (await site.QueryAsync(query))!["data"]!["activity"]!["edges"]!.AsArray()
                .Select(e => (Id: e!["node"]!["id"]!.GetValue<string>(),
                    Seq: e["node"]!["entry"]!["seq"]!.GetValue<long>()))
            ];
        }

        var one = await Read();
        var two = await Read();
        Assert.True(one.Count >= 12);
        Assert.Equal(one, two);
        Assert.Equal(one.Count, one.Select(x => x.Id).Distinct().Count());
        Assert.All(one, x => Assert.False(string.IsNullOrEmpty(x.Id)));
    }
}

internal static class UbtTestWrites
{
    public static async Task SetPriorityOfAsync(this IUbtService ubt, string id, Priority p, CancellationToken ct)
    {
        var t = await ubt.GetTaskAsync(TaskRef.Parse(id), ct);
        await ubt.UpdateTaskAsync(TaskRef.Parse(id), new TaskPatch(Priority: p), t.Revision, ChangeContext.Owner, ct);
    }
}
