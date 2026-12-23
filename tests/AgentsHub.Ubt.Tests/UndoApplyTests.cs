using static AgentsHub.Ubt.Tests.UndoKit;

namespace AgentsHub.Ubt.Tests;

public sealed class UndoApplyTests
{
    [Fact]
    public async Task Apply_Priority_RevertsAndRecords()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a", Priority.P1);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P2), t.Revision, Site, Ct);

        var r = await ApplyAsync(h);

        Assert.Equal((1, 0, Priority.P1), (r.Reverted, r.Kept, Assert.Single(r.Tasks).Priority));
        var last = (await h.LogAsync())[^1];
        Assert.Equal(("site:abcd", "owner"), (last.Session, last.Agent));
        Assert.Contains("\"priority\"", last.Changed, StringComparison.Ordinal);
        Assert.Empty((await PreviewAsync(h)).Steps);
        Assert.Empty(await h.VerifyLogAsync());
    }

    [Fact]
    public async Task Apply_UnconfirmedConflictKept_RestReverted_ConfirmedReverted()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a", Priority.P1);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P2, Title: "mine"),
            t.Revision, Site, Ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("agent"), t.Revision, Agent, Ct);

        var r = await ApplyAsync(h);

        Assert.Equal((1, 1), (r.Reverted, r.Kept));
        Assert.Equal((Priority.P1, "agent"), ((await GetAsync(h, "DM-1")).Priority, (await GetAsync(h, "DM-1")).Title));
    }

    [Fact]
    public async Task Apply_ConfirmedConflict_Reverted()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("mine"), t.Revision, Site, Ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("agent"), t.Revision, Agent, Ct);

        await ApplyAsync(h, 1, UndoDirection.Undo, new UndoFieldRef("task", t.Id, "title"));

        Assert.Equal("a", (await GetAsync(h, "DM-1")).Title);
    }

    [Fact]
    public async Task Apply_StaleRevision_Conflict_NothingWritten()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("mine"), t.Revision, Site, Ct);
        var p = await PreviewAsync(h);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P0), t.Revision, Agent, Ct);
        var before = (await h.LogAsync()).Count;

        await Assert.ThrowsAsync<StaleTasksException>(() =>
            h.Ubt.ApplyUndoAsync(UndoDirection.Undo, Inputs(p), Site, Ct));

        Assert.Equal(before, (await h.LogAsync()).Count);
        Assert.Single((await PreviewAsync(h)).Steps);
    }

    [Fact]
    public async Task Apply_BulkWrite_OneStep()
    {
        await using var h = await HostAsync();
        var pairs = new List<TaskAt>();
        for (var i = 1; i <= 3; i++)
            pairs.Add(new TaskAt(new TaskRef($"DM-{i}"), (await TaskAsync(h, $"t{i}")).Revision));
        await h.Ubt.SetPriorityManyAtAsync(pairs, Priority.P0, Site, Ct);

        var r = await ApplyAsync(h);

        Assert.Equal(3, r.Reverted);
        Assert.All(r.Tasks, x => Assert.Equal(Priority.P2, x.Priority));
        Assert.Single((await h.LogAsync()).Where(x => x.Seq > 0).Select(x => x.WriteId).Distinct().TakeLast(1));
    }

    [Fact]
    public async Task Apply_LabelAddAndRemove_RevertBothWays()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        t = await h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "xx", true, t.Revision, Site, Ct);
        await ApplyAsync(h);
        Assert.DoesNotContain("xx", (await GetAsync(h, "DM-1")).Labels);

        t = await h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "yy", true, (await GetAsync(h, "DM-1")).Revision, Agent,
            Ct);
        await h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "yy", false, t.Revision, Site, Ct);
        await ApplyAsync(h);

        Assert.Contains("yy", (await GetAsync(h, "DM-1")).Labels);
    }

    [Fact]
    public async Task Apply_LabelAddedAgainAfterThePreview_Skipped_IndexHolds()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        t = await h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "yy", true, t.Revision, Agent, Ct);
        await h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "yy", false, t.Revision, Site, Ct);
        var p = await PreviewAsync(h);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "yy", true, Agent, Ct);

        var r = await h.Ubt.ApplyUndoAsync(UndoDirection.Undo, Inputs(p), Site, Ct);

        Assert.Equal((0, 1), (r.Reverted, r.Kept));
        Assert.Contains("yy", (await GetAsync(h, "DM-1")).Labels);
    }

    [Fact]
    public async Task Apply_LinkCreate_RemovedHiddenReadinessRecomputed_RemovalRestored()
    {
        await using var h = await HostAsync();
        var a = await TaskAsync(h, "a");
        await TaskAsync(h, "b");
        await h.Ubt.AddLinkAtAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, true, a.Revision, Site,
            Ct);
        Assert.True((await GetAsync(h, "DM-2")).IsBlocked || (await GetAsync(h, "DM-1")).IsBlocked);

        await ApplyAsync(h);

        Assert.False((await GetAsync(h, "DM-2")).IsBlocked || (await GetAsync(h, "DM-1")).IsBlocked);
        Assert.Equal(0, (await h.Ubt.TaskLinksAsync(new TaskRef("DM-1"), 10, null, Ct)).Total);
        Assert.Empty(await h.VerifyLogAsync());
    }

    [Fact]
    public async Task Apply_LinkRemoval_Restored_CycleRefused()
    {
        await using var h = await HostAsync();
        await TaskAsync(h, "a");
        await TaskAsync(h, "b");
        var id = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, Agent, Ct);
        await h.Ubt.RemoveLinkAtAsync(new TaskRef("DM-1"), id, (await GetAsync(h, "DM-1")).Revision, Site, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), LinkTypes.Blocks, Agent, Ct);

        var line = (await PreviewAsync(h)).Steps.Single().Changes.Single();
        Assert.Equal((true, false), (line.Conflict, line.Confirmable));
        await ApplyAsync(h);
        Assert.Equal(1, (await h.Ubt.TaskLinksAsync(new TaskRef("DM-1"), 10, null, Ct)).Total);
    }

    [Fact]
    public async Task Apply_TaskCreate_Dropped_SideRowsUntouched()
    {
        await using var h = await HostAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "mine", Labels: ["brand-new"]), Site, Ct);

        await ApplyAsync(h);

        var t = await GetAsync(h, "DM-1");
        Assert.Equal((ItemStatus.Dropped, "undone"), (t.Status, t.ClosedReason));
        Assert.Equal("DM-2", (await TaskAsync(h, "next")).DisplayId);
        Assert.Empty(await h.VerifyLogAsync());
    }

    [Fact]
    public async Task Apply_StatusUnit_RestoredTogether()
    {
        await using var h = await HostAsync();
        await TaskAsync(h, "a");
        var t = await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, Agent, Ct);
        await h.Ubt.SetStatusAsync(new TaskRef("DM-1"), ItemStatus.Done, t.Revision, "shipped", Site, Ct);

        await ApplyAsync(h);

        var back = await GetAsync(h, "DM-1");
        Assert.Equal((ItemStatus.InProgress, (DateTimeOffset?)null, (string?)null, "s1"),
            (back.Status, back.ClosedAt, back.ClosedReason, back.ClaimedBy));
        Assert.True(back.Revision > t.Revision + 1);
    }

    [Fact]
    public async Task Apply_TwoSteps_EndAtTheFirstValue()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a", Priority.P1);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P2), t.Revision, Site,
            Ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P3), t.Revision, Site, Ct);

        var r = await ApplyAsync(h, 2);

        Assert.Equal((2, Priority.P1), (r.Reverted, (await GetAsync(h, "DM-1")).Priority));
    }

    [Fact]
    public async Task Apply_Redo_PutsTheOwnerValuesBack()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a", Priority.P1);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P2), t.Revision, Site, Ct);
        await ApplyAsync(h);

        await ApplyAsync(h, 1, UndoDirection.Redo);

        Assert.Equal(Priority.P2, (await GetAsync(h, "DM-1")).Priority);
        Assert.Single((await PreviewAsync(h)).Steps);
        Assert.Empty((await PreviewAsync(h, 1, UndoDirection.Redo)).Steps);
    }

    [Fact]
    public async Task Apply_StepNoLongerOnTop_Refused()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("mine"), t.Revision, Site, Ct);
        var p = await PreviewAsync(h);
        await h.Ubt.ApplyUndoAsync(UndoDirection.Undo, Inputs(p), Site, Ct);

        await Assert.ThrowsAsync<UndoStackChangedException>(() =>
            h.Ubt.ApplyUndoAsync(UndoDirection.Undo, Inputs(p), Site, Ct));
    }

    [Fact]
    public async Task Apply_ReleaseUndone_ClaimBack()
    {
        await using var h = await HostAsync();
        await TaskAsync(h, "a");
        var t = await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, Agent, Ct);
        await h.Ubt.ReleaseAtAsync(new TaskRef("DM-1"), t.Revision, Site, Ct);

        await ApplyAsync(h);

        Assert.Equal(("s1", ItemStatus.InProgress),
            ((await GetAsync(h, "DM-1")).ClaimedBy, (await GetAsync(h, "DM-1")).Status));
    }

    [Fact]
    public async Task Apply_OverMaxBulkTasks_Refused_NothingWritten()
    {
        await using var h = await HostAsync();
        var pairs = new List<TaskAt>();
        for (var i = 1; i <= UbtService.MaxBulk; i++)
            pairs.Add(new TaskAt(new TaskRef($"DM-{i}"), (await TaskAsync(h, $"t{i}")).Revision));
        var extra = await TaskAsync(h, "extra");
        await h.Ubt.SetPriorityManyAtAsync(pairs, Priority.P0, Site, Ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef(extra.DisplayId), new TaskPatch("x"), extra.Revision, Site, Ct);
        var newest = await PreviewAsync(h);
        var older = (await h.Ubt.UndoPreviewAsync(UndoDirection.Undo, 2, Ct)).Steps;
        var bulkTasks = (await h.Ubt.ListAsync(new TaskQuery(null, null, null, 200), Ct))
            .Where(x => x.Priority == Priority.P0)
            .Select(x => new TaskAt(new TaskRef(x.DisplayId), x.Revision)).ToList();
        var bulkWrite = (await h.LogAsync()).Select(r => r.WriteId).OfType<long>().Distinct().TakeLast(2).First();
        var steps = Inputs(newest).Append(new UndoStepInput(bulkWrite, bulkTasks, [])).ToList();
        var before = (await h.LogAsync()).Count;

        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.ApplyUndoAsync(UndoDirection.Undo, steps, Site, Ct));
        Assert.Contains("101 tasks", ex.Message, StringComparison.Ordinal);

        Assert.Single(older);
        Assert.Equal(before, (await h.LogAsync()).Count);
    }

    [Fact]
    public async Task Touched_task_create_refused_step_leaves_stack()
    {
        await using var h = await HostAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "mine", Labels: ["brand-new"], Notes: ["first"]), Site, Ct);
        var t = await GetAsync(h, "DM-1");
        await h.Ubt.AddNoteAtAsync(new TaskRef("DM-1"), "agent note", t.Revision, Agent, Ct);

        var r = await ApplyAsync(h);

        var after = await GetAsync(h, "DM-1");
        Assert.Equal((0, ItemStatus.Open, true), (r.Reverted, after.Status, after.Labels.Contains("brand-new")));
        Assert.Equal(2, (await h.Ubt.NotesPageAsync(new TaskRef("DM-1"), 0, 10, Ct)).Total);
        Assert.Empty((await PreviewAsync(h)).Steps);
    }

    [Fact]
    public async Task Apply_TaskCreateTouchedByTheOwnersCli_Refused()
    {
        await using var h = await HostAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "mine"), Site, Ct);
        var t = await GetAsync(h, "DM-1");
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Description: "from the cli"), t.Revision,
            ChangeContext.Owner with { Session = "cli-1" }, Ct);

        var line = (await PreviewAsync(h)).Steps.Single().Changes.Single(c => c.Entity == "task");
        var r = await ApplyAsync(h);

        Assert.Equal((true, false, 0), (line.Conflict, line.Confirmable, r.Reverted));
        Assert.Equal(ItemStatus.Open, (await GetAsync(h, "DM-1")).Status);
    }

    [Fact]
    public async Task Apply_ClientLeavesOutATask_Stale_NothingWritten()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("mine"), t.Revision, Site, Ct);
        var p = await PreviewAsync(h);
        var before = (await h.LogAsync()).Count;

        await Assert.ThrowsAsync<StaleTasksException>(() =>
            h.Ubt.ApplyUndoAsync(UndoDirection.Undo, [new UndoStepInput(p.Steps[0].WriteId, [], [])], Site, Ct));

        Assert.Equal(before, (await h.LogAsync()).Count);
    }

    [Fact]
    public async Task Apply_StepPastTheBulkCap_ShownRefused_LeavesTheStack()
    {
        await using var h = await HostAsync();
        var pairs = new List<TaskAt>();
        for (var i = 1; i <= UbtService.MaxBulk; i++)
            pairs.Add(new TaskAt(new TaskRef($"DM-{i}"), (await TaskAsync(h, $"t{i}")).Revision));
        var extra = await TaskAsync(h, "extra");
        await h.Ubt.SetPriorityManyAtAsync(pairs, Priority.P0, Site, Ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef(extra.DisplayId), new TaskPatch(Priority: Priority.P0), extra.Revision,
            Site, Ct);
        await h.ExecAsync(
            "UPDATE log_Change SET WriteId = (SELECT max(WriteId) FROM log_Change) WHERE WriteId = (SELECT max(WriteId) FROM log_Change WHERE WriteId < (SELECT max(WriteId) FROM log_Change))");

        var p = await PreviewAsync(h);
        var r = await ApplyAsync(h);

        var step = Assert.Single(p.Steps);
        Assert.All(step.Changes, c => Assert.Equal((true, false), (c.Conflict, c.Confirmable)));
        Assert.Equal((0, UbtService.MaxBulk + 1), (r.Reverted, r.Kept));
        Assert.Equal(Priority.P0, (await GetAsync(h, "DM-1")).Priority);
        Assert.Empty((await PreviewAsync(h)).Steps);
    }

    [Fact]
    public async Task Apply_LinkRemovedThenAddedAgain_TwinSkipped()
    {
        await using var h = await HostAsync();
        await TaskAsync(h, "a");
        await TaskAsync(h, "b");
        var id = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), "relates", Agent, Ct);
        await h.Ubt.RemoveLinkAtAsync(new TaskRef("DM-1"), id, (await GetAsync(h, "DM-1")).Revision, Site, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), "relates", Agent, Ct);

        var line = (await PreviewAsync(h)).Steps.Single().Changes.Single();
        var r = await ApplyAsync(h);

        Assert.Equal((true, false, 0), (line.Conflict, line.Confirmable, r.Reverted));
        Assert.Equal(1, (await h.Ubt.TaskLinksAsync(new TaskRef("DM-1"), 10, null, Ct)).Total);
    }

    [Fact]
    public async Task Redo_OfEachCreateKind_ShowsItAgain()
    {
        await using var h = await HostAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "mine"), Site, Ct);
        await TaskAsync(h, "b");
        var t = await GetAsync(h, "DM-1");
        t = await h.Ubt.AddLinkAtAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, true, t.Revision,
            Site, Ct);
        await h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "zz", true, t.Revision, Site, Ct);

        await ApplyAsync(h, 3);
        var undone = await GetAsync(h, "DM-1");
        await ApplyAsync(h, 3, UndoDirection.Redo);

        var back = await GetAsync(h, "DM-1");
        Assert.Equal((ItemStatus.Dropped, false), (undone.Status, undone.Labels.Contains("zz")));
        Assert.Equal((ItemStatus.Open, true), (back.Status, back.Labels.Contains("zz")));
        Assert.Equal(1, (await h.Ubt.TaskLinksAsync(new TaskRef("DM-1"), 10, null, Ct)).Total);
        Assert.True((await GetAsync(h, "DM-2")).IsBlocked || back.IsBlocked);
        Assert.Empty(await h.VerifyLogAsync());
    }

    [Fact]
    public async Task Apply_ReclaimedRelease_KeptUnlessConfirmed()
    {
        await using var h = await HostAsync();
        await TaskAsync(h, "a");
        var t = await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, Agent, Ct);
        await h.Ubt.ReleaseAtAsync(new TaskRef("DM-1"), t.Revision, Site, Ct);
        await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, new ChangeContext("s2", null, null, "a2", null), Ct);

        var kept = await ApplyAsync(h);
        Assert.Equal(("s2", 0), ((await GetAsync(h, "DM-1")).ClaimedBy, kept.Reverted));

        t = await GetAsync(h, "DM-1");
        await h.Ubt.ReleaseAtAsync(new TaskRef("DM-1"), t.Revision, Site, Ct);
        await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, new ChangeContext("s3", null, null, "a3", null), Ct);
        await ApplyAsync(h, 1, UndoDirection.Undo, new UndoFieldRef("task", t.Id, "status"));
        Assert.Equal("s2", (await GetAsync(h, "DM-1")).ClaimedBy);
    }

    [Fact]
    public async Task Preview_SchemaRows_AreNoConflict_NorATouch()
    {
        await using var h = await HostAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "mine"), Site, Ct);
        await h.ExecAsync("""
                          INSERT INTO log_Change (At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId)
                          SELECT At + 1, Entity, EntityId, 'schema', After, '[]', NULL, NULL, NULL, NULL, NULL, OrgId, ProjectId, NULL FROM log_Change
                          WHERE Entity = 'task' ORDER BY Seq DESC LIMIT 1
                          """);

        var create = (await PreviewAsync(h)).Steps.Single().Changes.Single(c => c.Entity == "task");

        Assert.False(create.Conflict);
    }

    [Fact]
    public async Task Preview_SameStackForTwoReaders_AndAfterARestart()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("mine"), t.Revision, Site, Ct);

        var a = await PreviewAsync(h);
        var b = await PreviewAsync(h);
        await h.RestartAsync();
        var c = await PreviewAsync(h);

        Assert.Equal(a.Steps.Single().WriteId, b.Steps.Single().WriteId);
        Assert.Equal(a.Steps.Single().WriteId, c.Steps.Single().WriteId);
        Assert.Equal(a.Steps.Single().Changes.Single().Text, c.Steps.Single().Changes.Single().Text);
    }
}