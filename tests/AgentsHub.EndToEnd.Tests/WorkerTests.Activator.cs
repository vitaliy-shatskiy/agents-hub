using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using AgentsHub.Core.Embedding;
using AgentsHub.Search.Embeddings;
using AgentsHub.Worker.Indexer;
using Microsoft.Extensions.Logging;
using WorkerProgram = AgentsHub.Worker.Indexer.Program;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class WorkerTests
{
    [Fact]
    public async Task Activator_StartsOnFirstCall_StopsWhenIdle()
    {
        var launcher = new FakeLauncher();
        var config = Config();
        await using var activator = Activator(launcher, config);
        Assert.Empty(launcher.Started); // nothing starts before a call

        (await activator.UseAsync(Ct)).Dispose();
        (await activator.UseAsync(Ct)).Dispose();
        Assert.Single(launcher.Started);

        // used again 9 minutes later: still not idle a minute and a half after that
        _time.Advance(TimeSpan.FromMinutes(9));
        (await activator.UseAsync(Ct)).Dispose();
        _time.Advance(TimeSpan.FromSeconds(90));
        Assert.False(launcher.Started[0].StopRequested);

        _time.Advance(config.IdleStop);
        await EventuallyAsync(() => launcher.Started[0].Disposed, "the idle worker is stopped");
        Assert.True(launcher.Started[0].StopRequested);
        Assert.False(launcher.Started[0].Killed);

        // the next call starts it again
        (await activator.UseAsync(Ct)).Dispose();
        Assert.Equal((2, 2), (launcher.Started.Count, activator.Starts));
    }

    [Fact]
    public async Task Activator_CallInFlight_IsNotStoppedAsIdle()
    {
        var launcher = new FakeLauncher();
        await using var activator = Activator(launcher);

        var call = await activator.UseAsync(Ct);
        // the idle check runs inside Advance: the fake clock fires its timer inline and the check decides before its first await
        _time.Advance(TimeSpan.FromHours(1));
        Assert.False(launcher.Started[0].StopRequested);

        // the idle time counts from the end of the call
        call.Dispose();
        _time.Advance(TimeSpan.FromMinutes(9));
        Assert.False(launcher.Started[0].StopRequested);
        _time.Advance(TimeSpan.FromMinutes(2));
        await EventuallyAsync(() => launcher.Started[0].StopRequested, "stopped ten minutes after the call ended");
    }

    [Fact]
    public async Task Activator_WorkerRefusesToStart_Unavailable_BacksOff_LogsOnce()
    {
        const string line =
            "embedding unavailable: the model 'C:\\models\\e5\\model.onnx' cannot be loaded: not a model";
        var launcher = new FakeLauncher { ExitsWith = 3, Error = line };
        await using var activator = Activator(launcher);

        var first = await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct));
        Assert.Equal($"the embedding worker exited with code 3: {line}", first.Message);
        // no crash loop: calls within the pause start nothing, and say when the next start is
        for (var i = 0; i < 20; i++)
            Assert.Contains("is not started again before",
                (await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct))).Message);
        Assert.Single(launcher.Started);
        Assert.True(launcher.Started[0].Disposed);

        // the pause doubles: 5 s, then 10 s
        _time.Advance(WorkerActivator.FirstPause);
        await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct));
        Assert.Equal(2, launcher.Started.Count);
        _time.Advance(WorkerActivator.FirstPause);
        await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct));
        Assert.Equal(2, launcher.Started.Count);
        _time.Advance(WorkerActivator.FirstPause);
        await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct));
        Assert.Equal(3, launcher.Started.Count);
        // and never grows past the longest
        for (var i = 0; i < 12; i++)
        {
            _time.Advance(WorkerActivator.LongestPause);
            await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct));
        }

        Assert.Equal(15, launcher.Started.Count);
        // one line for the one reason, however many calls and starts
        Assert.Equal(1, _log.Warnings);
        Assert.Contains(line, _log.Lines.Single(l => l.Level == LogLevel.Warning).Text);

        // the owner fixes the model: the next start after the pause works, and a later failure is logged again
        launcher.ExitsWith = null;
        _time.Advance(WorkerActivator.LongestPause);
        (await activator.UseAsync(Ct)).Dispose();
        activator.Succeeded();
        launcher.Started[^1].ExitCode = 1;
        launcher.Started[^1].PipeOpen = false;
        launcher.ExitsWith = 3;
        await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct));
        Assert.Equal(2, _log.Warnings);
    }

    [Fact]
    public async Task Activator_ExecutableMissing_Unavailable_BacksOff()
    {
        var config = Config() with { WorkerPath = Path.Combine(_root, "absent", EmbeddingConfig.WorkerFile) };
        await using var activator =
            Activator(new ProcessWorkerLauncher(config, new ListLog<ProcessWorkerLauncher>()), config);

        var missing = await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct));
        var again = await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct));

        Assert.Contains("does not exist (Embedding:WorkerPath)", missing.Message);
        Assert.Contains("is not started again before", again.Message);
        Assert.Equal((0, 1), (activator.Starts, _log.Warnings));
    }

    [Fact]
    public async Task Activator_MissingModelDirectory_Unavailable_StartsNothing_LogsOnce()
    {
        var launcher = new FakeLauncher();
        var absent = Path.Combine(_root, "absent-model");
        await using var activator = Activator(launcher, Config() with { ModelDir = absent });

        for (var i = 0; i < 5; i++)
            Assert.Contains("does not exist or is not readable",
                (await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct))).Message);

        Assert.Empty(launcher.Started);
        Assert.Equal(1, _log.Warnings);
        // placed by the owner: the very next call starts the worker, no pause to sit out
        Directory.Move(ModelDir(), absent);
        (await activator.UseAsync(Ct)).Dispose();
        Assert.Single(launcher.Started);
    }

    [Fact]
    public async Task Activator_NotReadyInTime_KillsTheWorker()
    {
        var launcher = new FakeLauncher { OpensPipe = false };
        var config = Config();
        var activator = Activator(launcher, config);
        try
        {
            var call = activator.UseAsync(Ct);
            // the clock moves a second at a time only while the call still waits
            await Poll.UntilAsync(() =>
            {
                if (call.IsCompleted)
                    return true;
                _time.Advance(TimeSpan.FromSeconds(1));
                return false;
            }, "the call to give up on the pipe", TestTimeouts.Hang, Ct);

            Assert.Contains("did not open its pipe within 10 s",
                (await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => call.WaitAsync(TestTimeouts.Hang, Ct))).Message);
            Assert.True(launcher.Started[0].Killed);
            Assert.True(launcher.Started[0].Disposed);
            // bounded: a second start would wait on the fake clock for ever
            Assert.Contains("is not started again before",
                (await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
                    activator.UseAsync(Ct).WaitAsync(TestTimeouts.Hang, Ct))).Message);
            Assert.Single(launcher.Started);
        }
        finally
        {
            // bounded: a stop waits for a call that holds the activator, and a call stuck on the fake clock would hold it for ever
            await activator.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Hang, Ct);
        }
    }

    [Fact]
    public async Task Activator_HostStops_WorkerStopped_NoneStartedAfter()
    {
        var launcher = new FakeLauncher();
        await using var activator = Activator(launcher);
        (await activator.UseAsync(Ct)).Dispose();

        await activator.StopAsync(Ct);

        Assert.True(launcher.Started[0].StopRequested);
        Assert.True(launcher.Started[0].Disposed);
        Assert.Contains("the hub is stopping",
            (await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct))).Message);
        Assert.Single(launcher.Started);
    }

    [Fact]
    [Trait("Category", "Integration")] // starts the real worker exe
    public async Task RealWorker_UnloadableModel_ExitsUnavailable_NothingLeftRunning()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        Assert.True(File.Exists(WorkerExe), WorkerExe);
        var config = Config() with { Ready = TimeSpan.FromSeconds(60) };
        var launcher = new RecordingLauncher(new ProcessWorkerLauncher(config, new ListLog<ProcessWorkerLauncher>()));
        await using var activator = new WorkerActivator(launcher, config, new Eco(), TimeProvider.System, _log);

        var refused = await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => activator.UseAsync(Ct));

        // the worker's own exit code and its one line: it has exited, by itself
        Assert.StartsWith(
            $"the embedding worker exited with code {WorkerProgram.ExitUnavailable}: embedding unavailable: the model '",
            refused.Message);
        Assert.Contains("model.onnx' cannot be loaded", refused.Message);
        Assert.Equal((1, 1), (activator.Starts, _log.Warnings));
        Assert.True(Exited(Assert.Single(launcher.Pids)));
        Assert.DoesNotContain(Directory.EnumerateFiles(@"\\.\pipe\"),
            p => Path.GetFileName(p).StartsWith(config.PipePrefix, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RealWorker_RealModel_EmbedsOverThePipe_ExitsWhenTheCoreLetsGo()
    {
        const string variable = "AGENTSHUB_TEST_MODEL_DIR";
        var dir = Environment.GetEnvironmentVariable(variable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(dir),
            $"set {variable} to a local model directory (model.onnx and vocab.txt or sentencepiece.bpe.model)");
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var config = Config("real-model") with { ModelDir = dir, Ready = TimeSpan.FromSeconds(120) };
        var activator = new WorkerActivator(new ProcessWorkerLauncher(config, new ListLog<ProcessWorkerLauncher>()),
            config, new Eco(), TimeProvider.System, _log);
        using var model = new WorkerEmbeddingModel(activator, config);

        var vectors =
            await model.EmbedAsync(["The kettle is descaled monthly.", "Чайник очищують від накипу щомісяця."],
                EmbedRole.Passage, Ct);

        Assert.All(vectors, v => Assert.Equal(1.0, Math.Sqrt(v.ToArray().Sum(x => (double)x * x)), 3));
        Assert.Equal(model.Info.Dimensions, vectors[0].Length);

        bool Ours()
        {
            return Directory.EnumerateFiles(@"\\.\pipe\").Any(p =>
                Path.GetFileName(p).StartsWith(config.PipePrefix, StringComparison.OrdinalIgnoreCase));
        }

        Assert.True(Ours());
        // the core lets go of the worker's input, as it does when it stops or dies: the worker exits by itself
        await activator.DisposeAsync();
        await EventuallyAsync(() => !Ours(), "the worker's pipe is gone");
    }

    private static bool Exited(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true; // no process of that id runs any more
        }
    }

    [Fact]
    public async Task RealWorker_RealModel_IdleStop_ProcessExits_NextCallStartsAnother()
    {
        const string variable = "AGENTSHUB_TEST_MODEL_DIR";
        var dir = Environment.GetEnvironmentVariable(variable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(dir),
            $"set {variable} to a local model directory (model.onnx and vocab.txt or sentencepiece.bpe.model)");
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        // a short idle: the activator looks every IdleCheck, so the stop comes within IdleCheck of the idle time running out
        var config = Config("real-model") with
        {
            ModelDir = dir,
            Ready = TimeSpan.FromSeconds(120),
            IdleStop = TimeSpan.FromSeconds(2)
        };
        var launcher = new RecordingLauncher(new ProcessWorkerLauncher(config, new ListLog<ProcessWorkerLauncher>()));
        await using var activator = new WorkerActivator(launcher, config, new Eco(), TimeProvider.System, _log);
        using var model = new WorkerEmbeddingModel(activator, config);

        Assert.Single(await model.EmbedAsync(["The kettle is descaled monthly."], EmbedRole.Passage, Ct));
        var first = Assert.Single(launcher.Pids);
        Assert.False(Exited(first));

        // no call: the worker process exits by itself within the idle time plus one check
        await Poll.UntilAsync(() => Exited(first), $"worker {first} to exit within {config.IdleStop + WorkerActivator.IdleCheck} of its last call",
            config.IdleStop + WorkerActivator.IdleCheck + TimeSpan.FromSeconds(15), Ct);
        Assert.Contains(_log.Lines, l => l.Text.Contains("embedding worker stopped after", StringComparison.Ordinal));

        // the next call starts a new process and is answered
        var again = await model.EmbedAsync(["Чайник очищують від накипу щомісяця."], EmbedRole.Passage, Ct);
        Assert.Equal(model.Info.Dimensions, Assert.Single(again).Length);
        Assert.Equal(2, activator.Starts);
        Assert.NotEqual(first, launcher.Pids[1]);
        Assert.False(Exited(launcher.Pids[1]));

        await activator.DisposeAsync();
        await EventuallyAsync(() => Exited(launcher.Pids[1]), "the second worker exits with the core");
    }

    [Fact]
    [SupportedOSPlatform("windows")] // the drain
    public async Task ParentWatch_InputClosed_Completes_AndStopsTheWorker()
    {
        using var coreEnd = new AnonymousPipeServerStream(PipeDirection.Out);
        using var workerEnd = new AnonymousPipeClientStream(PipeDirection.In, coreEnd.ClientSafePipeHandle);
        using var lifetime = new FakeLifetime();
        using var log = new StringWriter();

        ParentWatch.StopWhenClosed(workerEnd, lifetime, log);
        // the core holds its end: the watch reads what arrives and reads on. A drain returns once the watch has read every
        // byte, so a second drained write proves a read after data - a watch that had stopped would leave it waiting
        var reads = Task.Run(() =>
        {
            for (var i = 0; i < 2; i++)
            {
                coreEnd.WriteByte(0);
                coreEnd.WaitForPipeDrain();
            }
        }, Ct);
        await Poll.UntilAsync(() => reads.IsCompleted, "the watch to read two writes of the core", TestTimeouts.Hang,
            Ct);
        await reads;
        Assert.False(lifetime.StopRequested.Task.IsCompleted); // the worker runs

        await coreEnd.DisposeAsync(); // the core stops, or dies: its handle closes either way
        await lifetime.StopRequested.Task.WaitAsync(TestTimeouts.Hang, Ct);

        Assert.Contains("stopping: the core closed the worker's input", log.ToString());
    }

    [Fact]
    public async Task Pump_UnavailableModel_LoggedOncePerStreak_AFailedRunNeverStopsIt_TheNextRunEmbeds()
    {
        var refresh = new ScriptedRefresh(
            () => throw new EmbeddingUnavailableException("no model directory is configured (Embedding:ModelDir)"),
            () => throw new EmbeddingUnavailableException("no model directory is configured (Embedding:ModelDir)"),
            () => throw new InvalidOperationException("the store failed"),
            () => new EmbedBatch(3, [], false));
        var log = new ListLog<EmbeddingPump>();
        using var pump = new EmbeddingPump(new EmbedJob(refresh, _time, 8), Config(), _time, log);

        Assert.Null(await pump.RunOnceAsync(Ct));
        Assert.Null(await pump.RunOnceAsync(Ct));
        Assert.Equal(1, log.Warnings);
        Assert.Null(await pump.RunOnceAsync(Ct));
        Assert.Equal(2, log.Warnings);
        Assert.Equal("3 facts embedded", (await pump.RunOnceAsync(Ct))!.Detail);
        Assert.Equal(2, log.Warnings);
    }

    [Fact]
    public async Task Pump_RunsNothingAtStart_ThenOncePerPeriod()
    {
        var refresh = new ScriptedRefresh();
        using var pump = new EmbeddingPump(new EmbedJob(refresh, _time),
            Config() with { RefreshEvery = TimeSpan.FromMinutes(5) }, _time, new ListLog<EmbeddingPump>());

        await pump.StartAsync(Ct);
        _time.Advance(TimeSpan.FromMinutes(4));
        // the period's timer, armed by StartAsync, is the pump's only wake-up: it did not fire
        Assert.Equal(0, _time.Fired);
        Assert.Equal(0, refresh.Runs);

        _time.Advance(TimeSpan.FromMinutes(1));
        await EventuallyAsync(() => refresh.Runs == 1, "one run after the first period");
        _time.Advance(TimeSpan.FromMinutes(5));
        await EventuallyAsync(() => refresh.Runs == 2, "one run per period");
        await pump.StopAsync(Ct);
    }
}
