using AgentsHub.Atlas;
using AgentsHub.Core.Graphql;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Memory;
using AgentsHub.Memory.Import;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using AgentsHub.Ubt;

namespace AgentsHub.Core;

/// <summary>The Atlas in the core (D86): the <c>Atlas</c> rpc behind <c>Graph:Enabled</c>, the refresh runner behind <c>Scheduling:Enabled</c>.</summary>
public static class AtlasRegistrations
{
    public static IServiceCollection AddHubAtlas(this IServiceCollection services, HubFeatures features)
    {
        ArgumentNullException.ThrowIfNull(features);
        if (features.Graph)
        {
            // one row per push or refresh run that wrote the Atlas; migrated with the graph
            services.AddSingleton(s => new AtlasGenerations(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(),
                s.GetRequiredService<TimeProvider>(), s.GetService<ILogger<AtlasGenerations>>()));
            // the source checks of a hub the owner pushes to
            services.AddSingleton(s => new AtlasSourceChecks(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(), s.GetRequiredService<AtlasGenerations>()));
            services.AddSingleton<IAtlasService>(s => new AtlasService(s.GetRequiredService<IGraphService>(),
                s.GetRequiredService<IUbtService>(),
                s.GetRequiredService<AtlasGenerations>(), ViewOptions(s, features)));
            services.AddSingleton<AtlasPushLog>();
            services.AddSingleton(s => new AtlasPushService(s.GetRequiredService<IGraphService>(),
                s.GetRequiredService<IUbtService>(),
                s.GetRequiredService<MemoryConfig>(), s.GetRequiredService<AtlasPushLog>(),
                s.GetRequiredService<TimeProvider>(),
                s.GetService<AtlasConfig>()?.LandscapeFile is not null, s.GetRequiredService<AtlasGenerations>(),
                // without the work-term rule a push writes no session summary
                s.GetService<IWorkTermMatcher>(), ct => CardSourcesAsync(s, ct)));
        }

        if (features.Scheduling)
        {
            services.AddSingleton<IJobRunner>(s =>
                new AtlasRefreshRunner(s, s.GetRequiredService<ILogger<AtlasRefreshRunner>>()));
            // one requested run at a time, through the scheduler's run-now path
            services.AddSingleton(s => new AtlasRefreshRequests(s.GetRequiredService<IHubJobs>(),
                s.GetRequiredService<TimeProvider>(),
                s.GetService<ILogger<AtlasRefreshRequests>>(),
                s.GetService<AtlasGenerations>() is { } generations ? generations.LastRefreshIdAsync : null,
                s.GetService<IHostApplicationLifetime>()?.ApplicationStopping ?? default));
        }

        return services;
    }

    /// <summary>Every memory card's path as the site's scopes key it, seen or hidden; null with memory off.</summary>
    internal static async Task<Func<string, bool>?> CardSourcesAsync(IServiceProvider services, CancellationToken ct)
    {
        if (!SiteScopes.Applies(services.GetService<IMemoryService>(), services.GetService<HubFeatures>()))
            return null;
        var site = await SiteScopes.LoadAsync(FactScope.Of(OrgScope.ForProject(null)), services, null, ct)
            .ConfigureAwait(false);
        var cards = site.SeenCards.Concat(site.HiddenSources).ToHashSet(PathKeys.Comparer);
        return cards.Contains;
    }

    /// <summary>
    ///     What the Atlas's view reads take from the hub: disabled modules with their config keys (D177), the clock, and the
    ///     last successful refresh - only on a hub that reads the Atlas itself and for a scope holding one of the
    ///     organisations the refresh reads.
    /// </summary>
    public static AtlasViewOptions ViewOptions(IServiceProvider services, HubFeatures features)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(features);
        var off = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!features.Memory)
            off["Memory"] = "Memory:Enabled";
        if (!features.Search)
            off["Search"] = "Search:Enabled";
        if (!features.Scheduling)
            off["Scheduling"] = "Scheduling:Enabled";
        return new AtlasViewOptions(off, LastRefreshReadAsync, services.GetService<TimeProvider>());

        async Task<DateTimeOffset?> LastRefreshReadAsync(IReadOnlyCollection<long> orgs, CancellationToken ct)
        {
            if (services.GetService<IHubJobs>() is not { } jobs || services.GetService<IIndexer>() is null ||
                services.GetService<AtlasSourcesProvider>() is not { } provider ||
                await provider.GetAsync(ct).ConfigureAwait(false) is not { } sources)
                return null;
            var read = sources.Roots.Select(r => r.OrgId).Concat(sources.Files?.Roots.Select(r => r.OrgId) ?? [])
                .Append(sources.Options.HarnessOrgId);
            if (!read.Any(orgs.Contains))
                return null;
            return (await jobs.ListAsync(ct).ConfigureAwait(false))
                .Where(j => string.Equals(j.Kind, "atlas-refresh", StringComparison.Ordinal) && string.Equals(j.LastOutcome, "ok", StringComparison.Ordinal) &&
                            j.LastRunAt is not null)
                .Select(j => j.LastRunAt).Max();
        }
    }
}
