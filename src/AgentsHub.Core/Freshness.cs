using System.Data.Common;
using AgentsHub.Atlas;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Memory;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Freshness;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using AgentsHub.Ubt;

namespace AgentsHub.Core;

/// <summary>
///     Freshness and file watchers (D95), with <c>Memory:Enabled</c>:
///     <list type="bullet">
///         <item>one <see cref="Indexer" /> per hub, so a run marks the facts citing a changed or gone source stale;</item>
///         <item>with <c>Scheduling:Enabled</c>, the hourly <c>index</c> job over <see cref="IndexRoots" />;</item>
///         <item><see cref="FreshnessWatchers" />: repository and memory watchers.</item>
///     </list>
/// </summary>
public static class FreshnessRegistrations
{
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);

    /// <remarks>
    ///     The Indexer, and the <see cref="AtlasSources" /> it is built with, are built on first use (a job's run, a watcher's
    ///     batch), never at the host's start: reading the organisations needs the migrated database. Both resolve at
    ///     any time without a wait (<see cref="IndexerProxy" />, <see cref="AtlasSourcesProvider" />): the read happens on
    ///     the first awaited run.
    /// </remarks>
    /// <param name="watch">
    ///     False registers no <see cref="FreshnessWatchers" /> (a swap-private start writes nothing of its
    ///     own).
    /// </param>
    public static IServiceCollection AddHubFreshness(this IServiceCollection services, MemoryConfig config,
        HubFeatures features, AtlasConfig? atlas = null,
        bool watch = true)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(features);
        if (!features.Memory)
            return services;
        services.AddSingleton<IFingerprinter>(s => new FileFingerprinter(s.GetRequiredService<GitCommitProbe>()));
        services.AddSingleton<IFingerprinter>(s => new CardFingerprinter(s.GetRequiredService<HubReader>()));
        services.AddSingleton<IFingerprintObserver>(s => new FreshnessService(s.GetRequiredService<IMemoryService>()));
        services.AddSingleton(s => new IndexRoots(config, s.GetRequiredService<IUbtService>()));
        // the Atlas's sources, when the machine config names the landscape's configuration; null otherwise
        services.AddSingleton(s => new AtlasSourcesProvider(ct => (atlas ?? AtlasConfig.None).SourcesAsync(
            s.GetRequiredService<IndexRoots>(), s.GetRequiredService<IUbtService>(),
            s.GetRequiredService<ILogger<AtlasConfig>>(), ct)));
        services.AddSingleton<IIndexer>(s => new IndexerProxy(s.GetRequiredService<AtlasSourcesProvider>(),
            sources => new Indexer(s.GetRequiredService<IGraphService>(), s.GetRequiredService<IUbtService>(),
                [.. s.GetServices<IGraphParser>(), .. sources?.Parsers ?? []], s.GetServices<IFingerprinter>(),
                s.GetServices<IFingerprintObserver>(),
                [.. s.GetServices<IParserSnapshot>(), .. sources?.Snapshots ?? []],
                // files pushed by the owner that the hub's account does not see are never dropped as gone by a full run
                new IndexerOptions(KeptOrigins: AtlasIngest.Origins), s.GetRequiredService<TimeProvider>())));
        if (features.Scheduling)
            services.AddSingleton<IJobRunner>(s =>
                new IndexRunner(s.GetRequiredService<IIndexer>, s.GetRequiredService<IndexRoots>()));
        if (!watch)
            return services;
        services.AddSingleton(s => new FreshnessWatchers(config, s.GetRequiredService<IndexRoots>(),
            s.GetRequiredService<IIndexer>,
            s.GetRequiredService<IBackFlow>(), features.Scheduling, s.GetRequiredService<TimeProvider>(),
            s.GetRequiredService<ILogger<FreshnessWatchers>>()));
        services.AddHostedService(s => s.GetRequiredService<FreshnessWatchers>());
        return services;
    }
}

/// <summary>
///     The trees the Indexer walks: every memory root and configured repository, each with its root's organisation; equal
///     paths once, a tree inside another left out of the outer one. A missing tree or unknown organisation is named
///     (<see cref="Resolved.Missing" />), never a failure.
/// </summary>
internal sealed class IndexRoots(MemoryConfig config, IUbtService ubt)
{
    public IReadOnlyList<string> Repos { get; } =
        [.. config.Roots.Select(r => r.RepoPath).OfType<string>().Distinct(PathKeys.Comparer)];

    public async Task<Resolved> ResolveAsync(CancellationToken ct)
    {
        var orgs = await ubt.OrgsAsync(ct).ConfigureAwait(false);
        var roots = new List<IndexRoot>();
        var missing = new List<string>();
        var seen = new HashSet<string>(PathKeys.Comparer);
        var trees = config.Roots.Select(r => (r.Path, r.Org))
            .Concat(config.Roots.Where(r => r.RepoPath is not null).Select(r => (Path: r.RepoPath!, r.Org)));
        foreach (var (path, org) in trees)
        {
            if (!seen.Add(Key(path)))
                continue;
            if (orgs.FirstOrDefault(o => string.Equals(o.Name, org, StringComparison.Ordinal)) is not { } o)
                missing.Add($"{path} (organisation {org} is not in the hub)");
            else if (!Directory.Exists(path))
                missing.Add(path);
            else
                roots.Add(new IndexRoot(path, o.Id));
        }

        return new Resolved(Nest(roots), missing);
    }

    private static List<IndexRoot> Nest(List<IndexRoot> roots)
    {
        return
        [
            .. roots.Select(r =>
            {
                var inner = roots.Where(o => o != r && Under(o.Path, r.Path))
                    .Select(o => Path.GetRelativePath(r.Path, o.Path).Replace('\\', '/')).ToList();
                return inner.Count == 0 ? r : r with { Exclude = [.. r.Exclude ?? [], .. inner] };
            })
        ];
    }

    private static string Key(string path)
    {
        return PathKeys.Canonical(path) ?? path;
    }

    private static bool Under(string path, string directory)
    {
        var (p, d) = (Key(path), Key(directory).TrimEnd('/'));
        return p.Length > d.Length && p.StartsWith(d + "/", PathKeys.Comparison);
    }

    public sealed record Resolved(IReadOnlyList<IndexRoot> Roots, IReadOnlyList<string> Missing);
}

/// <summary>The <c>index</c> job over the roots there are now; a missing tree is named in the outcome.</summary>
internal sealed class IndexRunner(Func<IIndexer> indexer, IndexRoots roots) : IJobRunner
{
    public string Kind => "index";

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var resolved = await roots.ResolveAsync(ct).ConfigureAwait(false);
        var outcome = await new IndexJob(indexer(), () => resolved.Roots).RunAsync(argsJson, ct).ConfigureAwait(false);
        return resolved.Missing.Count == 0
            ? outcome
            : outcome with
            {
                Detail = $"{outcome.Detail}; not walked (not there now): {string.Join(", ", resolved.Missing)}"
            };
    }
}

/// <summary>
///     The hub's file watchers (D32, D95), started with the host and never failing its start:
///     <list type="bullet">
///         <item>a <see cref="RepoWatcher" /> per existing repository: each debounced batch is an Indexer batch; an
///         overflow or lost events ask for one coalesced full run;</item>
///         <item>one <see cref="MemoryWatcher" />: each changed card goes to the back-flow
///         (<see cref="IBackFlow.FileChangedAsync" />), then to an Indexer batch.</item>
///     </list>
///     A root that cannot be watched is logged and left to the jobs' catch-up.
/// </summary>
internal sealed partial class FreshnessWatchers(
    MemoryConfig config,
    IndexRoots roots,
    Func<IIndexer> indexer,
    IBackFlow backFlow,
    bool scheduled,
    TimeProvider time,
    ILogger<FreshnessWatchers> log) : IHostedService, IAsyncDisposable
{
    /// <summary>Daily rescan while the <c>memory-rescan</c> job runs, in case that job is disabled. A timer wait is capped below 50 days.</summary>
    private static readonly TimeSpan ScheduledRescanEvery = TimeSpan.FromHours(24);

    private readonly Lock _gate = new();

    private readonly List<RepoWatcher> _repos = [];
    private readonly CancellationTokenSource _stop = new();
    private Task _full = Task.CompletedTask;
    private bool _fullAgain;
    private bool _fullRunning;

    private int _batchWaits;
    private int _fullRuns;
    private MemoryWatcher? _memory;

    public IReadOnlyList<string> Watched { get; private set; } = [];

    public int FullRuns => Volatile.Read(ref _fullRuns);

    /// <summary>How many stops came to the wait for the repository batches they cancelled.</summary>
    internal int BatchWaits => Volatile.Read(ref _batchWaits);

    public async ValueTask DisposeAsync()
    {
        await StopCoreAsync(false, CancellationToken.None).ConfigureAwait(false);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var watched = new List<string>();
        foreach (var repo in roots.Repos)
        {
            var listing = Listing(repo);
            // by design the hub's account reads no repository: a refusal is expected, not a fault
            if (listing == Listable.Refused)
            {
                LogNoRepositoryRead(log, repo);
                continue;
            }

            if (listing == Listable.Missing)
            {
                LogNotWatched(log, repo, "not there");
                continue;
            }

            try
            {
                _repos.Add(new RepoWatcher(repo, FreshnessRegistrations.Quiet, BatchAsync,
                    ex => LogFailed(log, repo, ex), RequestFullRun,
                    new WatcherOptions(Log: m => LogWatcher(log, m))));
                watched.Add(repo);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException
                                           or PlatformNotSupportedException)
            {
                LogNotWatched(log, repo, ex.Message);
            }
        }

        var all = config.Roots.Select(r => r.Path).Distinct(PathKeys.Comparer).ToList();
        var dirs = all.Where(Directory.Exists).ToList();
        foreach (var gone in all.Except(dirs, PathKeys.Comparer))
            LogNotWatched(log, gone, "not there");
        if (dirs.Count > 0)
            try
            {
                var memory = new MemoryWatcher(dirs, MemoryChangedAsync,
                    ct => backFlow.RescanAsync(ChangeContext.Hub, ct), time,
                    ex => LogFailed(log, "memory", ex), quiet: FreshnessRegistrations.Quiet,
                    rescanEvery: scheduled ? ScheduledRescanEvery : MemoryWatcher.DefaultRescan);
                memory.Start();
                _memory = memory;
                watched.AddRange(dirs);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException
                                           or PlatformNotSupportedException)
            {
                LogNotWatched(log, "memory roots", ex.Message);
            }

        Watched = watched;
        return Task.CompletedTask;
    }

    /// <summary>The host's stop deadline ends the wait for repository batches: a batch that reads no token never holds the stop.</summary>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        return StopCoreAsync(true, cancellationToken);
    }

    /// <summary>Tells an access refusal from a missing path: <see cref="Directory.Exists" /> answers false for both.</summary>
    private static Listable Listing(string dir)
    {
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(dir).GetEnumerator();
            _ = entries.MoveNext();
            return Listable.Yes;
        }
        catch (UnauthorizedAccessException)
        {
            return Listable.Refused;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            return Listable.Missing;
        }
    }

    private async Task BatchAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        var resolved = await roots.ResolveAsync(ct).ConfigureAwait(false);
        var run = await indexer().IndexAsync(new IndexRequest(resolved.Roots, paths), ChangeContext.Hub, ct)
            .ConfigureAwait(false);
        if (run.Errors.Count > 0)
            LogRunErrors(log, run.Errors.Count, run.Errors[0]);
    }

    private async Task MemoryChangedAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        foreach (var path in paths)
            try
            {
                await backFlow.FileChangedAsync(path, ChangeContext.Hub, ct).ConfigureAwait(false);
            }
            catch (RefusedException ex)
            {
                // a path the back-flow does not take is logged; the other paths go on
                LogFailed(log, path, ex);
            }

        await BatchAsync(paths, ct).ConfigureAwait(false);
    }

    /// <summary>Asks for a full Indexer run: one starts unless one runs, which then runs once more.</summary>
    private void RequestFullRun()
    {
        lock (_gate)
        {
            if (_stop.IsCancellationRequested)
                return;
            if (_fullRunning)
            {
                _fullAgain = true;
                return;
            }

            _fullRunning = true;
            _full = Task.Run(FullRunsAsync);
        }
    }

    private async Task FullRunsAsync()
    {
        var ct = _stop.Token;
        var cleared = false;
        try
        {
            do
            {
                lock (_gate)
                {
                    _fullAgain = false;
                }

                await FullRunAsync(ct).ConfigureAwait(false);
                Interlocked.Increment(ref _fullRuns);
            } while (!(cleared = Done(ct)));
        }
        finally
        {
            if (!cleared)
                lock (_gate)
                {
                    _fullRunning = false;
                }
        }
    }

    /// <summary>True, and no run is marked running any more, unless another run was asked for meanwhile.</summary>
    private bool Done(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_fullAgain && !ct.IsCancellationRequested)
                return false;
            _fullRunning = false;
            return true;
        }
    }

    private async Task FullRunAsync(CancellationToken ct)
    {
        try
        {
            var resolved = await roots.ResolveAsync(ct).ConfigureAwait(false);
            var run = await indexer().IndexAsync(new IndexRequest(resolved.Roots), ChangeContext.Hub, ct)
                .ConfigureAwait(false);
            if (run.Errors.Count > 0)
                LogRunErrors(log, run.Errors.Count, run.Errors[0]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or DbException)
        {
            // the hourly index job runs the catch-up again
            LogFailed(log, "full index run", ex);
        }
    }

    private async Task StopCoreAsync(bool bounded, CancellationToken deadline)
    {
        if (_stop.IsCancellationRequested)
            return;
        await _stop.CancelAsync().ConfigureAwait(false);
        // every watcher's batch is cancelled now and awaited below: the host closes the database after stop returns, and a batch
        // still reading it would hold the file
        List<Task> batches = [.. _repos.Select(r => r.StopAsync())];
        _repos.Clear();
        if (_memory is not null)
            await _memory.DisposeAsync().ConfigureAwait(false);
        _memory = null;
        Task full;
        lock (_gate)
        {
            full = _full;
        }

        await Task.WhenAny(full).ConfigureAwait(false); // a cancelled run ends here; its exception is the shutdown's
        var ended = Task.WhenAll(batches);
        Interlocked.Increment(ref _batchWaits);
        if (bounded)
            await Task.WhenAny(ended, Task.Delay(Timeout.Infinite, deadline)).ConfigureAwait(false);
        if (ended.IsCompleted || !bounded)
            await ended.ConfigureAwait(false);
        else
            LogLeftRunning(log);
        _stop.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "a repository watcher's batch still ran when the stop's deadline came; it is left to end on its own")]
    static partial void LogLeftRunning(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information,
        Message =
            "not watched: {Root}: the hub's account has no read on repositories (operations.md: the hub reads no repository); the index and memory-rescan jobs catch up")]
    static partial void LogNoRepositoryRead(ILogger logger, string root);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "not watched: {Root}: {Reason}; the index and memory-rescan jobs catch up")]
    static partial void LogNotWatched(ILogger logger, string root, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "watcher of {Root} failed")]
    static partial void LogFailed(ILogger logger, string root, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "watcher: {Message}")]
    static partial void LogWatcher(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "index run from a watcher: {Count} errors, the first: {First}")]
    static partial void LogRunErrors(ILogger logger, int count, string first);

    private enum Listable
    {
        Yes,
        Missing,
        Refused
    }
}