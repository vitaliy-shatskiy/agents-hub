using AgentsHub.Atlas;
using HotChocolate;
using HotChocolate.Resolvers;

namespace AgentsHub.Core.Graphql;

/// <summary>The Atlas home (D180): the eight cards, the newest generation the scope sees, when it was read.</summary>
[GraphQLName("AtlasHome")]
public sealed record SiteAtlasHome(
    IReadOnlyList<SiteAtlasCard> Views,
    SiteAtlasGeneration? Generation,
    DateTimeOffset ReadAt)
{
    /// <summary>The scope the home was read in: its scenarios are read in the same one.</summary>
    internal AtlasScope? Scope { get; init; }

    /// <summary>The Dynamic view's scenarios in the home's scope, by key, at most 200; read only when asked.</summary>
    public Task<IReadOnlyList<SiteAtlasScenario>> GetScenariosAsync(IResolverContext context, CancellationToken ct,
        int? first = AtlasQueries.MaxScenarios)
    {
        return AtlasQueries.ScenariosAsync(context,
            Scope ?? throw new InvalidOperationException("a home read without its scope"), first, ct);
    }
}
