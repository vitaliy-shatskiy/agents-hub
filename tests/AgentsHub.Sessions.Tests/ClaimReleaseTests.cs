using static AgentsHub.Sessions.Tests.SessionTestHost;

namespace AgentsHub.Sessions.Tests;

public class ClaimReleaseTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TaskRef Ref(string id)
    {
        return TaskRef.Parse(id);
    }

    private static string Note(string session)
    {
        return $"claim released: session {session} ended";
    }

    private static string IdleNote(string session)
    {
        return $"claim released: session {session} idle 24 h";
    }

    private static async Task<SessionTestHost> ClaimedAsync()
    {
        var h = await CreateAsync();
        await h.SeedAsync();
        for (var i = 1; i <= 4; i++)
            await h.TaskAsync($"t{i}");
        await h.StartAsync(S1);
        await h.StartAsync(S2);
        await h.Ubt.ClaimAsync(Ref("DM-1"), false, Agent(S1), Ct);
        await h.Ubt.ClaimAsync(Ref("DM-2"), false, Agent(S1), Ct);
        await h.Ubt.SetStatusAsync(Ref("DM-2"), ItemStatus.Waiting, null, null, Agent(S1), Ct);
        await h.Ubt.ClaimAsync(Ref("DM-3"), false, Agent(S2), Ct);
        return h;
    }

    [Fact]
    public async Task End_ReleasesOnlyThatSessionsClaims_WithANote_InTheChangeLog()
    {
        await using var h = await ClaimedAsync();
        await h.Ubt.ClaimAsync(Ref("DM-4"), false, Agent(S1), Ct);
        await h.Ubt.SetStatusAsync(Ref("DM-4"), ItemStatus.Done, null, null, Agent(S1), Ct);
        var before = await h.Db.ScalarAsync("SELECT max(Seq) FROM log_Change");

        await h.Sessions.EndAsync(S1, Agent(S1), Ct);

        var t1 = await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct);
        var t2 = await h.Ubt.GetTaskAsync(Ref("DM-2"), Ct);
        Assert.Equal(((string?)null, ItemStatus.Open), (t1.ClaimedBy, t1.Status));
        Assert.Equal(((string?)null, ItemStatus.Waiting),
            (t2.ClaimedBy, t2.Status));
        Assert.Equal(S2, (await h.Ubt.GetTaskAsync(Ref("DM-3"), Ct)).ClaimedBy);
        Assert.Equal(Note(S1), (await h.Ubt.NotesAsync(Ref("DM-1"), Ct))[^1].Text);
        Assert.Equal(Note(S1), (await h.Ubt.NotesAsync(Ref("DM-2"), Ct))[^1].Text);
        Assert.Empty(await h.Ubt.NotesAsync(Ref("DM-4"), Ct));
        Assert.Equal(2,
            await h.Db.ScalarAsync(
                "SELECT count(*) FROM log_Change WHERE Seq > $s AND Entity = 'task' AND Session = $k", ("$s", before),
                ("$k", S1)));
        Assert.Equal(2,
            await h.Db.ScalarAsync(
                "SELECT count(*) FROM log_Change WHERE Seq > $s AND Entity = 'note' AND Session = $k", ("$s", before),
                ("$k", S1)));
    }

    [Fact]
    public async Task End_OfASessionTheHubNeverRegistered_StillReleasesItsClaims()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("t1");
        const string unregistered = "0a0b0c0d-0000-4000-8000-000000000009";
        await h.Ubt.ClaimAsync(Ref("DM-1"), false, Agent(unregistered), Ct);

        await h.Sessions.EndAsync(unregistered, Agent(unregistered), Ct);

        Assert.Null((await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
    }

    [Fact]
    public async Task Idle_ReleasesTheSilentSession_KeepsTheOneActiveWithin24h()
    {
        await using var h = await ClaimedAsync();
        h.Db.Time.Advance(TimeSpan.FromHours(23));
        await h.Sessions.HeartbeatAsync(S2, Agent(S2), Ct);
        h.Db.Time.Advance(TimeSpan.FromHours(2));

        var released = await h.Sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct);

        Assert.Equal(["DM-1", "DM-2"], released.Order(StringComparer.Ordinal));
        Assert.Null((await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
        Assert.Equal(IdleNote(S1), (await h.Ubt.NotesAsync(Ref("DM-1"), Ct))[^1].Text);
        Assert.Equal(S2, (await h.Ubt.GetTaskAsync(Ref("DM-3"), Ct)).ClaimedBy);
        Assert.Equal(2,
            await h.Db.ScalarAsync("SELECT count(*) FROM log_Change WHERE Entity = 'note' AND Agent = 'hub'"));
    }

    [Fact]
    public async Task Idle_AMinuteShortOf24h_Keeps_AMinutePast_Releases()
    {
        await using var h = await ClaimedAsync();
        h.Db.Time.Advance(SessionService.ClaimIdle - TimeSpan.FromMinutes(1));

        Assert.Empty(await h.Sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct));
        Assert.Equal(S1, (await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
        Assert.Equal(S2, (await h.Ubt.GetTaskAsync(Ref("DM-3"), Ct)).ClaimedBy);

        h.Db.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(["DM-1", "DM-2", "DM-3"],
            (await h.Sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Idle_ASessionThatWroteANoteWithin24h_KeepsItsClaim()
    {
        await using var h = await ClaimedAsync();
        h.Db.Time.Advance(TimeSpan.FromHours(20));
        await h.Ubt.AddNoteAsync(Ref("DM-1"), "still on it", Agent(S1), Ct);
        h.Db.Time.Advance(TimeSpan.FromHours(10));

        var released = await h.Sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct);

        Assert.Equal(["DM-3"], released);
        Assert.Equal(S1, (await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
    }

    [Fact]
    public async Task Idle_NeverReleasesAClaimThatNoSessionMade()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("t1");
        await h.Ubt.ClaimAsync(Ref("DM-1"), false, ChangeContext.Owner, Ct);
        h.Db.Time.Advance(TimeSpan.FromDays(10));

        Assert.Empty(await h.Sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct));
        Assert.Equal("owner", (await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
    }

    [Fact]
    public async Task Release_SinceAPosition_SkipsAClaimerThatWroteAfterIt()
    {
        await using var h = await ClaimedAsync();
        var read = await h.Db.ScalarAsync("SELECT max(Seq) FROM log_Change");
        h.Db.Time.Advance(TimeSpan
            .FromMinutes(1));
        await h.Sessions.HeartbeatAsync(S1, Agent(S1), Ct);

        Assert.Empty(await h.Ubt.ReleaseClaimsAsync(S1, Note(S1), read, ChangeContext.Hub, Ct));
        Assert.Equal(["DM-3"], await h.Ubt.ReleaseClaimsAsync(S2, Note(S2), read, ChangeContext.Hub, Ct));
        Assert.Equal(S1, (await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
    }

    // a working session's tool calls write no change-log row: the hook calls the hub saw keep its claim
    [Fact]
    public async Task Idle_ASessionWhoseOnlyActivityIsToolCallPushes_KeepsItsClaim()
    {
        await using var h = await ClaimedAsync();
        h.Db.Time.Advance(TimeSpan.FromHours(20));
        h.Activity.Touch(S1);
        h.Db.Time.Advance(TimeSpan.FromHours(10));

        Assert.Equal(["DM-3"], await h.Sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct));
        Assert.Equal(S1, (await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
    }

    [Fact]
    public async Task Idle_HubStartedAnHourAgo_KeepsAClaimLastActive30hAgo()
    {
        await using var h = await ClaimedAsync();
        h.Db.Time.Advance(TimeSpan.FromHours(29));
        var restarted = new SessionService(h.Db.Writer, h.Db.Reader, h.Ubt, h.Db.Time,
            activity: new SessionActivity(h.Db.Time));
        h.Db.Time.Advance(TimeSpan.FromHours(1));

        Assert.Empty(await restarted.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct));
        Assert.Equal(S1, (await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
    }

    [Fact]
    public async Task Idle_AfterTheMachineSlept_TheSleepIsNotIdleTime()
    {
        await using var h = await ClaimedAsync();
        Assert.Empty(await h.Sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct));
        h.Db.Time.Advance(TimeSpan.FromHours(30));

        Assert.Empty(await h.Sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct));
        h.Db.Time.Advance(TimeSpan.FromHours(1));
        Assert.Empty(await h.Sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, Ct));
        Assert.Equal(S1, (await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
    }

    [Fact]
    public async Task End_WithAKeyThatIsNoSessionId_ReleasesNothing()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("t1");
        await h.Ubt.ClaimAsync(Ref("DM-1"), false, ChangeContext.Owner, Ct);

        await h.Sessions.EndAsync("owner", Agent("owner"), Ct);

        Assert.Equal("owner", (await h.Ubt.GetTaskAsync(Ref("DM-1"), Ct)).ClaimedBy);
    }

    [Fact]
    public async Task Job_RunsTheIdleRelease_AndCountsIt()
    {
        await using var h = await ClaimedAsync();
        h.Db.Time.Advance(TimeSpan.FromDays(2));
        var job = new ClaimReleaseJob(h.Sessions);

        var outcome = await job.RunAsync(null, Ct);

        Assert.Equal(ClaimReleaseJob.JobKind, job.Kind);
        Assert.True(outcome.Ok);
        Assert.Equal("3 claims released", outcome.Detail);
    }

    [Fact]
    public async Task Capsule_ListsTheSessionsOwnClaimsFirst_FromEveryProject()
    {
        await using var h = await ClaimedAsync();
        var org = (await h.Ubt.OrgsAsync(Ct))[0].Id;
        await h.Ubt.CreateProjectAsync(org, "AB", "Another", ChangeContext.Owner, Ct);
        await h.Ubt.CreateTaskAsync(new NewTask("AB", "elsewhere"), ChangeContext.Owner, Ct);
        await h.Ubt.ClaimAsync(Ref("AB-1"), false, Agent(S1), Ct);

        var text = (await h.StartAsync(S1)).Text;

        var mine = Rows(text, "mine");
        Assert.Equal(["DM-1", "DM-2", "AB-1", "DM-3"], mine.Select(r => r[..r.IndexOf(',', StringComparison.Ordinal)]));
        Assert.Equal("DM-2,waiting,\"s:1a2b3c4d\",t2", mine[1]);
    }

    [Fact]
    public async Task Capsule_EndsWithTheVerbLine_WithinTheCap()
    {
        await using var h = await CreateAsync();
        await h.SeedAsync();
        for (var i = 1; i <= 60; i++)
        {
            await h.TaskAsync($"t{i:D2} " + new string('x', 120));
            await h.Ubt.ClaimAsync(Ref($"DM-{i}"), false, Agent(S1), Ct);
        }

        var start = await h.StartAsync(S1);
        var peek = await h.Sessions.PeekAsync(At(S1, "D:\\nowhere"), Ct);

        const string verbs = "verbs: add · note · close · claim · release · show · find";
        Assert.InRange(verbs.Length, 1, 160);
        Assert.InRange(start.Text.Length, 1, CapsuleLimits.Cap - CapsuleLimits.StaleReserve);
        Assert.Contains("\n" + verbs + "\n", start.Text);
        Assert.Contains("\n" + verbs + "\n", peek.Text);
        Assert.InRange(peek.Text.Length, 1, CapsuleLimits.Cap);
    }
}