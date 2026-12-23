using static AgentsHub.Sessions.Tests.SessionTestHost;

namespace AgentsHub.Sessions.Tests;

public class SessionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ack_AdvancesMark_OnlyForward()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("first");

        var first = await h.DeliverAsync(S1);
        Assert.Equal(["DM-1,new Task P2,owner"], Rows(first.Text, "changed"));
        Assert.Contains("  since: null\n", first.Text);
        var mark = await h.MarkAsync();
        Assert.Equal(first.LastSeq, mark);

        await h.TaskAsync("second");
        var peek = await h.Sessions.PeekAsync(At(S2), Ct);
        Assert.Equal(["DM-2,new Task P2,owner"], Rows(peek.Text, "changed"));
        Assert.Equal(mark, await h.MarkAsync());

        var second = await h.DeliverAsync(S2);
        Assert.Equal(peek.Text, second.Text);
        Assert.True(await h.MarkAsync() > mark);

        var third = await h.DeliverAsync(S1);
        Assert.DoesNotContain("changed[", third.Text);
        Assert.Equal(second.LastSeq, third.LastSeq);
        Assert.Equal(second.LastSeq, await h.MarkAsync());
    }

    [Fact]
    public async Task Start_WithoutDelivery_ShowsTheChangesAgain()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("first");

        var lost = await h.StartAsync(S1);
        var next = await h.StartAsync(S2);

        Assert.Equal(["DM-1,new Task P2,owner"], Rows(lost.Text, "changed"));
        Assert.Equal(["DM-1,new Task P2,owner"], Rows(next.Text, "changed"));
        Assert.Equal(lost.LastSeq, next.LastSeq);
        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM sess_CapsuleMark"));

        await h.AckAsync(S2, next.LastSeq);
        Assert.Equal(next.LastSeq, await h.MarkAsync());
        Assert.DoesNotContain("changed[", (await h.StartAsync(S1)).Text);
    }

    [Fact]
    public async Task Ack_PastTheNewestChange_StopsAtIt()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("first");
        var capsule = await h.StartAsync(S1);

        await h.AckAsync(S1, long.MaxValue);
        await h.AckAsync(S1, 0);
        await h.AckAsync(S1, -5);

        Assert.Equal(capsule.LastSeq, await h.MarkAsync());
        await h.TaskAsync("later");
        Assert.Equal(["DM-2,new Task P2,owner"], Rows((await h.StartAsync(S1)).Text, "changed"));
    }

    [Fact]
    public async Task Ack_OutsideEveryProject_ChangesNothing()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("first");

        await h.AckAsync(S1, 1, @"D:\elsewhere\proj");
        await h.AckAsync(S1, 1, " ");
        await h.AckAsync(S1, 1, "");

        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM sess_CapsuleMark"));
    }

    [Fact]
    public async Task Ack_NeverMovesMarkBackward()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("first");
        h.Pause.Armed = true;
        var slow = h.StartAsync(S1); // reads the feed, then waits inside ReadyAsync
        await Task.WhenAny(h.Pause.Entered.Task, slow);
        Assert.True(h.Pause.Entered.Task.IsCompleted, "the slow start never reached ReadyAsync");

        await h.TaskAsync("later");
        var fast = await h.DeliverAsync(S2);
        h.Pause.Release.SetResult();
        var slowResult = await slow;
        await h.AckAsync(S1, slowResult.LastSeq); // the older capsule is acknowledged last

        Assert.True(slowResult.LastSeq < fast.LastSeq);
        Assert.Equal(fast.LastSeq, await h.MarkAsync());
    }

    [Fact]
    public async Task MarkSeen_MovesTheMarkToThatPosition_WhatCameAfterStaysNews()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("first");
        var history = (await h.StartAsync(S1)).LastSeq;
        // written between the bulk write and its mark: an add racing an import
        await h.TaskAsync("second");

        await h.Sessions.MarkSeenAsync("DM", history, Agent(S1), Ct);

        Assert.Equal(history, await h.MarkAsync());
        Assert.Equal(["DM-2,new Task P2,owner"], Rows((await h.StartAsync(S2)).Text, "changed"));
    }

    [Fact]
    public async Task MarkSeen_NeverMovesTheMarkBackward_NorPastTheNewestChange()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("first");
        var older = (await h.StartAsync(S1)).LastSeq;
        await h.TaskAsync("second");
        var delivered = await h.DeliverAsync(S2);
        Assert.True(delivered.LastSeq > older);

        await h.Sessions.MarkSeenAsync("DM", older, Agent(S1), Ct);
        Assert.Equal(delivered.LastSeq, await h.MarkAsync());

        await h.Sessions.MarkSeenAsync("DM", long.MaxValue, Agent(S1), Ct);
        Assert.Equal(delivered.LastSeq, await h.MarkAsync());
    }

    [Fact]
    public async Task MarkSeen_UnknownProject_NotFound_NoPosition_NoMark()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("first");

        await Assert.ThrowsAsync<NotFoundException>(() => h.Sessions.MarkSeenAsync("NOPE", 1, Agent(S1), Ct));
        await h.Sessions.MarkSeenAsync("DM", 0, Agent(S1), Ct);

        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM sess_CapsuleMark"));
    }

    [Fact]
    public async Task WarmUp_WritesNothing_WithAndWithoutAProject()
    {
        await using var h = await CreateAsync();
        await h.Sessions.WarmUpAsync(Ct);
        await h.SeedAsync();
        await h.TaskAsync("first");
        var logged = (await h.Db.LogAsync()).Count;

        await h.Sessions.WarmUpAsync(Ct);

        Assert.Equal(logged, (await h.Db.LogAsync()).Count);
        Assert.Equal(0,
            await h.Db.ScalarAsync(
                "SELECT (SELECT count(*) FROM sess_Session) + (SELECT count(*) FROM sess_CapsuleMark)"));
        Assert.Equal(["DM-1,new Task P2,owner"],
            Rows((await h.StartAsync(S1)).Text, "changed"));
    }

    [Fact]
    public async Task NeedsOwnerTask_NotInCapsule()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "owner call", Labels: ["needs-owner"]), ChangeContext.Owner,
            Ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "owner wip", Labels: ["needs-owner"]), ChangeContext.Owner,
            Ct);
        await h.Ubt.ClaimAsync(TaskRef.Parse("DM-2"), false, Agent(S1), Ct);
        await h.Ubt.AddNoteAsync(TaskRef.Parse("DM-1"), "context", ChangeContext.Owner, Ct);
        await h.TaskAsync("visible");

        var r = await h.StartAsync(S1);

        Assert.DoesNotMatch(@"DM-[12]\b", r.Text);
        Assert.Equal(["DM-3,new Task P2,owner"], Rows(r.Text, "changed"));
        Assert.Equal(["DM-3,P2,null,visible"], Rows(r.Text, "ready"));
        Assert.DoesNotContain("mine[", r.Text);
    }

    [Fact]
    public async Task UnknownCwd_GivesProjectlessCapsuleWithHint()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("mine");
        await h.TaskAsync("theirs");
        await h.Ubt.ClaimAsync(TaskRef.Parse("DM-1"), false, Agent(S1), Ct);
        await h.Ubt.ClaimAsync(TaskRef.Parse("DM-2"), false, Agent(S2), Ct);
        const string elsewhere = @"D:\elsewhere\proj";

        var r = await h.StartAsync(S1, elsewhere);

        Assert.Null(r.ProjectKey);
        Assert.Equal(0, r.LastSeq);
        Assert.StartsWith("capsule:\n  project: \"-\"\n", r.Text);
        Assert.Equal([$"DM-1,in_progress,{Toon.Scalar("s:" + S1[..8])},mine"], Rows(r.Text, "mine"));
        Assert.DoesNotContain("changed[", r.Text);
        Assert.DoesNotContain("ready[", r.Text);
        Assert.Contains("\npointers: ", r.Text);
        Assert.EndsWith(Toon.Line("hint", $"aghub project add --key <KEY> --name <name> --path {elsewhere}") + "\n",
            r.Text);
        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM sess_CapsuleMark"));
        Assert.Equal(1,
            await h.Db.ScalarAsync("SELECT count(*) FROM sess_Session WHERE SessionKey = $k AND ProjectId IS NULL",
                ("$k", S1)));
    }

    [Fact]
    public async Task Placeholder_ResolvesForSevenDays_RemappingIsIdempotent_AnotherTaskRefused()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        var task = await h.TaskAsync("offline");
        var other = await h.TaskAsync("other");

        await h.Sessions.MapPlaceholderAsync("DM-?a1b2c3", task.Id, S1, Agent(S1), Ct);
        await h.Sessions.MapPlaceholderAsync("DM-?a1b2c3", task.Id, S1, Agent(S1), Ct);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Sessions.MapPlaceholderAsync("DM-?a1b2c3", other.Id, S1, Agent(S1), Ct));

        Assert.Equal(task.Id, await h.Sessions.ResolvePlaceholderAsync("DM-?a1b2c3", Ct));
        Assert.Null(await h.Sessions.ResolvePlaceholderAsync("DM-?zzzzzz", Ct));
        h.Db.Time.Advance(SessionService.PlaceholderLifetime);
        Assert.Equal(task.Id, await h.Sessions.ResolvePlaceholderAsync("DM-?a1b2c3", Ct));
        h.Db.Time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Null(await h.Sessions.ResolvePlaceholderAsync("DM-?a1b2c3", Ct));
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM sess_PlaceholderMap"));
    }

    [Fact]
    public async Task Heartbeat_ReturnsPlaceholderLinesOnce()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        var task = await h.TaskAsync("offline");
        await h.StartAsync(S1);
        await h.AddPlaceholderAsync("DM-?a1b2c3", task.Id, S1);
        await h.AddPlaceholderAsync("DM-?zz9zz9", task.Id, S2);

        var peek = await h.Sessions.PeekAsync(At(S1), Ct);
        Assert.Equal(["DM-?a1b2c3,DM-1"], Rows(peek.Text, "ids"));

        h.Db.Time.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(["DM-?a1b2c3 -> DM-1"], await h.Sessions.HeartbeatAsync(S1, Agent(S1), Ct));
        Assert.Empty(await h.Sessions.HeartbeatAsync(S1, Agent(S1), Ct));

        Assert.DoesNotContain("ids[", (await h.Sessions.PeekAsync(At(S1), Ct)).Text);
        Assert.Equal(h.Db.Time.GetUtcNow().ToUnixTimeMilliseconds(),
            await h.Db.ScalarAsync("SELECT LastSeenAt FROM sess_Session WHERE SessionKey = $k", ("$k", S1)));
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM sess_PlaceholderMap WHERE AckedAt IS NULL"));
    }

    [Fact]
    public async Task Changed_DescribesEachKindOfChange_LatestPerEntityNewestFirst()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        for (var i = 1; i <= 4; i++)
            await h.TaskAsync($"t{i}");
        await h.DeliverAsync(S1);

        await h.Ubt.ClaimAsync(TaskRef.Parse("DM-1"), false, Agent(S2), Ct);
        await h.Ubt.AddNoteAsync(TaskRef.Parse("DM-2"), "a note", ChangeContext.Owner, Ct);
        await h.Ubt.AddLinkAsync(TaskRef.Parse("DM-3"), TaskRef.Parse("DM-2"), LinkTypes.Blocks, ChangeContext.Owner,
            Ct);
        var t4 = await h.Ubt.UpdateTaskAsync(TaskRef.Parse("DM-4"), new TaskPatch("renamed"), 1, ChangeContext.Owner,
            Ct);
        await h.Ubt.UpdateTaskAsync(TaskRef.Parse("DM-4"), new TaskPatch(Priority: Priority.P1), t4.Revision,
            ChangeContext.Owner, Ct);
        // an agent's create also writes a by-agent label row and the project's counter row: neither is shown
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "bug", "Bug", Priority.P1, Acceptance: "AC1"), Agent(S2), Ct);

        var rows = Rows((await h.StartAsync(S1)).Text, "changed");

        var s2 = Toon.Scalar("s:" + S2[..8]); // the colon makes TOON quote it (spec 7.2)
        Assert.Equal(6, rows.Count);
        Assert.Equal($"DM-5,new Bug P1,{s2}", rows[0]);
        Assert.Equal("DM-4,edited priority,owner", rows[1]);
        Assert.Equal(["DM-2,blocked,owner", "DM-3,link blocks DM-2,owner"], rows[2..4].Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
        Assert.Equal("DM-2,note,owner", rows[4]);
        Assert.Equal($"DM-1,status open->in_progress,{s2}", rows[5]);
    }

    [Fact]
    public async Task Changed_EntityNameInAnotherCase_NotATaskChange()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("t1");
        await h.DeliverAsync(S1);
        await using (var c = HubDb.Open(h.Db.Options, false))
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                              INSERT INTO log_Change (At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId)
                              SELECT At, upper(Entity), EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId
                              FROM log_Change WHERE Entity = 'task' ORDER BY Seq DESC LIMIT 1
                              """;
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync(Ct));
        }

        var text = (await h.StartAsync(S1)).Text;

        Assert.True(Rows(text, "changed").Count == 0, text);
    }

    [Fact]
    public async Task Changed_AfterABurst_ShowsTheNewest_SaysOlderAreLeftOut_AndMarksThemSeen()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.DeliverAsync(S1);
        for (var i = 1; i <= 250; i++)
            await h.TaskAsync($"t{i}"); // 500 project rows: each task and the project's counter
        var top = await h.Db.ScalarAsync("SELECT max(Seq) FROM log_Change WHERE ProjectId IS NOT NULL");

        var first = await h.DeliverAsync(S1);

        var rows = Rows(first.Text, "changed");
        Assert.Equal(20, rows.Count);
        Assert.Equal("DM-250,new Task P2,owner", rows[0]);
        Assert.Equal("DM-231,new Task P2,owner", rows[^1]);
        Assert.Contains("\n" + Toon.Line("more", "older changes not shown") + "\n", first.Text);
        Assert.True(first.Text.Length <= CapsuleBuilder.Budget);
        Assert.Equal(top, first.LastSeq);
        Assert.Equal(top, await h.MarkAsync());

        var second = await h.StartAsync(S2);
        Assert.DoesNotContain("changed[", second.Text);
        Assert.DoesNotContain("more: ", second.Text);
    }

    [Fact]
    public async Task Changed_FewerThanTheLimit_HasNoMoreLine()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.DeliverAsync(S1);
        for (var i = 1; i <= 20; i++)
            await h.TaskAsync($"t{i}");

        var r = await h.StartAsync(S1);

        Assert.Equal(20, Rows(r.Text, "changed").Count);
        Assert.DoesNotContain("more: ", r.Text);
    }

    [Fact]
    public async Task Worktrees_OnlyTheFirstTwentyAreRead()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        var trees = Enumerable.Range(1, 25).Select(i => new WorktreeInfo($@"D:\t\{i}", $"b{i}")).ToArray();

        var r = await h.Sessions.StartAsync(new CapsuleRequest(S1, RepoPath, trees), Agent(S1), Ct);

        var rows = Rows(r.Text, "worktrees");
        Assert.Equal(20, rows.Count);
        Assert.StartsWith(Toon.Scalar(@"D:\t\1") + ",", rows[0]);
        Assert.StartsWith(Toon.Scalar(@"D:\t\20") + ",", rows[^1]);
        Assert.DoesNotContain("more: ", r.Text);
    }

    [Fact]
    public async Task Start_LeavesRoomForTheStaleLine()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        // ~60-character mine rows: trimming stops within one row of its budget, so the full cap would leave no room
        for (var i = 1; i <= 40; i++)
        {
            await h.TaskAsync($"t{i:D2}");
            await h.Ubt.ClaimAsync(TaskRef.Parse($"DM-{i}"), false, Agent(S2), Ct);
        }

        var start = await h.StartAsync(S1);

        Assert.True(start.Truncated);
        Assert.InRange(start.Text.Length, 1, CapsuleBuilder.Budget - CapsuleBuilder.StaleReserve);
    }

    [Fact]
    public async Task Worktree_TaskIsTheFirstNumberThatIsAnExistingTask()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        for (var i = 1; i <= 3; i++)
            await h.TaskAsync($"t{i}");
        var trees = new WorktreeInfo[]
        {
            new(@"D:\trees\a", "fix/653-step-2"), new(@"D:\trees\b", "feat/no-number"), new(@"D:\trees\c", "fix/700")
        };

        var r = await h.Sessions.StartAsync(new CapsuleRequest(S1, RepoPath, trees), Agent(S1), Ct);

        Assert.Equal(
            [
                $"{Toon.Scalar(@"D:\trees\a")},fix/653-step-2,DM-2",
                $"{Toon.Scalar(@"D:\trees\b")},feat/no-number,null", $"{Toon.Scalar(@"D:\trees\c")},fix/700,null"
            ],
            Rows(r.Text, "worktrees"));
    }

    [Fact]
    public async Task End_ClosesTheSession_HeartbeatReopens_MarkStays()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.DeliverAsync(S1);
        var mark = await h.MarkAsync();
        await h.TaskAsync("after start");

        await h.Sessions.EndAsync(S1, Agent(S1), Ct);
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM sess_Session WHERE EndedAt IS NOT NULL"));
        Assert.Equal(mark, await h.MarkAsync());

        await h.Sessions.HeartbeatAsync(S1, Agent(S1), Ct);
        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM sess_Session WHERE EndedAt IS NOT NULL"));
        await Assert.ThrowsAsync<NotFoundException>(() => h.Sessions.HeartbeatAsync(S2, Agent(S2), Ct));
    }

    [Fact]
    public async Task End_SessionNeverStarted_NothingWritten_NotRefused()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.DeliverAsync(S1);

        await h.Sessions.EndAsync(S2, Agent(S2), Ct);

        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM sess_Session"));
        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM sess_Session WHERE EndedAt IS NOT NULL"));
    }
}