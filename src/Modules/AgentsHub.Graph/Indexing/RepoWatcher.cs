using System.Diagnostics;

namespace AgentsHub.Graph.Indexing;

/// <summary>
/// Watches an index root and hands changed paths to a callback in debounced, non-overlapping batches; constant churn
/// cannot starve a batch. An oversized burst or a watcher error asks for a full run through onLost, and the OS
/// watcher is rebuilt with a doubling wait. A lost event is not a lost change: the hourly full run catches up.
/// DisposeAsync flushes the pending paths; Dispose drops them.
/// </summary>
public sealed class RepoWatcher : IDisposable, IAsyncDisposable
{
    public const int MaxWaitFactor = 5;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Lock _gate = new();
    private readonly Task _loop;
    private readonly Func<long> _now;
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task> _onBatch;
    private readonly Action<Exception>? _onError;
    private readonly Action? _onLost;
    private readonly WatcherOptions _options;
    private readonly HashSet<string> _pending = new(PathComparer);
    private readonly TimeSpan _quiet;

    private readonly string _root;
    private bool _disposed;
    private bool _draining;
    private long _firstAt;
    private long _lastAt;
    private bool _lost;
    private bool _restart;
    private int _restarts;
    private FileSystemWatcher? _watcher;

    public RepoWatcher(string root, TimeSpan quiet, Func<IReadOnlyList<string>, CancellationToken, Task> onBatch,
        Action<Exception>? onError = null,
        Action? onLost = null, WatcherOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(onBatch);
        _root = Path.GetFullPath(root);
        _onBatch = onBatch;
        _onError = onError;
        _onLost = onLost;
        _quiet = quiet;
        _options = options ?? new WatcherOptions();
        _now = _options.NowMs ?? (() => Environment.TickCount64);
        _delay = _options.Delay ?? Task.Delay;
        Start();
        _loop = Task.Run(LoopAsync);
    }

    public int Restarts => Volatile.Read(ref _restarts);

    public async ValueTask DisposeAsync()
    {
        StopWatching();
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _draining = true;
        }

        StopWatching(); // one a restart built meanwhile
        await _drain.CancelAsync().ConfigureAwait(false);
        _wake.Release();
        await _loop.ConfigureAwait(false);
    }

    public void Dispose()
    {
        Cancel();
    }

    private void Start()
    {
        var watcher = new FileSystemWatcher(_root)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = 65536,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size |
                           NotifyFilters.DirectoryName
        };
        watcher.Changed += (_, e) => Notify(WatcherChangeTypes.Changed, e.FullPath);
        watcher.Created += (_, e) => Notify(WatcherChangeTypes.Created, e.FullPath);
        watcher.Deleted += (_, e) => Notify(WatcherChangeTypes.Deleted, e.FullPath);
        watcher.Renamed += (_, e) =>
        {
            Notify(WatcherChangeTypes.Deleted, e.OldFullPath);
            Notify(WatcherChangeTypes.Renamed, e.FullPath);
        };
        watcher.Error += (_, e) => NotifyError(e.GetException());
        lock (_gate)
        {
            if (_disposed)
            {
                watcher.Dispose();
                return;
            }

            _watcher = watcher;
        }

        watcher.EnableRaisingEvents = true;
    }

    private void StopWatching()
    {
        FileSystemWatcher? watcher;
        lock (_gate)
        {
            (watcher, _watcher) = (_watcher, null);
        }

        if (watcher is null)
            return;
        watcher.EnableRaisingEvents = false;
        watcher.Dispose();
    }

    private void Log(string message)
    {
        (_options.Log ?? (m => Trace.TraceError(m)))(message);
    }

    private bool Skipped(string path)
    {
        var relative = Path.GetRelativePath(_root, path).Replace('\\', '/');
        return relative.Split('/').Any(d => Indexer.Skipped.Contains(d, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>One file system event; a host may report a change it learns of another way.</summary>
    public void Notify(WatcherChangeTypes kind, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Skipped(path))
            return;
        // Windows raises this on every atomic save; it must never become a walk of the subtree
        if (kind == WatcherChangeTypes.Changed && Directory.Exists(path))
            return;
        lock (_gate)
        {
            if (_disposed)
                return;
            if (_pending.Count >= Math.Max(1, _options.MaxBatch) && !_pending.Contains(path))
            {
                // more than a batch: a full run costs less than this many single files
                _pending.Clear();
                _lost = true;
            }
            else
            {
                var now = _now();
                if (_pending.Count == 0)
                    _firstAt = now;
                _lastAt = now;
                _pending.Add(path);
            }
        }

        _wake.Release();
    }

    /// <summary>The OS watcher failed: events were lost.</summary>
    public void NotifyError(Exception cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        lock (_gate)
        {
            if (_disposed)
                return;
            _pending.Clear();
            _restart = true;
        }

        if (_onError is null)
            Log($"watcher of {_root} failed: {cause.Message}");
        Report("onError", () => _onError?.Invoke(cause));
        _wake.Release();
    }

    /// <summary>Rebuilds the OS watcher after 1 s, then with a doubling wait, until it runs or disposal.</summary>
    private async Task RestartAsync(CancellationToken ct)
    {
        var wait = TimeSpan.FromSeconds(1);
        while (true)
        {
            StopWatching();
            await _delay(wait, ct).ConfigureAwait(false);
            try
            {
                Start();
                break;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException
                                           or PlatformNotSupportedException)
            {
                wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, WatcherOptions.MaxBackoff.Ticks));
                Log($"watcher of {_root} could not be built again ({ex.Message}); next try in {wait.TotalSeconds} s");
            }
        }

        Interlocked.Increment(ref _restarts);
        lock (_gate)
        {
            _lost = true;
        }
    }

    private async Task LoopAsync()
    {
        var ct = _stop.Token;
        try
        {
            while (true)
            {
                bool draining;
                lock (_gate)
                {
                    draining = _draining;
                }

                bool flagged;
                lock (_gate)
                {
                    flagged = _restart ||
                              _lost; // raised while a batch was debounced or running: no event will wake for it
                }

                if (!draining && !flagged)
                    await _wake.WaitAsync(ct).ConfigureAwait(false);
                bool restart, lost;
                lock (_gate)
                {
                    (restart, _restart) = (_restart && !_draining, false);
                }

                if (restart)
                {
                    using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, _drain.Token);
                    try
                    {
                        await RestartAsync(both.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        // DisposeAsync: the last batch goes out below, no watcher is built
                    }
                }

                lock (_gate)
                {
                    (lost, _lost) = (_lost && !_draining, false);
                }

                if (lost)
                    Report("onLost", () => _onLost?.Invoke());
                List<string> batch;
                while (true)
                {
                    TimeSpan wait;
                    lock (_gate)
                    {
                        if (_draining)
                            break;
                        var now = _now();
                        var due = Math.Min(_lastAt + (long)_quiet.TotalMilliseconds,
                            _firstAt + (long)(_quiet.TotalMilliseconds * MaxWaitFactor));
                        wait = TimeSpan.FromMilliseconds(Math.Max(0, due - now));
                    }

                    if (wait <= TimeSpan.Zero)
                        break;
                    await _delay(wait, ct).ConfigureAwait(false);
                }

                lock (_gate)
                {
                    batch = [.. _pending.Order(StringComparer.Ordinal)];
                    _pending.Clear();
                }

                while (_wake.CurrentCount > 0 && _wake.Wait(0))
                {
                    // the events of this batch are consumed with it
                }

                if (batch.Count > 0)
                    await RunBatchAsync(batch, ct).ConfigureAwait(false);
                lock (_gate)
                {
                    if (_draining && _pending.Count == 0)
                        return;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // disposed
        }
    }

    private async Task RunBatchAsync(List<string> batch, CancellationToken ct)
    {
        try
        {
            await _onBatch(batch, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // a failed batch goes to onError; the loop and the next batches go on
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (_onError is null)
                Log($"watcher of {_root}: a batch failed: {ex}");
            Report("onError", () => _onError?.Invoke(ex));
        }
    }

    private void Report(string what, Action call)
    {
        try
        {
            call();
        }
#pragma warning disable CA1031 // a callback that throws must not kill the watcher's thread
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log($"watcher of {_root}: {what} threw: {ex}");
        }
    }

    /// <summary>Dispose, then waits for the loop: what a host calls before closing what a batch reads.</summary>
    public Task StopAsync()
    {
        Cancel();
        return _loop;
    }

    private void Cancel()
    {
        StopWatching();
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _pending.Clear();
        }

        StopWatching(); // one a restart built meanwhile
        _stop.Cancel();
    }
#pragma warning disable CA2213 // the loop may still hold them when Dispose returns; neither owns a wait handle
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationTokenSource _drain = new();
#pragma warning restore CA2213
}

/// <summary>Bounds and test seams of a RepoWatcher.</summary>
/// <param name="MaxBatch">The most paths one batch holds; more becomes a full run.</param>
/// <param name="Log">Where callback and rebuild failures are written; none = the trace.</param>
/// <param name="NowMs">The debounce clock in milliseconds; none = the system tick count.</param>
/// <param name="Delay">How the loop waits; none = Task.Delay.</param>
public sealed record WatcherOptions(
    int MaxBatch = 2000,
    Action<string>? Log = null,
    Func<long>? NowMs = null,
    Func<TimeSpan, CancellationToken, Task>? Delay = null)
{
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);
}