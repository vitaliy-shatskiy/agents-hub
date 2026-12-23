using AgentsHub.Atlas;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Ubt;

namespace AgentsHub.Core;

/// <summary>
///     Where the Atlas's sources come from (D84-D86), from the machine config:
///     <list type="bullet">
///         <item><c>Atlas:LandscapeConfig</c> - full path of the landscape configuration; unset = no sources;</item>
///         <item><c>Atlas:RolesFile</c> - the roles file (unset: the default beside the configuration);</item>
///         <item><c>Atlas:HarnessOrg</c> - the harness organisation by name (required with the configuration);</item>
///         <item><c>Atlas:Home</c> - what <c>~</c> stands for (unset: the hub account's profile).</item>
///     </list>
///     Nothing here stops the hub's start: sources are built on the Indexer's first use, and a problem is logged and
///     leaves none.
/// </summary>
public sealed record AtlasConfig(string? LandscapeFile, string? RolesFile, string? HarnessOrg, string? Home)
{
    public static AtlasConfig None { get; } = new(null, null, null, null);

    public static AtlasConfig From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var atlas = configuration.GetSection("Atlas");
        return new AtlasConfig(Value(atlas["LandscapeConfig"]), Value(atlas["RolesFile"]),
            atlas["HarnessOrg"] is { Length: > 0 } org ? org : null,
            Value(atlas["Home"]));
    }

    private static string? Value(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : Environment.ExpandEnvironmentVariables(value);
    }

    /// <summary>The sources, or null when none are configured or they cannot be built (logged).</summary>
    internal async Task<AtlasSources?> SourcesAsync(IndexRoots roots, IUbtService ubt, ILogger log,
        CancellationToken ct)
    {
        if (LandscapeFile is null)
            return null;
        try
        {
            if (HarnessOrg is null)
                throw new FormatException("Atlas:HarnessOrg is required with Atlas:LandscapeConfig");
            // built on the first read, from a job or a watcher batch: the database is migrated by then
            var orgs = await ubt.OrgsAsync(ct).ConfigureAwait(false);
            var harnessOrg = orgs.FirstOrDefault(o => string.Equals(o.Name, HarnessOrg, StringComparison.Ordinal))?.Id
                             ?? throw new FormatException(
                                 $"Atlas:HarnessOrg {HarnessOrg} is not an organisation of the hub");
            var home = Home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var map = LandscapeConfig.Read(LandscapeFile, RolesFile, home, Environment.GetEnvironmentVariable);
            var resolved = await roots.ResolveAsync(ct).ConfigureAwait(false);
            var repos = resolved.Roots.Where(r => roots.Repos.Contains(r.Path, PathKeys.Comparer))
                .Select(r => r with { Exclude = null }).ToList();
            repos.AddRange(map.Repos.Where(Directory.Exists)
                .Where(p => !repos.Any(r => PathKeys.Comparer.Equals(r.Path, p)))
                .Select(p => new IndexRoot(p, harnessOrg)));
            // no session summaries on the hub's own path: its Indexer has no per-section work-term rule; they come only through the
            // owner's push, which the hub classifies
            return new AtlasSources(new AtlasOptions(map.Harness, map.Project with { SessionSources = null },
                harnessOrg, repos, map.Problems));
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException
                                       or ArgumentException)
        {
            AtlasConfigLog.NoSources(log, LandscapeFile, ex);
            return null;
        }
    }
}