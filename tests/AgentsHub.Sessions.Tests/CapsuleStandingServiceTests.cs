using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using static AgentsHub.Sessions.Tests.SessionTestHost;

namespace AgentsHub.Sessions.Tests;

public sealed class CapsuleStandingServiceTests : IAsyncDisposable
{
    private static readonly string Repo = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aghub-standing-home"));

    private static readonly string OtherRepo =
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aghub-standing-other"));

    private static readonly string AcmeRepo = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aghub-standing-acme"));

    private static readonly string Nowhere =
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aghub-standing-nowhere"));

    private TempHubDb _db = null!;
    private MemoryService _memory = null!;
    private long _org, _work, _cs, _acme;
    private SessionService _sessions = null!;
    private UbtService _ubt = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
            await _db.DisposeAsync();
    }

    private async Task StartAsync(bool memory = true)
    {
        _db = await MemoryCapsuleHub.CreateAsync();

        _ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        // the writer's clock, as the hub shares one: a fact's age is read against it
        _memory = new MemoryService(_db.Writer, _db.Reader, _ubt, WorkTermMatcher.None, time: _db.Time);
        _sessions = new SessionService(_db.Writer, _db.Reader, _ubt, _db.Time, memory ? _memory : null);
        _org = await _ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, Ct);
        _work = await _ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, Ct);
        _cs = (await _ubt.CreateProjectAsync(_org, "DM", "Demo Project", ChangeContext.Owner, Ct)).Id;
        await _ubt.CreateProjectAsync(_org, "OT", "Other", ChangeContext.Owner, Ct);
        _acme = (await _ubt.CreateProjectAsync(_work, "AC", "Acme", ChangeContext.Owner, Ct)).Id;
        await _ubt.AddRepoAsync("DM", Repo, ChangeContext.Owner, Ct);
        await _ubt.AddRepoAsync("OT", OtherRepo, ChangeContext.Owner, Ct);
        await _ubt.AddRepoAsync("AC", AcmeRepo, ChangeContext.Owner, Ct);
    }

    private Task<FactView> FactAsync(string text, long org, long? project, string? kind = FactKinds.Standing)
    {
        return _memory.AddFactAsync(new NewFact(org, project, FactType.Feedback, text, Kind: kind), ChangeContext.Owner,
            Ct);
    }

    private async Task<List<string>> StandingAsync(string cwd)
    {
        return Rows((await _sessions.PeekAsync(At(S1, cwd), Ct)).Text, "standing");
    }

    private Task GoalAsync(string session, string? goal)
    {
        return _db.Writer.WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            s.Db<MemoryDbContext>().PushTurns.Add(new PushTurn { SessionKey = session, Turn = 3, Goal = goal });
            await s.Db<MemoryDbContext>().SaveChangesAsync(c);
            return 0;
        }, Ct);
    }

    [Fact]
    public async Task StandingFacts_OfTheProject_ByFactId_FirstInTheCapsule_InStartAndPeek()
    {
        await StartAsync();
        var second =
            await FactAsync("Ask before a deploy.", _org, _cs, null);
        var first = await FactAsync("Answer in short sentences.", _org, _cs);
        await FactAsync("An ordinary fact.", _org, _cs, null);
        await FactAsync("Of another kind.", _org, _cs, "habit");
        await _memory.UpdateFactAsync(new FactRef(second.Id), new FactPatch(Kind: FactKinds.Standing), second.Revision,
            ChangeContext.Owner, Ct);

        var started = await _sessions.StartAsync(At(S1, Repo), Agent(S1), Ct);

        Assert.Equal([$"{second.DisplayId},Ask before a deploy.", $"{first.DisplayId},Answer in short sentences."],
            Rows(started.Text, "standing"));
        Assert.True(started.Text.IndexOf("standing[", StringComparison.Ordinal) <
                    started.Text.IndexOf("changed[", StringComparison.Ordinal));
        Assert.Equal(Rows(started.Text, "standing"), await StandingAsync(Repo));
    }

    [Fact]
    public async Task RetiredFact_IsGone_StaleFactSaysCheck_UnflaggedFactIsGone()
    {
        await StartAsync();
        var retired = await FactAsync("No longer holds.", _org, _cs);
        var stale = await FactAsync("Its file changed.", _org, _cs);
        var unflagged = await FactAsync("Was standing once.", _org, _cs);
        await _memory.RetireFactAsync(new FactRef(retired.Id), "obsolete", ChangeContext.Owner, Ct);
        await _memory.MarkStaleAsync([stale.Id], "src/x.cs changed", ChangeContext.Hub, Ct);
        await _memory.UpdateFactAsync(new FactRef(unflagged.Id), new FactPatch(Kind: ""), unflagged.Revision,
            ChangeContext.Owner, Ct);

        Assert.Equal([$"{stale.DisplayId},\"check: Its file changed.\""], await StandingAsync(Repo));
    }

    [Fact]
    public async Task UnusedStandingFact_StaysCurrent_ExpiredOneSaysCheck()
    {
        await StartAsync();
        // a standing fact is shown in every capsule, which records no use: only its expiry ages it
        var old = await FactAsync("Nobody used this for long.", _org, _cs);
        _db.Time.Advance(TimeSpan.FromDays(FactAging.DefaultUnusedDays * 3));
        var expiring = await _memory.AddFactAsync(new NewFact(_org, _cs, FactType.Feedback, "Holds until tomorrow.",
            Kind: FactKinds.Standing,
            ExpiresAt: _db.Time.GetUtcNow() + TimeSpan.FromDays(1)), ChangeContext.Owner, Ct);

        Assert.Equal([$"{old.DisplayId},Nobody used this for long.", $"{expiring.DisplayId},Holds until tomorrow."],
            await StandingAsync(Repo));
        _db.Time.Advance(TimeSpan.FromDays(1));
        Assert.Equal($"{expiring.DisplayId},\"check: Holds until tomorrow.\"", (await StandingAsync(Repo))[1]);
    }

    [Fact]
    public async Task WorkFact_OnlyInItsOrganisationsProject_NeverInAPersonalProjectOrOutOfAProject()
    {
        await StartAsync();
        var work = await FactAsync("Work rule of the client.", _work, _acme);
        var workWide = await FactAsync("Work rule of the whole organisation.", _work, null);
        var personal = await FactAsync("Personal rule everywhere.", _org, null);
        var mine = await FactAsync("Rule of this project.", _org, _cs);

        Assert.Equal([$"{personal.DisplayId},Personal rule everywhere.", $"{mine.DisplayId},Rule of this project."],
            await StandingAsync(Repo));
        Assert.Equal([$"{personal.DisplayId},Personal rule everywhere."], await StandingAsync(OtherRepo));
        Assert.Equal([$"{personal.DisplayId},Personal rule everywhere.", $"{mine.DisplayId},Rule of this project."],
            await StandingAsync(Nowhere));
        Assert.Equal(
        [
            $"{work.DisplayId},Work rule of the client.", $"{workWide.DisplayId},Work rule of the whole organisation."
        ], await StandingAsync(AcmeRepo));
        foreach (var cwd in (string[])[Repo, OtherRepo, Nowhere])
            Assert.DoesNotContain("Work rule", (await _sessions.PeekAsync(At(S1, cwd), Ct)).Text);
    }

    [Fact]
    public async Task MoreFactsThanACapsuleReads_TheRestAreCounted()
    {
        await StartAsync();
        for (var i = 0; i < 23; i++)
            await FactAsync($"Rule {i}.", _org, _cs);

        var text = (await _sessions.PeekAsync(At(S1, Repo), Ct)).Text;

        Assert.Equal(20, Rows(text, "standing").Count);
        Assert.Contains("more: +3 not shown - aghub fact show <id> | aghub fact list --kind standing\n", text);
    }

    [Fact]
    public async Task WithoutTheMemory_NoStandingBlock()
    {
        await StartAsync(false);
        await FactAsync("A rule nobody reads.", _org, _cs);

        Assert.DoesNotContain("standing", (await _sessions.StartAsync(At(S1, Repo), Agent(S1), Ct)).Text);
    }

    [Theory]
    [InlineData("compact", true)]
    [InlineData("resume", true)]
    [InlineData("startup", false)]
    [InlineData("clear", false)]
    [InlineData(null, false)]
    public async Task Start_GivesTheGoalBack_OnlyAfterACompactionOrAResume(string? source, bool given)
    {
        await StartAsync();
        await GoalAsync(S1, "Ship the report by Friday");

        var capsule = await _sessions.StartAsync(At(S1, Repo) with { Source = source }, Agent(S1), Ct);

        Assert.Equal(given ? "Ship the report by Friday" : null, capsule.Goal);
        Assert.DoesNotContain("Ship the report",
            capsule.Text);
    }

    [Fact]
    public async Task Start_NoGoalKept_OrAnotherSessions_GivesNone_AndPeekNever()
    {
        await StartAsync();
        await GoalAsync(S2, "Another session's goal");
        await GoalAsync("s-without", null);

        Assert.Null((await _sessions.StartAsync(At(S1, Repo) with { Source = "compact" }, Agent(S1), Ct)).Goal);
        Assert.Null((await _sessions.StartAsync(At("s-without", Repo) with { Source = "compact" }, Agent("s-without"),
            Ct)).Goal);
        Assert.Null((await _sessions.PeekAsync(At(S2, Repo) with { Source = "compact" }, Ct)).Goal);
    }

    [Fact]
    public async Task Start_WithAGoal_TheCapsuleLeavesRoomForItsLineWithinTheCap()
    {
        await StartAsync();
        var goal = new string('g', GoalPin.MaxChars);
        await GoalAsync(S1, goal);
        for (var i = 0; i < 30; i++)
            await _ubt.CreateTaskAsync(new NewTask("DM", $"Task {i} " + new string('t', 180)), ChangeContext.Owner, Ct);
        for (var i = 0; i < 4; i++)
            await FactAsync($"Rule {i} " + new string('r', 400), _org, _cs);

        var plain = await _sessions.StartAsync(At(S1, Repo) with { Source = "startup" }, Agent(S1), Ct);
        var pinned = await _sessions.StartAsync(At(S1, Repo) with { Source = "compact" }, Agent(S1), Ct);

        var line = GoalPin.Line(goal).Length + 1;
        Assert.True(plain.Text.Length > CapsuleBuilder.Budget - CapsuleBuilder.StaleReserve - line,
            "the capsule is not full enough to test the room");
        Assert.InRange(pinned.Text.Length + line, 1, CapsuleBuilder.Budget - CapsuleBuilder.StaleReserve);
    }
}