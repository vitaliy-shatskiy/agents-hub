namespace AgentsHub.Memory.BackFlow;

/// <summary>File events of one watched directory: the seam that lets the debounce be tested with fake events.</summary>
public interface IFileEvents : IDisposable
{
    /// <paramref name="changed"/> gets the full path of each changed file (both names of a rename); <paramref name="lost"/> the error when events were lost.
    void Start(Action<string> changed, Action<Exception> lost);
}

/// <summary>Coalesces file events per path (D32): due after <c>quiet</c> without events, at the latest <c>maxWait</c> after the first. Not thread-safe.</summary>
public sealed class ChangeDebouncer(TimeSpan quiet, TimeSpan maxWait)
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly Dictionary<string, (DateTimeOffset First, DateTimeOffset Last)> _pending = new(PathComparer);

    public int Count => _pending.Count;

    public DateTimeOffset? NextDue => _pending.Count == 0 ? null : _pending.Values.Min(Due);

    public void Add(string path, DateTimeOffset at)
    {
        _pending[path] = _pending.TryGetValue(path, out var p) ? (p.First, at > p.Last ? at : p.Last) : (at, at);
    }

    /// <summary>The due paths in ordinal order, removed from the pending set.</summary>
    public IReadOnlyList<string> TakeDue(DateTimeOffset now)
    {
        var due = _pending.Where(p => Due(p.Value) <= now).Select(p => p.Key).Order(StringComparer.Ordinal).ToList();
        foreach (var p in due)
            _pending.Remove(p);
        return due;
    }

    private DateTimeOffset Due((DateTimeOffset First, DateTimeOffset Last) p)
    {
        var (byQuiet, byMax) = (p.Last + quiet, p.First + maxWait);
        return byQuiet < byMax ? byQuiet : byMax;
    }
}

/// <summary>Watches the memory directories for <c>*.md</c> changes (D32), debounced, with a full rescan at start and periodically.</summary>
/// <remarks>One loop runs the callbacks one at a time; paths pending at dispose are dropped (the next start rescans).</remarks>
public sealed class MemoryWatcher : IAsyncDisposable
{
    /// <summary>A path is due at the latest this many quiet periods after its first event.</summary>
    public const int MaxWaitFactor = 5;

    public static readonly TimeSpan DefaultQuiet = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan DefaultRescan = TimeSpan.FromHours(1);
    private readonly ChangeDebouncer _debouncer;
    private readonly Lock _gate = new();
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task> _onChanged;
    private readonly Action<Exception>? _onError;
    private readonly Func<CancellationToken, Task> _onRescan;
    private readonly TimeSpan _rescanEvery;

    private readonly IReadOnlyList<IFileEvents> _sources;
    private readonly CancellationTokenSource _stop = new();
    private readonly TimeProvider _time;
    private Task? _loop;
    private bool _rescanRequested;
    private TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="onChanged">Gets the paths due together, each once.</param>
    /// <param name="events">The event source of a directory; null = a <see cref="FileSystemWatcher" />.</param>
    public MemoryWatcher(IReadOnlyList<string> directories,
        Func<IReadOnlyList<string>, CancellationToken, Task> onChanged, Func<CancellationToken, Task> onRescan,
        TimeProvider time, Action<Exception>? onError = null, Func<string, IFileEvents>? events = null,
        TimeSpan? quiet = null, TimeSpan? rescanEvery = null)
    {
        ArgumentNullException.ThrowIfNull(directories);
        ArgumentNullException.ThrowIfNull(onChanged);
        ArgumentNullException.ThrowIfNull(onRescan);
        ArgumentNullException.ThrowIfNull(time);
        _onChanged = onChanged;
        _onRescan = onRescan;
        _time = time;
        _onError = onError;
        _rescanEvery = rescanEvery ?? DefaultRescan;
        var q = quiet ?? DefaultQuiet;
        _debouncer = new ChangeDebouncer(q, q * MaxWaitFactor);
        var factory = events ?? (d => new FileSystemEvents(d));
        _sources = [.. directories.Select(factory)];
    }

    /// <summary>The last exception the error callback itself threw; null when it never did.</summary>
    public Exception? ReportFailure { get; private set; }

    public async ValueTask DisposeAsync()
    {
        foreach (var s in _sources)
            s.Dispose();
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
            await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }

    private void Lost(Exception ex)
    {
        lock (_gate)
        {
            _rescanRequested = true;
            _signal.TrySetResult();
        }

        Report(ex);
    }

    /// <summary>Starts the watchers and the loop; the loop's first act is the start's rescan.</summary>
    public void Start()
    {
        if (_loop is not null)
            throw new InvalidOperationException("the watcher is already started");
        foreach (var s in _sources)
            s.Start(Add, Lost);
        _loop = Task.Run(LoopAsync);
    }

    private void Add(string path)
    {
        if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            return;
        lock (_gate)
        {
            _debouncer.Add(path, _time.GetUtcNow());
            _signal.TrySetResult();
        }
    }

    private async Task LoopAsync()
    {
        var ct = _stop.Token;
        var nextRescan = _time.GetUtcNow();
        try
        {
            while (true)
            {
                Task signal;
                bool rescan;
                IReadOnlyList<string> due;
                DateTimeOffset wake;
                lock (_gate)
                {
                    // a fresh signal before the state is read: an event after this point wakes the wait below
                    if (_signal.Task.IsCompleted)
                        _signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    signal = _signal.Task;
                    var now = _time.GetUtcNow();
                    rescan = _rescanRequested || now >= nextRescan;
                    _rescanRequested = false;
                    due = rescan ? [] : _debouncer.TakeDue(now);
                    wake = _debouncer.NextDue is { } d && d < nextRescan ? d : nextRescan;
                }

                if (rescan)
                {
                    await RunAsync(() => _onRescan(ct)).ConfigureAwait(false);
                    nextRescan = _time.GetUtcNow() + _rescanEvery;
                    continue;
                }

                if (due.Count > 0)
                {
                    await RunAsync(() => _onChanged(due, ct)).ConfigureAwait(false);
                    continue;
                }

                var wait = wake - _time.GetUtcNow();
                if (wait <= TimeSpan.Zero)
                    continue;
                using var delay = CancellationTokenSource.CreateLinkedTokenSource(ct);
                await Task.WhenAny(signal, Task.Delay(wait, _time, delay.Token)).ConfigureAwait(false);
                await delay.CancelAsync().ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // disposed
        }
    }

    private async Task RunAsync(Func<Task> call)
    {
        try
        {
            await call().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // a failed callback goes to onError; the loop and the next events go on
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Report(ex);
        }
    }

    private void Report(Exception ex)
    {
        try
        {
            _onError?.Invoke(ex);
        }
#pragma warning disable CA1031 // a callback that throws must not kill the watcher's thread
        catch (Exception failed)
#pragma warning restore CA1031
        {
            ReportFailure = failed;
        }
    }

    private sealed class FileSystemEvents : IFileEvents
    {
        private readonly FileSystemWatcher _watcher;

        public FileSystemEvents(string directory)
        {
            _watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = 65536,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size |
                               NotifyFilters.DirectoryName
            };
        }

        public void Start(Action<string> changed, Action<Exception> lost)
        {
            _watcher.Changed += (_, e) => changed(e.FullPath);
            _watcher.Created += (_, e) => changed(e.FullPath);
            _watcher.Deleted += (_, e) => changed(e.FullPath);
            _watcher.Renamed += (_, e) =>
            {
                changed(e.OldFullPath);
                changed(e.FullPath);
            };
            _watcher.Error += (_, e) => lost(e.GetException());
            _watcher.EnableRaisingEvents = true;
        }

        public void Dispose()
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
        }
    }
}