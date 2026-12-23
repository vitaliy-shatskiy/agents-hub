namespace AgentsHub.Ubt.Tests;

public sealed class TaskLiveTests
{
    private static ChangeContext AgentWith(long tokens)
    {
        return new ChangeContext("s1", null, null, "a1", tokens);
    }

    private static async Task<long> NewestSeqAsync(UbtTestHost h)
    {
        return (await h.LogAsync())[^1].Seq;
    }

    [Fact]
    public async Task Provenance_CreatedLastVersionsTokens()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var t = await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), AgentWith(100), ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("b"), t.Revision, ChangeContext.Owner, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), "n", AgentWith(50), ct);

        var p = (await h.Ubt.ProvenanceAsync([t.Id], ct))[t.Id];

        Assert.Equal(("a1", "owner", 2), (p.Created.Agent, p.LastChange.Agent, p.Versions));
        // a write's tokens count once: the create (task and its by-agent label) 100, the note 50
        Assert.Equal(150, p.AgentTokens);
    }

    [Fact]
    public async Task Provenance_OneWriteOfThreeRows_CountsTokensOnce()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var before = (await h.LogAsync()).Count;
        var t = await h.Ubt.CreateTaskAsync(new NewTask("DM", "a", Notes: ["n"]), AgentWith(70), ct);
        var rows = (await h.LogAsync()).Skip(before).Where(r => r.Entity is "task" or "task-label" or "note").ToList();
        Assert.Equal(3, rows.Count);
        Assert.Single(rows.Select(r => r.WriteId).Distinct());

        Assert.Equal(70, (await h.Ubt.ProvenanceAsync([t.Id], ct))[t.Id].AgentTokens);
    }

    [Fact]
    public async Task Provenance_AgentClosesBlocker_NotThisTasksTokens()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var a = await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        var b = await h.Ubt.CreateTaskAsync(new NewTask("DM", "blocker"), ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), LinkTypes.Blocks, ChangeContext.Owner, ct);

        await h.Ubt.SetStatusAsync(new TaskRef("DM-2"), ItemStatus.Done, null, null, AgentWith(50), ct);

        var p = await h.Ubt.ProvenanceAsync([a.Id, b.Id], ct);
        Assert.False((await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).IsBlocked);
        Assert.Equal((0L, 50L), (p[a.Id].AgentTokens, p[b.Id].AgentTokens));
    }

    [Fact]
    public async Task Provenance_RecomputeRow_NotTheLastChange()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "blocker"), ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        var a = await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("edited"), a.Revision, ChangeContext.Owner, ct);
        await h.Ubt.SetStatusAsync(new TaskRef("DM-2"), ItemStatus.Done, null, null, AgentWith(1), ct);
        Assert.False((await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).IsBlocked);

        var p = (await h.Ubt.ProvenanceAsync([a.Id], ct))[a.Id];

        Assert.Equal("owner", p.LastChange.Agent);
        Assert.Equal(4, p.Versions);
    }

    [Fact]
    public async Task ChangedTasks_NoteLabelLink_MapToTask()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var tasks = new List<TaskView>();
        foreach (var i in Enumerable.Range(1, 5))
            tasks.Add(await h.Ubt.CreateTaskAsync(new NewTask("DM", $"t{i}"), ChangeContext.Owner, ct));
        var n = await NewestSeqAsync(h);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), "note", ChangeContext.Owner, ct);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-2"), "xx", true, ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-4"), "related", ChangeContext.Owner, ct);
        var until = await NewestSeqAsync(h);

        var changed = await h.Ubt.ChangedTaskIdsAsync(n, until, 200, ct);
        var none = await h.Ubt.ChangedTaskIdsAsync(until, until + 10, 200, ct);

        Assert.Equal(tasks.Take(4).Select(t => t.Id), changed.Ids);
        Assert.Equal((until, false), (changed.UntilSeq, changed.Truncated));
        Assert.Empty(none.Ids);
        Assert.Equal((until, false), (none.UntilSeq, none.Truncated));
    }

    [Fact]
    public async Task ChangedTasks_OverCap_Truncated()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var n = await NewestSeqAsync(h);
        foreach (var i in Enumerable.Range(1, 201))
            await h.Ubt.CreateTaskAsync(new NewTask("DM", $"t{i}"), ChangeContext.Owner, ct);
        var until = await NewestSeqAsync(h);

        var capped = await h.Ubt.ChangedTaskIdsAsync(n, until, 200, ct);
        var exact = await h.Ubt.ChangedTaskIdsAsync(n + 1, until, 200, ct);

        Assert.Equal((200, true), (capped.Ids.Count, capped.Truncated));
        Assert.Equal((200, false), (exact.Ids.Count, exact.Truncated));
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.ChangedTaskIdsAsync(n, until, 201, ct));
    }

    [Fact]
    public async Task Activity_ProjectScoped_NewestFirst()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var work = await h.Ubt.CreateOrgAsync("Work", DataClass.Work, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(work, "AG", "Agents Hub", ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "c"), ChangeContext.Owner, ct);
        var ah = await h.Ubt.CreateTaskAsync(new NewTask("AG", "a"), ChangeContext.Owner, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), "on cs", AgentWith(1), ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("AG-1"), new TaskPatch("a2"), ah.Revision, ChangeContext.Owner, ct);

        var cs = await h.Ubt.ActivityAsync(["DM"], null, 100, null, null, ct);
        var agents = await h.Ubt.ActivityAsync(null, null, 100, AuthorKind.Agent, null, ct);
        var page = await h.Ubt.ActivityAsync(null, null, 1, null, null, ct);

        Assert.All(cs.Items, i => Assert.Equal("DM", i.ProjectKey));
        Assert.Equal(cs.Items.Select(i => i.Change.Seq).OrderDescending(), cs.Items.Select(i => i.Change.Seq));
        Assert.Equal(("note", "on cs", "DM-1"),
            (cs.Items[0].Change.Kind, cs.Items[0].Change.Text, cs.Items[0].TaskDisplayId));
        Assert.Equal(("task", "DM-1"), (cs.Items[1].Change.Kind, cs.Items[1].TaskDisplayId));
        Assert.Equal(2, cs.Items.Count);
        Assert.Equal(["on cs"], agents.Items.Select(i => i.Change.Text));
        Assert.Equal(("AG-1", true), (page.Items.Single().TaskDisplayId, page.HasMore));
    }
}