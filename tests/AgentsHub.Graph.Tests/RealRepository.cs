using System.Collections.Concurrent;
using System.Text.Json;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     This repository's catalog, read once per option set (a read costs seconds); each caller gets its own
///     <see cref="ProjectSetup" />, so run notes never leak between tests.
/// </summary>
internal static class RealRepository
{
    private static readonly ConcurrentDictionary<string, Lazy<ProjectCatalog>> Catalogs = new(StringComparer.Ordinal);

    public static string Root { get; } = TextRefScan.NormalizePath(RepoRoot.Find())!;

    /// <summary>Keyed by the whole content of <paramref name="options" />.</summary>
    public static ProjectSetup Setup(ProjectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var catalog = Catalogs.GetOrAdd(JsonSerializer.Serialize(options), _ => new Lazy<ProjectCatalog>(() =>
        {
            using var
                casing = PathKeys
                    .CacheDiskCasing(); // as the Indexer reads it: each directory's disk casing listed once
            return ProjectCatalog.Read(options);
        }));
        return new ProjectSetup(options, catalog.Value);
    }
}
