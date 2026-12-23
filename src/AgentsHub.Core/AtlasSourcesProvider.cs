using AgentsHub.Atlas;
using AgentsHub.Storage;

namespace AgentsHub.Core;

/// <summary>
///     The hub's <see cref="AtlasSources" />, built on the first read (never at host start: it needs the migrated
///     database) and kept. A build that throws is not kept (<see cref="SharedBuild{T}" />).
/// </summary>
public sealed class AtlasSourcesProvider(Func<CancellationToken, Task<AtlasSources?>> build)
{
    private readonly SharedBuild<AtlasSources?> _sources = new(build);

    /// <summary>The sources, or null when this hub reads none. <paramref name="ct" /> ends this caller's wait only.</summary>
    public Task<AtlasSources?> GetAsync(CancellationToken ct)
    {
        return _sources.GetAsync(ct);
    }
}
