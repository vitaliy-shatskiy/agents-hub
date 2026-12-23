using System.Text.Json.Nodes;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A list answer blanks no linked task or blocker that the same answer could show as a row.</summary>
public sealed class GraphqlTaskScopeTests
{
    private const string Rows =
        "query($f: TaskFilterInput!) { tasks(filter: $f) { edges { node { displayId blockedReason links { items { otherDisplayId other { title } } } } } } }";

    private static readonly ChangeContext Agent = new("s-agent", null, null, "codex", 2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A personal task and a second work task both block the first work task.</summary>
    private static async Task<LiveHubFixture> StartAsync()
    {
        var dev = await TaskHub.StartAsync();
        var ubt = TaskHub.Ubt(dev);
        await ubt.AddProjectAsync(new NewProject("Acme", DataClass.Work, "WK", "Work project"), ChangeContext.Owner,
            Ct);
        await ubt.CreateTaskAsync(new NewTask("DM", "personal blocker"), ChangeContext.Owner, Ct);
        await ubt.CreateTaskAsync(new NewTask("WK", "client rollout"), ChangeContext.Owner, Ct);
        await ubt.CreateTaskAsync(new NewTask("WK", "client contract"), ChangeContext.Owner, Ct);
        await ubt.AddLinkAsync(TaskRef.Parse("DM-1"), TaskRef.Parse("WK-1"), "blocks", ChangeContext.Owner, Ct);
        await ubt.AddLinkAsync(TaskRef.Parse("WK-2"), TaskRef.Parse("WK-1"), "blocks", ChangeContext.Owner, Ct);
        return dev;
    }

    [Fact]
    public async Task AllProjects_AWorkTaskLinkedFromAPersonalTask_ShowsItsTitle()
    {
        await using var dev = await StartAsync();
        using var site = await SiteSession.SignInAsync(dev);
        var rows = await RowsAsync(site, new { });
        Assert.Equal("client rollout", Link(rows["DM-1"], "WK-1")?["other"]?["title"]?.GetValue<string>());
        Assert.Contains("blocked by WK-2 (Open)", Reasons(rows["WK-1"]), StringComparer.Ordinal);
    }

    [Fact]
    public async Task APersonalProject_ALinkIntoAWorkTask_DisplayIdOnly()
    {
        await using var dev = await StartAsync();
        using var site = await SiteSession.SignInAsync(dev);
        var body = await site.QueryAsync(Rows, new { f = new { projects = new[] { "DM" } } });
        var cs1 = body!["data"]!["tasks"]!["edges"]![0]!["node"]!;
        var link = Link(cs1, "WK-1");
        Assert.NotNull(link);
        Assert.Null(link["other"]);
        Assert.DoesNotContain("client", body.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrgWork_SameOrganisationLinksAndBlockers_ShowStatus()
    {
        await using var dev = await StartAsync();
        using var site = await SiteSession.SignInAsync(dev);
        var rows = await RowsAsync(site, new { org = "WORK" });
        Assert.Equal(["WK-1", "WK-2"], rows.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Contains("blocked by WK-2 (Open)", Reasons(rows["WK-1"]), StringComparer.Ordinal);
        Assert.Contains("blocked by DM-1 (Open)", Reasons(rows["WK-1"]), StringComparer.Ordinal); // the personal ones are always seen
        Assert.Equal("client contract", Link(rows["WK-1"], "WK-2")?["other"]?["title"]?.GetValue<string>());
    }

    [Fact]
    public async Task ChangedTasks_OfAnOrganisationTheRowsCannotComeFrom_LeftOut()
    {
        await using var dev = await StartAsync();
        var ubt = TaskHub.Ubt(dev);
        var after = dev.Scalar("SELECT max(Seq) FROM log_Change");
        await ubt.AddNoteAsync(TaskRef.Parse("WK-2"), "client note", Agent, Ct);
        await ubt.AddNoteAsync(TaskRef.Parse("DM-1"), "own note", Agent, Ct);
        var until = dev.Scalar("SELECT max(Seq) FROM log_Change");
        using var site = await SiteSession.SignInAsync(dev);
        const string Changed =
            "query($a: Long!, $u: Long!, $f: TaskFilterInput!) { changedTasks(afterSeq: $a, untilSeq: $u, filter: $f) { tasks { matches task { displayId title } } } }";
        var scoped =
            await site.QueryAsync(Changed, new { a = after, u = until, f = new { projects = new[] { "DM" } } });
        Assert.Equal(["DM-1"],
            scoped!["data"]!["changedTasks"]!["tasks"]!.AsArray()
                .Select(t => t!["task"]!["displayId"]!.GetValue<string>()), StringComparer.Ordinal);
        Assert.DoesNotContain("client", scoped.ToJsonString(), StringComparison.Ordinal);
        // all projects: both
        var all = await site.QueryAsync(Changed, new { a = after, u = until, f = new { } });
        Assert.Equal(["DM-1", "WK-2"],
            all!["data"]!["changedTasks"]!["tasks"]!.AsArray().Select(t => t!["task"]!["displayId"]!.GetValue<string>())
                .Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Activity_ALinkIntoTheProjectFromOutside_ReadsFromItsOwnEnd()
    {
        await using var dev = await StartAsync();
        await TaskHub.Ubt(dev).AddLinkAsync(TaskRef.Parse("WK-2"), TaskRef.Parse("DM-1"), "relates", Agent, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var body = await site.QueryAsync(
            "{ activity(projects: [\"DM\"]) { edges { node { entry { kind text } taskDisplayId project { key name } } } } }");
        var newest = body!["data"]!["activity"]!["edges"]![0]!["node"]!;
        Assert.Equal("link", newest["entry"]?["kind"]?.GetValue<string>());
        Assert.Equal("WK-2 relates", newest["entry"]?["text"]?.GetValue<string>());
        Assert.Equal("DM-1", newest["taskDisplayId"]?.GetValue<string>());
        Assert.Equal("DM", newest["project"]?["key"]?.GetValue<string>());
        Assert.DoesNotContain("Work project", body.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain("\"WK\"", body.ToJsonString(), StringComparison.Ordinal);
        // positive control: every project's feed reads it from its source
        var all =
            (await site.QueryAsync("{ activity { edges { node { entry { text } taskDisplayId project { key } } } } }"))!
            ["data"]!["activity"]!["edges"]![0]!["node"]!;
        Assert.Equal(("relates DM-1", "WK-2", "WK"),
            (all["entry"]!["text"]!.GetValue<string>(), all["taskDisplayId"]!.GetValue<string>(),
                all["project"]!["key"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Activity_OrgFilter_RowsOfThatClassOnly()
    {
        await using var dev = await StartAsync();
        using var site = await SiteSession.SignInAsync(dev);
        const string Feed =
            "query($org: OrgScope!) { activity(org: $org) { edges { node { entry { kind text } taskDisplayId project { key } } } } }";

        async Task<(JsonNode Body, List<(string Kind, string Task, string Project)> Rows)> FeedAsync(string org)
        {
            var body = (await site.QueryAsync(Feed, new { org }))!;
            Assert.Null(body["errors"]);
            return (body, [
                .. body["data"]!["activity"]!["edges"]!.AsArray().Select(e => e!["node"]!)
                    .Select(n => (n["entry"]!["kind"]!.GetValue<string>(), n["taskDisplayId"]!.GetValue<string>(),
                        n["project"]!["key"]!.GetValue<string>()))
            ]);
        }

        var work = await FeedAsync("WORK");
        // the work tasks' own rows; the personal task's creation is not work activity
        Assert.Equal(["WK-1", "WK-2"],
            work.Rows.Where(r => string.Equals(r.Kind, "task", StringComparison.Ordinal)).Select(r => r.Task).Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.All(work.Rows.Where(r => !string.Equals(r.Kind, "link", StringComparison.Ordinal)), r => Assert.Equal("WK", r.Project));
        var personal = await FeedAsync("PERSONAL");
        Assert.NotEmpty(personal.Rows);
        Assert.All(personal.Rows, r => Assert.Equal("DM", r.Project));
        Assert.DoesNotContain("client", personal.Body.ToJsonString(),
            StringComparison.Ordinal); // a work end by its display id only
        var all = await FeedAsync("ALL");
        Assert.Equal(["DM", "WK"], all.Rows.Select(r => r.Project).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
        // the default is ALL
        Assert.Equal(all.Rows.Count,
            (await site.QueryAsync("{ activity { edges { cursor } } }"))!["data"]!["activity"]!["edges"]!.AsArray()
            .Count);
    }

    [Fact]
    public async Task AddTaskNote_AKeyReusedOnAnotherTask_WritesThatNote()
    {
        await using var dev = await StartAsync();
        var ubt = TaskHub.Ubt(dev);
        using var site = await SiteSession.SignInAsync(dev);
        const string Note =
            "mutation($id: ID!, $r: Long!) { addTaskNote(id: $id, revision: $r, text: \"same press\", key: \"k1\") { displayId } }";
        foreach (var d in new[] { "DM-1", "WK-2", "DM-1" })
        {
            var task =
                (await site.QueryAsync("query($d: String!) { task(displayId: $d) { id revision } }", new { d }))![
                    "data"]!["task"]!;
            Assert.Null((await site.QueryAsync(Note,
                new { id = task["id"]!.GetValue<string>(), r = task["revision"]!.GetValue<long>() }))?["errors"]);
        }

        Assert.Single(await ubt.NotesAsync(TaskRef.Parse("DM-1"), Ct)); // the resend wrote nothing
        Assert.Single(await ubt.NotesAsync(TaskRef.Parse("WK-2"), Ct)); // the same key on another task is its own note
        // and createTask's key is its own: the same key creates once
        const string Create =
            "mutation { createTask(input: { project: \"DM\", title: \"keyed\" }, key: \"k1\") { rowId } }";
        var first = (await site.QueryAsync(Create))?["data"]?["createTask"]?["rowId"]?.GetValue<long>();
        Assert.NotNull(first);
        Assert.Equal(first, (await site.QueryAsync(Create))?["data"]?["createTask"]?["rowId"]?.GetValue<long>());
    }

    private static async Task<Dictionary<string, JsonNode>> RowsAsync(SiteSession site, object filter)
    {
        return (await site.QueryAsync(Rows, new { f = filter }))!["data"]!["tasks"]!["edges"]!.AsArray()
            .ToDictionary(e => e!["node"]!["displayId"]!.GetValue<string>(), e => e!["node"]!, StringComparer.Ordinal);
    }

    private static JsonNode? Link(JsonNode task, string other)
    {
        return task["links"]!["items"]!.AsArray()
            .FirstOrDefault(l => string.Equals(l!["otherDisplayId"]!.GetValue<string>(), other, StringComparison.Ordinal));
    }

    private static List<string> Reasons(JsonNode task)
    {
        return [.. task["blockedReason"]!.AsArray().Select(r => r!.GetValue<string>())];
    }
}
