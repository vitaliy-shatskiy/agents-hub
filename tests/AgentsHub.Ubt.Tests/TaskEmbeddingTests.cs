using System.Globalization;

namespace AgentsHub.Ubt.Tests;

public sealed class TaskEmbeddingTests
{
    private const string Model = "fake-model-1";
    private static readonly ChangeContext Agent = new("session-a", null, null, "claude", null);

    [Fact]
    public async Task Pending_LiveTasksOnly_ExistingTasksBackfilled_ChangedTextAgain()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();
        var store = new TaskEmbeddingStore(h.Db.Writer, h.Db.Reader);
        var open = await h.Ubt.CreateTaskAsync(new NewTask("DM", "open one", Description: "with a body"),
            ChangeContext.Owner, ct);
        var watch = await h.Ubt.CreateTaskAsync(new NewTask("DM", "watched", Status: ItemStatus.Watch),
            ChangeContext.Owner, ct);
        var doing = await h.Ubt.CreateTaskAsync(new NewTask("DM", "in progress", Status: ItemStatus.InProgress),
            ChangeContext.Owner, ct);
        var waiting = await h.Ubt.CreateTaskAsync(new NewTask("DM", "waiting", Status: ItemStatus.Waiting),
            ChangeContext.Owner, ct);
        var deferred = await h.Ubt.CreateTaskAsync(new NewTask("DM", "deferred", Status: ItemStatus.Deferred),
            ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "done one", Status: ItemStatus.Done), ChangeContext.Owner, ct);
        var dropped = await h.Ubt.CreateTaskAsync(new NewTask("DM", "dropped later"), ChangeContext.Owner, ct);
        await h.Ubt.SetStatusAsync(new TaskRef(dropped.DisplayId), ItemStatus.Dropped, null, "no", ChangeContext.Owner,
            ct);

        var pending = await store.PendingAsync(Model, 10, ct);

        Assert.Equal(
            [
                (open.Id, "open one\nwith a body"), (watch.Id, "watched"), (doing.Id, "in progress"),
                (waiting.Id, "waiting"), (deferred.Id, "deferred")
            ],
            pending.Select(p => (p.TaskId, p.Text)));
        await store.SaveAsync(Model, [.. pending.Select(p => (p, (ReadOnlyMemory<float>)new float[] { 1, 0 }))],
            ChangeContext.Hub, ct);
        Assert.Empty(await store.PendingAsync(Model, 10, ct));
        Assert.Equal(5, (await store.PendingAsync("another-model", 10, ct)).Count);

        await h.Ubt.UpdateTaskAsync(new TaskRef(open.DisplayId), new TaskPatch("open one, renamed"), open.Revision,
            ChangeContext.Owner, ct);

        Assert.Equal([open.Id], (await store.PendingAsync(Model, 10, ct)).Select(p => p.TaskId));
    }

    [Fact]
    public async Task All_EveryVectorWithItsProject_VersionMovesOnlyWithTheVectors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await UbtTestHost.CreateAsync();
        var cs = await h.SeedAsync();
        var other = await h.Ubt.CreateProjectAsync(cs.OrgId, "AG", "Agents Hub", ChangeContext.Owner, ct);
        var a = await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        var b = await h.Ubt.CreateTaskAsync(new NewTask("AG", "b"), ChangeContext.Owner, ct);
        var store = new TaskEmbeddingStore(h.Db.Writer, h.Db.Reader);
        Assert.Equal(new TaskVectorVersion(null, 0), await store.VersionAsync(Model, ct));
        var pending = await store.PendingAsync(Model, 10, ct);
        await store.SaveAsync(Model, [.. pending.Select(p => (p, (ReadOnlyMemory<float>)new[] { 0.6f, 0.8f }))],
            ChangeContext.Hub, ct);
        var before = await store.VersionAsync(Model, ct);
        h.Db.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal([(a.Id, cs.Id), (b.Id, other.Id)],
            (await store.AllAsync(Model, ct)).Select(v => (v.TaskId, v.ProjectId)));
        await h.Ubt.SetStatusAsync(new TaskRef(b.DisplayId), ItemStatus.Done, null, null, ChangeContext.Owner, ct);

        await h.Ubt.UpdateTaskAsync(new TaskRef(a.DisplayId), new TaskPatch(Priority: Priority.P0), a.Revision,
            ChangeContext.Owner, ct);

        // a close or an edit writes no vector, so the index is not rebuilt: the reader drops the closed task
        Assert.Equal([a.Id, b.Id], (await store.AllAsync(Model, ct)).Select(v => v.TaskId));
        Assert.Equal(before, await store.VersionAsync(Model, ct));
        Assert.Equal(0, await store.UnembeddedAsync(Model, cs.Id, ct));
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "new"), ChangeContext.Owner, ct);
        Assert.Equal((1, 0),
            (await store.UnembeddedAsync(Model, cs.Id, ct), await store.UnembeddedAsync(Model, other.Id, ct)));
        await store.SaveAsync(Model,
        [
            .. (await store.PendingAsync(Model, 10, ct)).Select(p => (p, (ReadOnlyMemory<float>)new float[] { 1, 0 }))
        ], ChangeContext.Hub, ct);
        Assert.Equal(3, (await store.VersionAsync(Model, ct)).Rows);
        Assert.NotEqual(before, await store.VersionAsync(Model, ct));
    }

    [Fact]
    public async Task DiscoveredFrom_Named_ElseTheSessionsClaim_ElseNone()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();
        var held = await h.Ubt.CreateTaskAsync(new NewTask("DM", "held"), ChangeContext.Owner, ct);
        var named = await h.Ubt.CreateTaskAsync(new NewTask("DM", "named"), ChangeContext.Owner, ct);
        var others = await h.Ubt.CreateTaskAsync(new NewTask("DM", "another session's"), ChangeContext.Owner, ct);
        await h.Ubt.ClaimAsync(new TaskRef(held.DisplayId), false, Agent, ct);
        await h.Ubt.ClaimAsync(new TaskRef(others.DisplayId), false, Agent with { Session = "session-b" }, ct);

        var fromClaim =
            await h.Ubt.CreateTaskAsync(new NewTask("DM", "found while working", FromClaim: true), Agent, ct);
        var fromNamed = await h.Ubt.CreateTaskAsync(
            new NewTask("DM", "found from a named one", DiscoveredFrom: new TaskRef(named.DisplayId), FromClaim: true),
            Agent, ct);
        var noClaim = await h.Ubt.CreateTaskAsync(new NewTask("DM", "a session holding nothing", FromClaim: true),
            Agent with { Session = "session-c" }, ct);
        var notAsked = await h.Ubt.CreateTaskAsync(new NewTask("DM", "the site's add"), Agent, ct);

        Assert.Equal([held.DisplayId], await OriginsAsync(fromClaim));
        Assert.Equal([named.DisplayId], await OriginsAsync(fromNamed));
        Assert.Empty(await OriginsAsync(noClaim));
        Assert.Empty(await OriginsAsync(notAsked));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Ubt.CreateTaskAsync(new NewTask("DM", "from nowhere", DiscoveredFrom: new TaskRef("DM-99")), Agent, ct));

        async Task<IReadOnlyList<string>> OriginsAsync(TaskView t)
        {
            return
            [
                .. (await h.Ubt.LinksAsync(new TaskRef(t.DisplayId), ct))
                .Where(l => l.Type == LinkTypes.DiscoveredFrom && l.From == t.DisplayId).Select(l => l.To)
            ];
        }
    }

    [Fact]
    public async Task DiscoveredFrom_Claim_NewestInProgressOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await UbtTestHost.CreateAsync(
            new FakeTimeProvider(DateTimeOffset.Parse("2026-10-17T08:00:00Z", CultureInfo.InvariantCulture)));
        await h.SeedAsync();
        var older = await h.Ubt.CreateTaskAsync(new NewTask("DM", "older claim"), ChangeContext.Owner, ct);
        var newer = await h.Ubt.CreateTaskAsync(new NewTask("DM", "newer claim"), ChangeContext.Owner, ct);
        await h.Ubt.ClaimAsync(new TaskRef(older.DisplayId), false, Agent, ct);
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var held = await h.Ubt.ClaimAsync(new TaskRef(newer.DisplayId), false, Agent, ct);

        var first = await h.Ubt.CreateTaskAsync(new NewTask("DM", "found while on the newer", FromClaim: true), Agent,
            ct);
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var waiting = await h.Ubt.SetStatusAsync(new TaskRef(newer.DisplayId), ItemStatus.Waiting, held.Revision, null,
            Agent, ct);
        var second = await h.Ubt.CreateTaskAsync(new NewTask("DM", "found after the newer waits", FromClaim: true),
            Agent, ct);

        Assert.Equal("session-a", waiting.ClaimedBy);
        Assert.Equal([newer.DisplayId], await OriginsAsync(first));
        Assert.Equal([older.DisplayId], await OriginsAsync(second));

        async Task<IReadOnlyList<string>> OriginsAsync(TaskView t)
        {
            return
            [
                .. (await h.Ubt.LinksAsync(new TaskRef(t.DisplayId), ct))
                .Where(l => l.Type == LinkTypes.DiscoveredFrom && l.From == t.DisplayId).Select(l => l.To)
            ];
        }
    }
}