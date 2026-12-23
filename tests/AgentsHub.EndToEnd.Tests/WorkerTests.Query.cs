using AgentsHub.Core.Embedding;
using AgentsHub.Search.Embeddings;
using Microsoft.Extensions.Logging;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class WorkerTests
{
    [Fact]
    public async Task Query_EmergencyOrUnreadableFlag_NoWorkerStarted_Unavailable_LoggedOnce()
    {
        var launcher = new FakeLauncher();
        var config = Config();
        await using var activator = Activator(launcher, config);
        using var inner = new WorkerEmbeddingModel(activator, config);
        var log = new ListLog<QueryEmbeddingModel>();
        var query = new QueryEmbeddingModel(inner, new Eco { Paused = true }, config, log);

        for (var i = 0; i < 3; i++)
            Assert.Contains("emergency mode",
                (await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
                    query.EmbedAsync(["kettle"], EmbedRole.Query, Ct))).Message);

        Assert.Empty(launcher.Started);
        Assert.Equal(1, log.Warnings);
    }

    [Fact]
    public async Task Query_AnyModelFailure_IsUnavailable_OneLinePerCause()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var inProcess = new HashModel { Script = _ => throw new InvalidOperationException("the model broke") };
        await using var launcher = new InProcessLauncher(inProcess);
        var config = Config();
        await using var activator = RealTimeActivator(launcher, config);
        using var inner = new WorkerEmbeddingModel(activator, config);
        var log = new ListLog<QueryEmbeddingModel>();
        var eco = new Eco();
        var query = new QueryEmbeddingModel(inner, eco, config, log);

        for (var i = 0; i < 3; i++)
            Assert.Contains("could not be embedded",
                (await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
                    query.EmbedAsync(["kettle"], EmbedRole.Query, Ct))).Message);
        Assert.Equal(1, log.Warnings);
        eco.Paused = true;
        await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
            query.EmbedAsync(["kettle"], EmbedRole.Query, Ct));
        Assert.Equal(2, log.Warnings); // another cause, another line
        // a query that is embedded ends the streak
        eco.Paused = false;
        inProcess.Script = null;
        Assert.Single(await query.EmbedAsync(["kettle"], EmbedRole.Query, Ct));
        inProcess.Script = _ => throw new InvalidOperationException("the model broke");
        await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
            query.EmbedAsync(["kettle"], EmbedRole.Query, Ct));
        Assert.Equal(3, log.Warnings);
    }

    [Fact]
    public async Task Query_BehindASlowBatch_GivesUpAtItsDeadline_TheWorkerIsNotBlamed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new GatedModel(release.Task);
        await using var launcher = new InProcessLauncher(slow);
        var config = Config() with { QueryTimeout = TimeSpan.FromSeconds(1), RecycleAfterTimeouts = 1 };
        await using var activator = RealTimeActivator(launcher, config);
        using var inner = new WorkerEmbeddingModel(activator, config);
        var query = new QueryEmbeddingModel(inner, new Eco(), config, new ListLog<QueryEmbeddingModel>());
        var bulk = inner.EmbedAsync(["a long batch"], EmbedRole.Passage, Ct);
        await slow.Entered.Task.WaitAsync(TestTimeouts.Hang, Ct);

        // the batch is released only after the query ended: a query that waited for it would never end
        var asked = query.EmbedAsync(["kettle"], EmbedRole.Query, Ct);
        await Poll.UntilAsync(() => asked.IsCompleted, "the query to give up while the slow batch holds the worker",
            TestTimeouts.Hang, Ct);
        Assert.False(bulk.IsCompleted);
        var refused = await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => asked.WaitAsync(TestTimeouts.Hang, Ct));
        release.SetResult();
        await bulk.WaitAsync(TestTimeouts.Hang, Ct);

        Assert.Contains("not embedded within 1 s", refused.Message);
        Assert.Equal(1, activator.Starts); // a query's timeout does not recycle the worker
        Assert.Equal(0, _log.Warnings);
    }

    [Fact]
    public async Task BulkTimeoutsInARow_RecycleTheWorker()
    {
        var launcher = new FakeLauncher();
        var config = Config() with { RecycleAfterTimeouts = 3 };
        await using var activator = Activator(launcher, config);
        for (var i = 0; i < 2; i++)
        {
            using var lease = await activator.UseAsync(Ct);
            await activator.TimedOutAsync(lease);
        }

        Assert.False(launcher.Started[0].Killed);
        // an answer in between starts the count again
        activator.Succeeded();
        for (var i = 0; i < 2; i++)
        {
            using var lease = await activator.UseAsync(Ct);
            await activator.TimedOutAsync(lease);
        }

        Assert.False(launcher.Started[0].Killed);

        using (var third = await activator.UseAsync(Ct))
        {
            await activator.TimedOutAsync(third);
        }

        Assert.True(launcher.Started[0].Killed);
        Assert.Contains("did not answer 3 calls in a row",
            (await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct))).Message);
        _time.Advance(WorkerActivator.FirstPause);
        using var fresh = await activator.UseAsync(Ct);
        Assert.Equal((2, 2), (launcher.Started.Count, fresh.Generation));
        Assert.NotEqual(launcher.Started[0].Pipe, launcher.Started[1].Pipe, StringComparer.Ordinal);
    }

    [Fact]
    public async Task StillLoading_ACallThatGaveUp_IsNoFailure_TheNextCallFindsItReady()
    {
        var launcher = new FakeLauncher { OpensPipe = false };
        await using var activator = Activator(launcher);
        using (var gaveUp = new CancellationTokenSource(TimeSpan.FromMilliseconds(300)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => activator.UseAsync(gaveUp.Token));
        }

        _time.Advance(TimeSpan.FromSeconds(5)); // within the ready time

        launcher.Started[0].PipeOpen = true;
        using var lease = await activator.UseAsync(Ct);

        Assert.Equal((1, false, 0), (launcher.Started.Count, launcher.Started[0].Killed, _log.Warnings));
    }

    [Fact]
    public async Task Query_TimesOutOnALoadingWorker_TheStartGoesOnToReady_TheNextQueryIsEmbedded()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var launcher = new LoadingLauncher(new HashModel());
        var config = Config();
        await using var activator = RealTimeActivator(launcher, config);
        using var inner = new WorkerEmbeddingModel(activator, config);
        var query = new QueryEmbeddingModel(inner, new Eco(), config, new ListLog<QueryEmbeddingModel>());

        var refused =
            await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
                query.EmbedAsync(["kettle"], EmbedRole.Query, Ct));
        Assert.Contains("not embedded within 2 s", refused.Message);
        launcher.Load();

        // nobody calls: the start the query began is brought up to ready without it
        await EventuallyAsync(() => Logged("runs on pipe"),
            "the worker the query started comes up without another call");
        Assert.Single(await query.EmbedAsync(["kettle"], EmbedRole.Query, Ct));
        Assert.Equal((1, 1, 0), (activator.Starts, launcher.Pipes.Count, _log.Warnings));
    }

    private bool Logged(string text)
    {
        lock (_log.Lines)
        {
            return _log.Lines.Any(l => l.Text.Contains(text, StringComparison.Ordinal));
        }
    }

    // ---- the owner's activity (EmbeddingPrewarm)

    /// <summary>Advances the fake clock by the activator's poll until <paramref name="condition" /> holds.</summary>
    private async Task PollUntilAsync(Func<bool> condition, string what)
    {
        // one activator poll per look: the clock moves only while the condition still waits
        await Poll.UntilAsync(() =>
        {
            if (condition())
                return true;
            _time.Advance(TimeSpan.FromMilliseconds(100));
            return false;
        }, what, TestTimeouts.Hang, Ct);
    }

    [Fact]
    public async Task Prewarm_StartsAStoppedWorker_ReturnsBeforeItIsReady_BringsItUpWithoutACall()
    {
        var launcher = new FakeLauncher { OpensPipe = false };
        await using var activator = Activator(launcher);
        var prewarm = new EmbeddingPrewarm(activator, new Eco());

        prewarm.OwnerActive(); // returns at once: the worker loads in the background
        await EventuallyAsync(() => activator.Awake, "the prewarm starts the worker");
        Assert.False(Logged("runs on pipe"));

        launcher.Started[0].PipeOpen = true;
        await PollUntilAsync(() => Logged("runs on pipe"), "the warm-up waits for the pipe without a call");
        await activator.Warming.WaitAsync(TestTimeouts.Hang, Ct);
        // more activity starts no other worker
        prewarm.OwnerActive();
        await activator.Warming.WaitAsync(TestTimeouts.Hang, Ct);
        using var lease = await activator.UseAsync(Ct);
        Assert.Equal((1, 1, 0), (launcher.Started.Count, activator.Starts, _log.Warnings));
    }

    [Fact]
    public async Task Prewarm_Eco_StartsNothing_AndARunningWorkerStopsAtTheNextCheck()
    {
        var launcher = new FakeLauncher();
        var eco = new Eco { Paused = true };
        await using var activator = Activator(launcher, eco: eco);
        var prewarm = new EmbeddingPrewarm(activator, eco);

        prewarm.OwnerActive();
        // the warm-up is over, and in eco it decided not to start: a start would be in the launcher by now
        await activator.Warming.WaitAsync(TestTimeouts.Hang, Ct);
        Assert.Empty(launcher.Started);

        // a worker started just before eco began stops at the next idle check; activity in eco does not keep it up
        eco.Paused = false;
        (await activator.UseAsync(Ct)).Dispose();
        eco.Paused = true;
        prewarm.OwnerActive();
        await activator.Warming.WaitAsync(TestTimeouts.Hang, Ct);
        _time.Advance(WorkerActivator.IdleCheck);
        await EventuallyAsync(() => launcher.Started[0].StopRequested,
            "stopped at the first check in eco, long before the idle time");
        Assert.Single(launcher.Started);
    }

    [Fact]
    public async Task Eco_ACallInFlight_IsNotStopped_TheWorkerStopsWhenItEnds()
    {
        var launcher = new FakeLauncher();
        var eco = new Eco();
        await using var activator = Activator(launcher, eco: eco);
        var lease = await activator.UseAsync(Ct);

        eco.Paused = true;
        // the idle check runs inside Advance: the fake clock fires its timer inline and the check decides before its first await
        _time.Advance(WorkerActivator.IdleCheck);
        Assert.False(launcher.Started[0].StopRequested);

        lease.Dispose();
        _time.Advance(WorkerActivator.IdleCheck);
        await EventuallyAsync(() => launcher.Started[0].StopRequested, "stopped at the check after the call ended");
    }

    [Fact]
    public async Task IdleStop_APromptBetweenTheCheckAndTheGate_KeepsTheWorker()
    {
        var launcher = new FakeLauncher();
        var config = Config();
        var clock = new HookedClock(_time.GetUtcNow());
        await using var activator = new WorkerActivator(launcher, config, new Eco(), clock, _log);
        (await activator.UseAsync(Ct)).Dispose();

        // the idle check runs inside Advance: the fake clock fires its timer inline and the check decides before its first await
        clock.Advance(config.IdleStop - WorkerActivator.IdleCheck);
        Assert.False(launcher.Started[0].StopRequested);

        // the check at the idle time: its first reading finds the worker idle; the owner's prompt lands before the second, under the gate
        clock.Arm(2, activator.Prewarm);
        clock.Advance(WorkerActivator.IdleCheck);
        // the check decided inside Advance; the warm-up the prompt started is over too
        await activator.Warming.WaitAsync(TestTimeouts.Hang, Ct);

        Assert.False(launcher.Started[0].StopRequested);
        Assert.Equal((1, 1), (launcher.Started.Count, activator.Starts));
    }

    [Fact]
    public async Task Prewarm_AWorkerThatNeverOpensItsPipe_IsKilledAtTheReadyDeadline_WithNoCallerWaiting()
    {
        var launcher = new FakeLauncher { OpensPipe = false };
        await using var activator = Activator(launcher, Config() with { Ready = TimeSpan.FromSeconds(60) });

        new EmbeddingPrewarm(activator, new Eco()).OwnerActive();
        await EventuallyAsync(() => activator.Awake, "the prewarm starts the worker");

        // the fake clock runs on, 5 s at a time, to 55 s; nobody calls
        for (var i = 0; i < 11; i++)
        {
            var armed = _time.Armed;
            _time.Advance(TimeSpan.FromSeconds(5));
            // the ready watch's 100 ms wait fired: the step ends once it looked and armed its next wait (or killed)
            await Poll.UntilAsync(() => _time.Armed > armed || launcher.Started[0].Killed, "the ready watch's next look",
                TestTimeouts.Hang, Ct);
        }

        Assert.False(launcher.Started[0].Killed, "not before the deadline");
        await PollUntilAsync(() => launcher.Started[0].Killed, "killed once the ready time ran out");

        await activator.Warming.WaitAsync(TestTimeouts.Hang, Ct);
        Assert.Equal((1, false, 1), (launcher.Started.Count, activator.Awake, _log.Warnings));
        Assert.Contains("did not open its pipe within 60 s", _log.Lines.Single(l => l.Level == LogLevel.Warning).Text);
    }

    [Fact]
    public async Task Prewarm_Activity_CountsAsACall_ForTheIdleStop()
    {
        var launcher = new FakeLauncher();
        var config = Config();
        await using var activator = Activator(launcher, config);
        var prewarm = new EmbeddingPrewarm(activator, new Eco());
        (await activator.UseAsync(Ct)).Dispose();

        // the owner prompts 9 minutes after the last find: not idle two minutes later
        _time.Advance(TimeSpan.FromMinutes(9));
        prewarm.OwnerActive();
        await activator.Warming.WaitAsync(TestTimeouts.Hang, Ct);
        // the idle check runs inside Advance: the fake clock fires its timer inline and the check decides before its first await
        _time.Advance(TimeSpan.FromMinutes(2));
        Assert.False(launcher.Started[0].StopRequested);

        // ten minutes after the last activity it stops
        _time.Advance(TimeSpan.FromMinutes(9));
        await EventuallyAsync(() => launcher.Started[0].StopRequested, "stopped ten minutes after the last activity");
        Assert.Single(launcher.Started);
    }

    [Fact]
    public async Task Prewarm_AFailedStart_IsLoggedOnce_NeverThrown_ThePauseHolds()
    {
        var launcher = new FakeLauncher { CannotStart = "the worker executable is missing" };
        await using var activator = Activator(launcher);
        var prewarm = new EmbeddingPrewarm(activator, new Eco());

        for (var i = 0; i < 3; i++)
        {
            prewarm.OwnerActive();
            await activator.Warming.WaitAsync(TestTimeouts.Hang, Ct);
        }

        Assert.Equal(1, _log.Warnings);
        Assert.Empty(launcher.Started);
        Assert.Contains("is not started again before",
            (await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct))).Message);
    }
}
