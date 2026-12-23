using HotChocolate;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     An edge of the Atlas: its stored line and attribute text (D165, D166). Its id carries its type ("AtlasEdge:&lt;id
///     &gt;", base64).
///     <c>work</c>: the edge or either end is of a work organisation.
/// </summary>
[GraphQLName("AtlasEdge")]
public sealed record SiteAtlasEdge(
    [property: GraphQLType(typeof(NonNullType<IdType>))]
    string Id,
    string From,
    string To,
    string Kind,
    string Origin,
    string? SourcePath,
    int? Line,
    string? Attrs,
    bool Work);
