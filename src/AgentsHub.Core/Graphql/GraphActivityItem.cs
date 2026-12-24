using System.Globalization;
using System.Text;
using AgentsHub.Graph;
using HotChocolate;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>One hand-made edge change: what happened, the edge's ends (<c>kind:key</c>) and kind, who and when.</summary>
[GraphQLName("GraphActivityItem")]
public sealed class GraphActivityItem(HandEdgeActivity item)
{
    /// <summary>Opaque, unique per change row: Relay stores each event once under it.</summary>
    [GraphQLType(typeof(NonNullType<IdType>))]
    public string Id => Convert.ToBase64String(Encoding.UTF8.GetBytes(
        string.Create(CultureInfo.InvariantCulture, $"GraphActivityItem:{item.Seq}")));

    public string What => item.What;

    public string From => item.From.ToString();

    public string Kind => item.Kind;

    public string To => item.To.ToString();

    /// <summary><c>s:</c> and the session's first 8 characters, else the agent; null when the row names neither.</summary>
    public string? By => item.By;

    public DateTimeOffset At => item.At;
}
