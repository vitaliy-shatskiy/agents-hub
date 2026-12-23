using AgentsHub.Atlas;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A home card: the view's units over its cut set, <c>capped</c> = "2,000+"; <c>stale</c>:
///     <c>source-changed</c>,
///     <c>age</c> or null.
/// </summary>
[GraphQLName("AtlasViewCard")]
public sealed record SiteAtlasCard(
    AtlasViewId View,
    IReadOnlyList<AtlasUnit> Units,
    bool Capped,
    DateTimeOffset? GeneratedAt,
    string? Stale);
