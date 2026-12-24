using AgentsHub.Graph;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Push;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Memory.Tests;

public sealed class PushGoalTests : IAsyncDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Hook = new("s-1", null, null, "hook", null);

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-goal-").FullName;
    private TempHubDb _db = null!;
    private string _home = "";
    private MemoryService _memory = null!;
    private long _personal;
    private UbtService _ubt = null!;

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
            await _db.DisposeAsync();
        TempDirs.DeleteTree(_root);
    }

    private async Task<FactPushService> StartAsync()
    {
        _db = await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived);
        _ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        _memory = new MemoryService(_db.Writer, _db.Reader, _ubt, WorkTermMatcher.None, time: _db.Time);
        _personal = await _ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
        _home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        await _ubt.CreateProjectAsync(_personal, "HOME", "Home", ChangeContext.Owner, None);
        await _ubt.AddRepoAsync("HOME", _home, ChangeContext.Owner, None);
        return new FactPushService(_db.Writer, _db.Reader, _memory, new GraphService(_db.Writer, _db.Reader, _ubt),
            _ubt, null, _db.Time);
    }

    private Task<PushResult> PromptAsync(FactPushService push, string session, string? goal, bool replaces = false)
    {
        return push.PushAsync(
            new PushQuery(session, _home, [], [], []) { StartsTurn = true, Goal = goal, GoalReplaces = replaces }, Hook,
            None);
    }

    [Fact]
    public async Task FirstGoalOffered_IsKept_AndGivenBackOnEveryTenthTurnOnly()
    {
        var push = await StartAsync();
        var given = new List<string?>();

        for (var turn = 1; turn <= 21; turn++)
            given.Add((await PromptAsync(push, "s1", $"prompt number {turn}")).Goal);

        Assert.Equal("prompt number 1", await _memory.SessionGoalAsync("s1", None));
        Assert.Equal([10, 20], [.. Enumerable.Range(1, 21).Where(turn => given[turn - 1] is not null)]);
        Assert.All([given[9], given[19]], goal => Assert.Equal("prompt number 1", goal));
    }

    [Fact]
    public async Task
        FirstPromptThatOffersNone_LeavesTheSessionWithoutAGoal_AMidSessionPromptNeverBecomesOne_OnlyGoalCommandDoes()
    {
        var push = await StartAsync();

        await PromptAsync(push, "s1", null);
        await PromptAsync(push, "s1", "");
        await PromptAsync(push, "s1", "ok, commit");
        Assert.Null(await _memory.SessionGoalAsync("s1", None));
        for (var turn = 4; turn <= 10; turn++)
            Assert.Null((await PromptAsync(push, "s1", $"plain prompt {turn}"))
                .Goal);
        await PromptAsync(push, "s1", "ship the report", true);

        Assert.Equal("ship the report", await _memory.SessionGoalAsync("s1", None));
    }

    [Fact]
    public async Task SessionThatTheHubSawBefore_ItsNextPlainPromptIsNotTheGoal()
    {
        var push = await StartAsync();
        // a session older than the hub's goal pin, or one whose first prompt the hub never saw: its turn counter is already running
        await push.NextTurnAsync("old", Hook, None);
        await push.NextTurnAsync("old", Hook, None);

        var turn = await PromptAsync(push, "old", "ok, commit");

        Assert.Null(turn.Goal);
        Assert.Null(await _memory.SessionGoalAsync("old", None));
    }

    [Fact]
    public async Task FirstPromptWhosePushWasCancelled_RecordedNoTurn_SoTheNextPromptStillTakesTheGoal()
    {
        var push = await StartAsync();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            push.PushAsync(new PushQuery("s1", _home, [], [], []) { StartsTurn = true, Goal = "the real first prompt" },
                Hook, cts.Token));
        Assert.Null(await _memory.SessionGoalAsync("s1", None));
        await PromptAsync(push, "s1", "the retried first prompt");
        await PromptAsync(push, "s1", "a third one");

        // nothing was recorded as delivered, so the first turn the hub records is the one that sets the goal; once a turn is recorded it is final
        Assert.Equal("the retried first prompt", await _memory.SessionGoalAsync("s1", None));
    }

    [Theory]
    [InlineData("ship the report", "ship the report")]
    [InlineData(null, null)]
    public async Task GoalCommandWhosePushWasCancelled_IsStillTheGoal(string? set, string? expected)
    {
        var push = await StartAsync();
        await PromptAsync(push, "s1", "the old goal");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            push.PushAsync(new PushQuery("s1", _home, [], [], []) { StartsTurn = true, Goal = set, GoalReplaces = true },
                Hook, cts.Token));

        Assert.Equal(expected, await _memory.SessionGoalAsync("s1", None));
    }

    [Fact]
    public async Task GoalClear_RemovesThePin_AndNoGoalComesBack()
    {
        var push = await StartAsync();
        await PromptAsync(push, "s1", "ship the report");

        var cleared = await PromptAsync(push, "s1", null, true);
        var given = new List<string?>();
        for (var turn = 3; turn <= 10; turn++)
            given.Add((await PromptAsync(push, "s1", $"plain prompt {turn}")).Goal);

        Assert.Null(cleared.Goal);
        Assert.Null(await _memory.SessionGoalAsync("s1", None));
        Assert.All(given, Assert.Null);
    }

    private Task<PushResult> AckingAsync(FactPushService push, string? goal = null, bool replaces = false)
    {
        return push.PushAsync(
            new PushQuery("s1", _home, [], [], [])
            { StartsTurn = true, Acks = true, Goal = goal, GoalReplaces = replaces }, Hook, None);
    }

    private static async Task AckAsync(FactPushService push, PushResult printed)
    {
        Assert.True(push.Delivered("s1", printed.PushId));
        Assert.Equal(0,
            await push.RecordAsync("s1", printed.PushId, Hook, None));
    }

    [Fact]
    public async Task GoalLineNotAcknowledged_ComesAgainOnTheNextPrompt_AcknowledgedItIsPaid_ThenTheTenthsContinue()
    {
        var push = await StartAsync();
        var first = await AckingAsync(push, "keep the build green");
        for (var turn = 2; turn <= 9; turn++)
            await AckingAsync(push);

        var
            tenth = await AckingAsync(
                push); // 10: due; the hook never says it printed it (dropped, placeholder lines, a lost reply)
        var eleventh = await AckingAsync(push); // 11: so it is still owed
        Assert.False(push.Delivered("s1", tenth.PushId));
        await AckAsync(push, eleventh);
        var twelfth = await AckingAsync(push); // 12: paid
        var later = new List<string?>();
        for (var turn = 13; turn <= 20; turn++)
            later.Add((await AckingAsync(push)).Goal);

        Assert.Equal((null, 0L),
            (first.Goal, first.PushId));
        Assert.Equal(("keep the build green", "keep the build green", null), (tenth.Goal, eleventh.Goal, twelfth.Goal));
        Assert.NotEqual(0, tenth.PushId);
        Assert.NotEqual(0, eleventh.PushId);
        Assert.NotEqual(tenth.PushId, eleventh.PushId);
        Assert.Equal(0, twelfth.PushId);
        Assert.Equal([null, null, null, null, null, null, null, "keep the build green"], later);
    }

    [Fact]
    public async Task GoalLineAcknowledged_ButNotYetWritten_IsNotGivenTwice_AndUnacknowledgedItSurvivesTheHoldTime()
    {
        var push = await StartAsync();
        await AckingAsync(push, "keep the build green");
        for (var turn = 2; turn <= 9; turn++)
            await AckingAsync(push);

        var tenth = await AckingAsync(push);
        Assert.True(push.Delivered("s1", tenth.PushId));
        var eleventh = await AckingAsync(push);
        Assert.Equal(0, await push.RecordAsync("s1", tenth.PushId, Hook, None));
        var twelfth = await AckingAsync(push);

        Assert.Equal((null, null), (eleventh.Goal, twelfth.Goal));

        for (var turn = 13; turn <= 19; turn++)
            await AckingAsync(push);
        var twentieth = await AckingAsync(push);
        _db.Time.Advance(FactPushService.HeldFor *
                         2);
        Assert.False(push.Delivered("s1", twentieth.PushId));
        Assert.Equal("keep the build green", (await AckingAsync(push)).Goal);
    }

    [Fact]
    public async Task GoalTyped_IsKeptWithTheTurn_WhetherOrNotTheReplyIsAcknowledged_AndTheFirstTurnRuleHolds()
    {
        var push = await StartAsync();

        await AckingAsync(push, "the first prompt");
        Assert.Equal("the first prompt", await _memory.SessionGoalAsync("s1", None));
        await AckingAsync(push,
            "a second prompt");
        Assert.Equal("the first prompt", await _memory.SessionGoalAsync("s1", None));
        for (var turn = 3; turn <= 9; turn++)
            await AckingAsync(push);
        await AckingAsync(push); // 10: the goal line is due and never acknowledged
        var set = await AckingAsync(push, "switch to the report",
            true); // 11: owed, but this prompt carries a goal of its own

        Assert.Equal((null, 0L), (set.Goal, set.PushId));
        Assert.Equal("switch to the report", await _memory.SessionGoalAsync("s1", None));
        Assert.Null((await AckingAsync(push)).Goal); // 12: nothing is owed any more
    }

    [Fact]
    public async Task CallerThatDoesNotAcknowledge_IsTakenToPrintTheGoalItGets_ExceptWhenItGaveUp()
    {
        var push = await StartAsync();
        await PromptAsync(push, "s1", "keep the build green");
        for (var turn = 2; turn <= 9; turn++)
            await PromptAsync(push, "s1", null);

        var tenth = await PromptAsync(push, "s1", null);
        var eleventh = await PromptAsync(push, "s1", null);

        Assert.Equal(("keep the build green", 0L, null), (tenth.Goal, tenth.PushId, eleventh.Goal));
    }

    [Fact]
    public async Task GoalCommand_ReplacesTheGoal_AndALaterPlainPromptDoesNot()
    {
        var push = await StartAsync();
        await PromptAsync(push, "s1", "first prompt");

        await PromptAsync(push, "s1", "ship the report", true);
        await PromptAsync(push, "s1", "a later prompt");

        Assert.Equal("ship the report", await _memory.SessionGoalAsync("s1", None));
    }

    [Fact]
    public async Task TurnThatSetsTheGoal_DoesNotGiveItBack()
    {
        var push = await StartAsync();
        for (var turn = 1; turn <= 9; turn++)
            await PromptAsync(push, "s1", null);

        var tenth = await PromptAsync(push, "s1", "set on the tenth turn", true);

        Assert.Null(tenth.Goal);
        Assert.Equal("set on the tenth turn", await _memory.SessionGoalAsync("s1", None));
    }

    [Fact]
    public async Task NoGoalKept_TheTenthTurnGivesNone_AndSessionsDoNotShare()
    {
        var push = await StartAsync();
        await PromptAsync(push, "other", "the other session's goal");
        PushResult last = null!;

        for (var turn = 1; turn <= 10; turn++)
            last = await PromptAsync(push, "s1", null);

        Assert.Null(last.Goal);
        Assert.Null(await _memory.SessionGoalAsync("s1", None));
        Assert.Null(await _memory.SessionGoalAsync("unknown", None));
    }

    [Fact]
    public async Task PushOfATool_NeverSetsOrGivesAGoal()
    {
        var push = await StartAsync();
        for (var turn = 1; turn <= 10; turn++)
            await PromptAsync(push, "s1", turn == 1 ? "the goal" : null);

        var tool = await push.PushAsync(
            new PushQuery("s1", _home, [Path.Combine(_home, "a.cs")], [], [])
            { Goal = "from a tool", GoalReplaces = true }, Hook, None);

        Assert.Null(tool.Goal);
        Assert.Equal("the goal", await _memory.SessionGoalAsync("s1", None));
    }

    [Fact]
    public async Task ListFacts_ByKind_KeepsOnlyThatKind()
    {
        await StartAsync();
        var standing = await _memory.AddFactAsync(
            new NewFact(_personal, null, FactType.Feedback, "Answer briefly.", Kind: FactKinds.Standing),
            ChangeContext.Owner, None);
        await _memory.AddFactAsync(new NewFact(_personal, null, FactType.Feedback, "An ordinary fact."),
            ChangeContext.Owner, None);
        await _memory.AddFactAsync(new NewFact(_personal, null, FactType.Feedback, "Of another kind.", Kind: "habit"),
            ChangeContext.Owner, None);

        var page = await _memory.ListFactsAsync(new FactQuery(OrgScope.PersonalOnly, Kind: FactKinds.Standing), None);

        Assert.Equal([standing.Id], page.Facts.Select(f => f.Id));
        Assert.Equal(0, page.Remaining);
        Assert.Equal(3, (await _memory.ListFactsAsync(new FactQuery(OrgScope.PersonalOnly), None)).Facts.Count);
    }
}