using HotChocolate;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     One check of one view's sources: <c>outcome</c> <c>changed</c> (with <c>sourcesChanged</c>),
///     <c>unchanged</c> or <c>not-run</c> (with its <c>reason</c>; never a pass). Its id carries its type, as a
///     generation's does. <c>orgId</c>: the organisation checked, against its own newest push.
/// </summary>
[GraphQLName("AtlasSourceCheck")]
public sealed record SiteAtlasSourceCheck(
    [property: GraphQLType(typeof(NonNullType<IdType>))]
    string Id,
    DateTimeOffset At,
    AtlasViewId View,
    string Outcome,
    int SourcesChanged,
    string? Reason,
    long OrgId);
