using AgentsHub.Storage;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Core;

/// <summary>Config <c>Hub:BackupDir</c> (none: backups off) and <c>Hub:BackupEveryHours</c>.</summary>
public sealed record BackupOptions(string? Dir, TimeSpan Every)
{
    /// <summary><c>Hub:BackupEveryHours</c> when unset or not positive.</summary>
    public const double DefaultEveryHours = 24;
}

/// <summary>
///     The newest copy (verified or not), the number of verified copies, and what the last attempt of this process
///     found.
/// </summary>
public sealed record BackupStatus(BackupCopy? Last, int Copies, IReadOnlyList<string> Problems);

/// <summary>
///     Keeps a verified copy of the database no older than the interval; a failed or unverified copy is logged and tried
///     again at the next tick, and never stops the hub.
/// </summary>
public sealed partial class BackupService : IHostedLifecycleService, IDisposable
{
    internal static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MaxTick = TimeSpan.FromHours(1);
    private readonly Func<CancellationToken, Task<BackupResult>> _create;
    private readonly ILogger<BackupService> _log;
    private readonly SemaphoreSlim _one = new(1, 1);

    private readonly BackupOptions _options;
    private readonly CancellationTokenSource _stopping = new();
    private readonly TimeProvider _time;
    private int _checks;
    private volatile string? _failure;
    private volatile BackupResult? _last;
    private Task _loop = Task.CompletedTask;

    /// <param name="features">
    ///     The modules this hub runs: a copy is checked for every table of their EF models and for the log of every
    ///     logged one (<see cref="HubModules.BackupTables" />).
    /// </param>
    public BackupService(BackupOptions options, HubDbOptions db, TimeProvider time, ILogger<BackupService> log,
        HubFeatures? features = null)
        : this(options, time, log, Create(options, db, time, features ?? HubFeatures.None))
    {
    }

    /// <param name="create">Makes one copy in <see cref="BackupOptions.Dir" />; replaced in tests of the schedule.</param>
    internal BackupService(BackupOptions options, TimeProvider time, ILogger<BackupService> log,
        Func<CancellationToken, Task<BackupResult>> create)
    {
        _options = options;
        _time = time;
        _log = log;
        _create = create;
    }

    public bool Enabled => _options.Dir is not null;

    /// <summary>Checks finished since the start (a check is one look at the directory, with or without a copy made).</summary>
    internal int Checks => Volatile.Read(ref _checks);

    public void Dispose()
    {
        _stopping.Dispose();
        _one.Dispose();
    }

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        if (Enabled)
            _loop = LoopAsync(_stopping.Token);
        else
            LogOff(_log);
        return Task.CompletedTask;
    }

    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
    }

    public Task StartingAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    internal static Func<CancellationToken, Task<BackupResult>> Create(BackupOptions options, HubDbOptions db,
        TimeProvider time, HubFeatures features)
    {
        // models only: no connection is opened
        var tables = new Lazy<BackupTables>(() => HubModules.BackupTables(features));
        return ct => HubBackup.CreateAsync(db, options.Dir!, tables.Value.Logged, tables.Value.Required,
            tables.Value.Mapped, time, ct);
    }

    /// <summary>Makes one copy now; runs are serialised.</summary>
    /// <exception cref="InvalidOperationException">Backups are off.</exception>
    public async Task<BackupResult> RunAsync(CancellationToken ct)
    {
        if (_options.Dir is not { } dir)
            throw new InvalidOperationException("backups are off: Hub:BackupDir is not set");
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var result = await _create(ct).ConfigureAwait(false);
            _last = result;
            _failure = null;
            if (result.Verified)
                LogCopied(_log, result.Path, result.Bytes, (long)result.Took.TotalMilliseconds);
            else
                LogNotVerified(_log, result.Path, result.Problems.Count, string.Join("; ", result.Problems));
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _failure = $"the last backup attempt failed: {ex.GetType().Name}";
            LogFailed(_log, ex, dir);
            throw;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    ///     <see cref="RunAsync" /> for a caller that reports through <see cref="Status" />: a failure is already logged
    ///     and recorded.
    /// </summary>
    public async Task<bool> TryRunAsync(CancellationToken ct)
    {
        try
        {
            return (await RunAsync(ct).ConfigureAwait(false)).Verified;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            // logged and recorded by RunAsync; the next tick tries again
            return false;
        }
    }

    public BackupStatus Status()
    {
        var copies = _options.Dir is { } dir ? HubBackup.List(dir) : [];
        var last = copies.Count > 0 ? copies[0] : null;
        var problems = _failure is { } failure ? [failure]
            : _last is { } run && run.Path == last?.Path ? run.Problems
            : [];
        return new BackupStatus(last, copies.Count(c => c.Verified), problems);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(StartDelay, _time, ct).ConfigureAwait(false);
            await CheckAsync(ct).ConfigureAwait(false);
            using var timer = new PeriodicTimer(_options.Every < MaxTick ? _options.Every : MaxTick, _time);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                await CheckAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        try
        {
            var newest = HubBackup.List(_options.Dir!).FirstOrDefault(c => c.Verified);
            if (newest is null || _time.GetUtcNow() - newest.At >= _options.Every)
                await TryRunAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFailed(_log, ex, _options.Dir!);
        }
        finally
        {
            Interlocked.Increment(ref _checks);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "backups are off: Hub:BackupDir is not set, the database has no copy")]
    static partial void LogOff(ILogger log);

    [LoggerMessage(Level = LogLevel.Information, Message = "backup verified: {Path}, {Bytes} bytes, {Milliseconds} ms")]
    static partial void LogCopied(ILogger log, string path, long bytes, long milliseconds);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "backup NOT verified, kept as {Path}: {Count} problems: {Problems}; the next tick tries again")]
    static partial void LogNotVerified(ILogger log, string path, int count, string problems);

    [LoggerMessage(Level = LogLevel.Error, Message = "backup into {Dir} failed; the next tick tries again")]
    static partial void LogFailed(ILogger log, Exception ex, string dir);
}