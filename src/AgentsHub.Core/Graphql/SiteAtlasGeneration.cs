using System.Globalization;
using System.Text;
using AgentsHub.Atlas;
using HotChocolate;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A generation with the counts of the scope's organisations only. Its id carries its type
///     ("AtlasGeneration:&lt;id&gt;",
///     base64), so Relay's store never merges it with another type's record. <c>counted</c> false: the run touched the
///     scope's
///     organisations without counting for them (a refresh over several) - its zeros are no numbers. <c>views</c>: the views
///     the run's origins feed, what an Atlas Activity row names (empty on a run recorded before). <c>countedOrgIds</c>:
///     the scope's organisations it counted for, whose source checks a push's row says.
/// </summary>
[GraphQLName("AtlasGeneration")]
public sealed record SiteAtlasGeneration(
    [property: GraphQLType(typeof(NonNullType<IdType>))]
    string Id,
    DateTimeOffset StartedAt,
    DateTimeOffset At,
    string By,
    int Slots,
    int Added,
    int Removed,
    int Dropped,
    int AttrsChanged,
    int Problems,
    int Notes,
    bool Counted,
    IReadOnlyList<AtlasViewId> Views,
    IReadOnlyList<long> CountedOrgIds)
{
    internal static SiteAtlasGeneration Of(AtlasGenerationView g)
    {
        return new SiteAtlasGeneration(TypedId("AtlasGeneration", g.Id), g.StartedAt, g.At, g.By, g.Slots, g.Added,
            g.Removed, g.Dropped,
            g.AttrsChanged, g.Problems, g.Notes, g.Counted, [.. g.Views.Select(AtlasQueries.Id)], g.CountedOrgIds);
    }

    /// <summary>"&lt;type&gt;:&lt;id&gt;", base64: an id that cannot collide with another type's.</summary>
    internal static string TypedId(string type, long id)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{type}:{id}")));
    }

    /// <summary>The number in a <see cref="TypedId" />.</summary>
    internal static long IdOf(string typedId)
    {
        var text = Encoding.UTF8.GetString(Convert.FromBase64String(typedId));
        return long.Parse(text.AsSpan(text.LastIndexOf(':', StringComparison.Ordinal) + 1), CultureInfo.InvariantCulture);
    }
}
