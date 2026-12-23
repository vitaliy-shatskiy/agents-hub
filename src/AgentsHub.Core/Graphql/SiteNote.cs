using System.Globalization;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>A note; <see cref="By" /> is the session, else the agent, of the write that created it.</summary>
[GraphQLName("Note")]
public sealed record SiteNote(
    [property: GraphQLType(typeof(NonNullType<IdType>))]
    string NoteId,
    string Text,
    DateTimeOffset CreatedAt,
    string? By)
{
    internal static SiteNote Of(NoteView n)
    {
        return new SiteNote(n.Id.ToString(CultureInfo.InvariantCulture), n.Text, n.CreatedAt, n.By);
    }
}
