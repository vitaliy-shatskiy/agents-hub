using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using AgentsHub.Search.Embeddings;

namespace AgentsHub.Core.Embedding;

/// <summary>
///     Starts the Indexer worker on the first call or <see cref="Prewarm" /> (D6), stops it after
///     <see cref="EmbeddingConfig.IdleStop" /> without use, when the eco signal pauses (D97) and with the core. Calls go
///     only to the pipe of the process it started (<see cref="WorkerLease.ProcessId" />). Every failure is
///     <see cref="EmbeddingUnavailableException" />; after a failed start, an exit or repeated timeouts the next start
///     waits a pause that doubles from <see cref="FirstPause" /> to <see cref="LongestPause" /> until a call succeeds.
///     Each reason is logged once.
/// </summary>
public sealed partial class WorkerActivator : IHostedService, IAsyncDisposable
{
    internal static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan IdleCheck = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ErrorStreamWait = TimeSpan.FromSeconds(2);
    private readonly EmbeddingConfig _config;
    private readonly IEcoSignal _eco;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly ITimer _idle;

    private readonly IWorkerLauncher _launcher;
    private readonly ILogger<WorkerActivator> _log;
    private readonly TimeProvider _time;
    private int _failures;
    private int _generation;
    private int _inFlight;
    private string? _lastReason;
    private long _lastUseTicks;
    private string? _logged;

    private string _pipe = "";

    // CA2213: the field is disposed in StopProcessAsync, which DisposeAsync reaches through StopAsync
    [SuppressMessage("Usage", "CA2213", Justification = "disposed in StopProcessAsync, which DisposeAsync reaches")]
    private IWorkerProcess? _process;

    private bool _ready;
    private DateTimeOffset _retryAt;
    private DateTimeOffset _startedAt;
    private bool _stopped;
    private int _timeouts;
    private Task _warm = Task.CompletedTask;
    private int _warming;

    public WorkerActivator(IWorkerLauncher launcher, EmbeddingConfig config, IEcoSignal eco, TimeProvider time,
        ILogger<WorkerActivator> log)
    {
        _launcher = launcher;
        _config = config;
        _eco = eco;
        _time = time;
        _log = log;
        _lastUseTicks = time.GetUtcNow().UtcTicks;
        _idle = time.CreateTimer(_ => _ = StopIfIdleAsync(), null, IdleCheck, IdleCheck);
    }

    /// <summary>How many times a worker process was started (for tests and the footprint report).</summary>
    public int Starts { get; private set; }

    /// <summary>True while a worker process of this activator's own runs (the site's status bar).</summary>
    public bool Awake => Volatile.Read(ref _process) is not null;

    /// <summary>The last warm-up, done or not (for tests).</summary>
    internal Task Warming => Volatile.Read(ref _warm);

    public async ValueTask DisposeAsync()
    {
        await _idle.DisposeAsync();
        if (!_stopped)
            await StopAsync(CancellationToken.None);
        _gate.Dispose();
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <summary>The core stops: so does the worker it started, and no call starts another.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(CancellationToken.None);
        try
        {
            _stopped = true;
            await StopProcessAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>A running worker of this activator's own for the length of one call.</summary>
    /// <exception cref="EmbeddingUnavailableException">No worker runs and none could be started now.</exception>
    /// <exception cref="OperationCanceledException">
    ///     <paramref name="ct" /> was cancelled; a worker still loading goes on
    ///     loading.
    /// </exception>
    public async Task<WorkerLease> UseAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _inFlight);
        try
        {
            var (pipe, pid, generation) = await EnsureRunningAsync(ct);
            return new WorkerLease(pipe, pid, generation, Release);
        }
        catch
        {
            Release();
            throw;
        }
    }

    /// <summary>Resets the pause, the timeout count and the once-only logging after an answered call.</summary>
    public void Succeeded()
    {
        Volatile.Write(ref _failures, 0);
        Volatile.Write(ref _timeouts, 0);
        Volatile.Write(ref _logged, null);
    }

    /// <summary>After <see cref="EmbeddingConfig.RecycleAfterTimeouts" /> timeouts in a row the worker is killed as hung.</summary>
    public async Task TimedOutAsync(WorkerLease lease)
    {
        await _gate.WaitAsync(CancellationToken.None);
        try
        {
            if (lease.Generation != _generation || _process is null)
                return; // a worker that is gone already
            if (++_timeouts < _config.RecycleAfterTimeouts)
                return;
            _timeouts = 0;
            var worker = _process;
            _process = null;
            worker.Kill();
            worker.Dispose();
            Fail(
                $"the embedding worker did not answer {_config.RecycleAfterTimeouts} calls in a row within their time and was stopped");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The ready worker. The gate is held for one look at a time, never across the wait between two.</summary>
    private async Task<(string Pipe, int Pid, int Generation)> EnsureRunningAsync(CancellationToken ct)
    {
        var loading = false;
        try
        {
            while (true)
            {
                if (await LookAsync(ct) is { } ready)
                    return ready;
                loading = true;
                await Task.Delay(Poll, _time, ct);
            }
        }
        catch (OperationCanceledException) when (loading && ct.IsCancellationRequested)
        {
            // the caller gave up waiting, not the start: that goes on to ready, so the next call finds the worker
            WarmInBackground();
            throw;
        }
    }

    /// <summary>One look under the gate: the ready worker, or null while ours is still loading (started now if none runs).</summary>
    private async Task<(string Pipe, int Pid, int Generation)?> LookAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_stopped)
                throw new EmbeddingUnavailableException("the hub is stopping");
            if (_process is { HasExited: true } gone)
            {
                await gone.WaitForExitAsync(ErrorStreamWait);
                var why = Describe(gone);
                _process = null;
                gone.Dispose();
                throw Fail(why);
            }

            if (_process is { } running && _ready && _launcher.PipeExists(_pipe))
                return (_pipe, running.Id, _generation);
            if (_process is null)
                Start();
            var worker = _process!;
            // ours and not listening yet: just started, or loading while an earlier caller gave up waiting
            if (!_launcher.PipeExists(_pipe))
            {
                if (worker.HasExited)
                {
                    await worker.WaitForExitAsync(ErrorStreamWait);
                    var why = Describe(worker);
                    _process = null;
                    worker.Dispose();
                    throw Fail(why);
                }

                if (_time.GetUtcNow() - _startedAt < _config.Ready)
                    return null;
                _process = null;
                worker.Kill();
                worker.Dispose();
                throw Fail(
                    $"the embedding worker did not open its pipe within {_config.Ready.TotalSeconds:0} s and was stopped");
            }

            if (!_ready)
                LogStarted(_log, _pipe, worker.Id, _config.ModelName);
            _ready = true;
            return (_pipe, worker.Id, _generation);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    ///     Counts as activity for the idle stop and starts a missing worker in the background. The caller never waits. The
    ///     eco rule is the caller's.
    /// </summary>
    public void Prewarm()
    {
        Volatile.Write(ref _lastUseTicks, _time.GetUtcNow().UtcTicks);
        WarmInBackground();
    }

    /// <summary>One warm-up at a time, on the thread pool: not even the process start is the caller's to wait for.</summary>
    private void WarmInBackground()
    {
        if (Interlocked.CompareExchange(ref _warming, 1, 0) == 0)
            Volatile.Write(ref _warm, Task.Run(WarmAsync));
    }

    /// <summary>Brings the worker up to ready with no caller to give up. Never throws.</summary>
    private async Task WarmAsync()
    {
        try
        {
            (await UseAsync(CancellationToken.None)).Dispose();
        }
        catch (EmbeddingUnavailableException)
        {
            // logged once where it arose; a pause that still runs is not logged again
        }
        catch (ObjectDisposedException)
        {
            // the hub stopped meanwhile
        }
#pragma warning disable CA1031 // fire-and-forget: whatever else fails is logged, never thrown at nobody
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogWarmFailed(_log, ex);
        }
        finally
        {
            Volatile.Write(ref _warming, 0);
        }
    }

    /// <summary>Starts a worker on a fresh pipe name, unless the pause is not over or there is no model. Under the gate.</summary>
    private void Start()
    {
        if (_failures > 0 && _time.GetUtcNow() < _retryAt)
            throw new EmbeddingUnavailableException(
                $"{_lastReason}; the worker is not started again before {_retryAt:HH:mm:ss} UTC");
        try
        {
            // nothing is started for a model that is not there
            EmbeddingModelDirectory.Resolve(_config.ModelDir);
        }
        catch (EmbeddingUnavailableException ex)
        {
            LogOnce(ex.Message);
            throw;
        }

        var pipe = string.Create(CultureInfo.InvariantCulture,
            $"{_config.PipePrefix}-{Environment.ProcessId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}");
        try
        {
            _process = _launcher.Start(pipe);
        }
        catch (EmbeddingUnavailableException ex)
        {
            throw Fail(ex.Message);
        }

        _pipe = pipe;
        _ready = false;
        _generation++;
        _timeouts = 0;
        Starts++;
        _startedAt = _time.GetUtcNow();
    }

    private static string Describe(IWorkerProcess worker)
    {
        return worker.LastErrorLine is { Length: > 0 } line
            ? $"the embedding worker exited with code {worker.ExitCode}: {line}"
            : $"the embedding worker exited with code {worker.ExitCode}";
    }

    /// <summary>Counts a failed start, sets the pause before the next one, logs the reason once.</summary>
    private EmbeddingUnavailableException Fail(string reason)
    {
        _failures++;
        var pause = TimeSpan.FromTicks(Math.Min(LongestPause.Ticks, FirstPause.Ticks << Math.Min(_failures - 1, 20)));
        _retryAt = _time.GetUtcNow() + pause;
        _lastReason = reason;
        LogOnce(reason);
        return new EmbeddingUnavailableException(reason);
    }

    private void LogOnce(string reason)
    {
        if (reason == _logged)
            return;
        _logged = reason;
        LogUnavailable(_log, reason);
    }

    private void Release()
    {
        Volatile.Write(ref _lastUseTicks, _time.GetUtcNow().UtcTicks);
        Interlocked.Decrement(ref _inFlight);
    }

    private bool IdleLongEnough()
    {
        return _time.GetUtcNow().UtcTicks - Volatile.Read(ref _lastUseTicks) >= _config.IdleStop.Ticks;
    }

    private async Task StopIfIdleAsync()
    {
        if (Volatile.Read(ref _inFlight) > 0 || Volatile.Read(ref _process) is null)
            return;
        // a running worker stops at this tick once eco begins, not after the idle time
        var eco = _eco.Paused;
        if (!eco && !IdleLongEnough())
            return;
        try
        {
            await _gate.WaitAsync();
        }
        catch (ObjectDisposedException)
        {
            return; // disposed between the tick and here
        }

        try
        {
            if (_process is null || Volatile.Read(ref _inFlight) > 0)
                return;
            // a prompt that arrived between the look above and the gate keeps the worker
            if (!eco && !IdleLongEnough())
                return;
            await StopProcessAsync();
            if (eco)
                LogEcoStop(_log);
            else
                LogIdleStop(_log, _config.IdleStop.TotalMinutes);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Asks the worker to stop, waits <see cref="StopGrace" />, then ends it. Under the gate.</summary>
    private async Task StopProcessAsync()
    {
        if (_process is not { } worker)
            return;
        _process = null;
        worker.RequestStop();
        if (!await worker.WaitForExitAsync(StopGrace))
            worker.Kill();
        worker.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "embedding unavailable: {Reason}")]
    static partial void LogUnavailable(ILogger log, string reason);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "embedding worker {Pid} runs on pipe {Pipe} with model {Model}")]
    static partial void LogStarted(ILogger log, string pipe, int pid, string model);

    [LoggerMessage(Level = LogLevel.Warning, Message = "the embedding worker could not be warmed up")]
    static partial void LogWarmFailed(ILogger log, Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "embedding worker stopped: the eco mode began")]
    static partial void LogEcoStop(ILogger log);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "embedding worker stopped after {Minutes} min without a call")]
    static partial void LogIdleStop(ILogger log, double minutes);
}