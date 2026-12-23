using System.Globalization;
using AgentsHub.Atlas;
using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Scheduling;
using AgentsHub.Ubt;

namespace AgentsHub.Core;

/// <summary>
///     The <c>atlas-refresh</c> runner. The indexer and sources are taken when a run starts, never at hub start; without
///     them the run succeeds as <c>skipped</c>.
/// </summary>
internal sealed partial class AtlasRefreshRunner(IServiceProvider services, ILogger<AtlasRefreshRunner> log)
    : IJobRunner
{
    public string Kind => "atlas-refresh";

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var graph = services.GetService<IGraphService>();
        var commits = await CommitsAsync(ct).ConfigureAwait(false);
        if (services.GetService<IIndexer>() is not { } indexer ||
            services.GetService<AtlasSourcesProvider>() is not { } provider ||
            await provider.GetAsync(ct).ConfigureAwait(false) is not { } sources)
        {
            const string Reason =
                "skipped: no indexer on this hub (the Indexer and the Atlas sources are not registered); the atlas answers from the graph as it is";
            var reason = services.GetService<AtlasPushLog>()?.Last is { } last
                ? string.Create(CultureInfo.InvariantCulture,
                      $"skipped: pushed by the owner at {last.At:yyyy-MM-dd HH:mm} UTC ({last.Slots} slots, ")
                  + string.Create(CultureInfo.InvariantCulture,
                      $"+{last.Added}/-{last.Removed} edges, {last.Dropped} dropped); this hub reads no Atlas sources itself")
                : Reason + "; the owner fills it with aghub atlas push --config <file> --write (no push since the hub started)";
            LogSkipped(log, reason);
            // the commit overlay is the hub's own on every hub: written here too, with a generation when it changed a row
            return commits is null || graph is null
                ? new JobOutcome(true, reason)
                : await AtlasRefreshJob
                    .CommitsOnlyAsync(commits, graph, services.GetService<AtlasGenerations>(), reason, ct,
                        services.GetService<AtlasSourceChecks>())
                    .ConfigureAwait(false);
        }

        return await new AtlasRefreshJob(indexer, sources, services.GetService<AtlasGenerations>(), commits, graph)
            .RunAsync(argsJson, ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     The commit overlay (D183): the configured repositories, read by the hub's own git. Null without the graph or
    ///     memory configuration.
    /// </summary>
    private async Task<CommitCounts?> CommitsAsync(CancellationToken ct)
    {
        if (services.GetService<IGraphService>() is null || services.GetService<MemoryConfig>() is not { } config ||
            services.GetService<IUbtService>() is not { } ubt)
            return null;
        var orgs = await ubt.OrgsAsync(ct).ConfigureAwait(false);
        var seen = new HashSet<string>(PathKeys.Comparer);
        var repos = new List<IndexRoot>();
        var notes = new List<string>();
        var leftOut = 0;
        foreach (var root in config.Roots.Where(r => r.RepoPath is not null && seen.Add(r.RepoPath)))
            if (orgs.FirstOrDefault(o => string.Equals(o.Name, root.Org, StringComparison.Ordinal)) is { } org)
            {
                repos.Add(new IndexRoot(root.RepoPath!, org.Id));
            }
            else
            {
                leftOut++;
                notes.Add(
                    $"commit overlay: {root.RepoPath}: organisation {root.Org} is not in the hub; the repository is left out");
            }

        return new CommitCounts(services.GetService<ICommitHistory>(), repos, services.GetService<TimeProvider>(),
            notes, leftOut);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "atlas-refresh {Reason}")]
    static partial void LogSkipped(ILogger logger, string reason);
}
