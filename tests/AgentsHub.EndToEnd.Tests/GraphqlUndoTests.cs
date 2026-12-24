using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Grpc.Core;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     Undo over GraphQL, refused to agents' sessions. Each test uses a project and idempotency keys of its own and undoes
///     only its own last write.
/// </summary>
public sealed class GraphqlUndoTests(SharedTaskHub shared) : IClassFixture<SharedTaskHub>
{
    private const string Preview =
        "query($d: UndoDirection!) { undoPreview(direction: $d, steps: 1) { steps { writeId tasks { taskId revision } changes { text } } } }";

    private const string Apply =
        "mutation($d: UndoDirection!, $s: [UndoStepInput!]!, $k: String!) { applyUndo(direction: $d, steps: $s, key: $k) { reverted kept tasks { priority } } }";

    private static readonly ChangeContext Agent = new("s1", null, null, "a1", null);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(SiteSession Site, JsonNode Steps)> PreparedAsync(LiveHubFixture dev, string project)
    {
        var t = await TaskHub.Ubt(dev)
            .CreateTaskAsync(new NewTask(project, "a", Priority: Priority.P1, Acceptance: "AC1"), Agent, Ct);
        var site = await SiteSession.SignInAsync(dev);
        var id =
            (await site.QueryAsync("query($d: String!) { task(displayId: $d) { id } }", new { d = $"{project}-1" }))!
            ["data"]!["task"]!["id"]!.GetValue<string>();
        var set = await site.QueryAsync(
            "mutation($id: ID!, $r: Long!) { updateTask(id: $id, revision: $r, patch: { priority: P2 }) { revision } }",
            new { id, r = t.Revision });
        Assert.Null(set?["errors"]);
        return (site, await StepsAsync(site, "UNDO"));
    }

    private static async Task<JsonNode> StepsAsync(SiteSession site, string dir)
    {
        var p = await site.QueryAsync(Preview, new { d = dir });
        return p!["data"]!["undoPreview"]!["steps"]!;
    }

    private static object Input(JsonNode steps)
    {
        return steps.AsArray().Select(s => new
        {
            writeId = s!["writeId"]!.GetValue<long>(),
            tasks = s["tasks"]!.AsArray().Select(t => new
            { id = t!["taskId"]!.GetValue<string>(), revision = t["revision"]!.GetValue<long>() })
        });
    }

    [Fact]
    public async Task Undo_PreviewThenApply_OverGraphql()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var (site, steps) = await PreparedAsync(dev, p);
        using var _ = site;

        Assert.Equal("priority P1 -> P2", steps[0]!["changes"]![0]!["text"]!.GetValue<string>());
        var body = await site.QueryAsync(Apply, new { d = "UNDO", s = Input(steps), k = $"{p}-k1" });

        Assert.Null(body?["errors"]);
        Assert.Equal(1, body!["data"]!["applyUndo"]!["reverted"]!.GetValue<int>());
        Assert.Equal(Priority.P1, (await TaskHub.Ubt(dev).GetTaskAsync(TaskRef.Parse($"{p}-1"), Ct)).Priority);
    }

    [Fact]
    public async Task Undo_ResentKey_WritesOnce_RedoKeyIsAnother()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var (site, steps) = await PreparedAsync(dev, p);
        using var _ = site;
        await site.QueryAsync(Apply, new { d = "UNDO", s = Input(steps), k = $"{p}-k1" });
        var rows = dev.Scalar("SELECT count(*) FROM log_Change");

        var again = await site.QueryAsync(Apply, new { d = "UNDO", s = Input(steps), k = $"{p}-k1" });
        Assert.Null(again?["errors"]);
        Assert.Equal(rows, dev.Scalar("SELECT count(*) FROM log_Change"));

        var redo = await site.QueryAsync(Apply,
            new { d = "REDO", s = Input(await StepsAsync(site, "REDO")), k = $"{p}-k1" });
        Assert.Null(redo?["errors"]);
        Assert.Equal(Priority.P2, (await TaskHub.Ubt(dev).GetTaskAsync(TaskRef.Parse($"{p}-1"), Ct)).Priority);
    }

    [Fact]
    public async Task Undo_StackMoved_ConflictWithReason()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var (site, steps) = await PreparedAsync(dev, p);
        using var _ = site;
        await site.QueryAsync(Apply, new { d = "UNDO", s = Input(steps), k = $"{p}-k1" });

        var body = await site.QueryAsync(Apply, new { d = "UNDO", s = Input(steps), k = $"{p}-k2" });

        var ext = body?["errors"]?[0]?["extensions"];
        Assert.Equal(("CONFLICT", "UNDO_STACK_CHANGED"),
            (ext?["code"]?.GetValue<string>(), ext?["reason"]?.GetValue<string>()));
    }

    [Fact]
    public async Task Undo_StaleTask_ConflictNamesIt_NothingWritten()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var (site, steps) = await PreparedAsync(dev, p);
        using var _ = site;
        var t = await TaskHub.Ubt(dev).GetTaskAsync(TaskRef.Parse($"{p}-1"), Ct);
        await TaskHub.Ubt(dev).UpdateTaskAsync(TaskRef.Parse($"{p}-1"), new TaskPatch("agent"), t.Revision, Agent, Ct);
        var rows = dev.Scalar("SELECT count(*) FROM log_Change");

        var body = await site.QueryAsync(Apply, new { d = "UNDO", s = Input(steps), k = $"{p}-k1" });

        Assert.Equal("CONFLICT", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        Assert.NotNull(body?["errors"]?[0]?["extensions"]?["stale"]);
        Assert.Equal(rows, dev.Scalar("SELECT count(*) FROM log_Change"));
    }

    [Fact]
    public async Task Grpc_SiteSession_RefusedOverTheClient_NothingWritten()
    {
        await using var hub = await TestHub.WithTasksAsync(1);
        var task = (await hub.Client.ShowAsync(new ShowRequest { Envelope = TestHub.Owner, Refs = { "DM-1" } },
            cancellationToken: Ct)).Items[0].Task;
        var rows = (await hub.LogAsync()).Count;

        var ex = await Assert.ThrowsAsync<RpcException>(() => hub.Client.UpdateAsync(new UpdateRequest
        {
            Envelope = new Envelope { Agent = "owner", Session = "site:abc", Cwd = TestHub.RepoPath }, Ref = "DM-1",
            ExpectedRevision = task.Revision, Priority = "P0"
        }, cancellationToken: Ct).ResponseAsync);

        Assert.Equal(StatusCode.FailedPrecondition, ex.StatusCode);
        Assert.Equal(rows, (await hub.LogAsync()).Count);
    }

    [Fact]
    public void Grpc_SiteSession_Refused()
    {
        Assert.Throws<RefusedException>(() =>
            HubGrpcService.Context(new Envelope { Session = "site:abc", Agent = "owner" }));
        Assert.Equal("s-1", HubGrpcService.Context(new Envelope { Session = "s-1" }).Session);
    }
}
