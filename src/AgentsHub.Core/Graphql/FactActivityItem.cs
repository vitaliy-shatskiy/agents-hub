using System.Globalization;
using System.Text;
using AgentsHub.Memory;
using HotChocolate;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>One fact change of the feed: the fact's display id, what the change says, who wrote it and when.</summary>
/// <param name="change">The change as the memory module says it.</param>
/// <param name="redact">
///     The request's scope redaction of a stale reason (<see cref="SiteScopes.ReasonText" />); the raw
///     <see cref="FactChange.StaleReason" /> is never said.
/// </param>
[GraphQLName("FactActivityItem")]
public sealed class FactActivityItem(FactChange change, Func<string?, string?> redact)
{
    /// <summary>Opaque, unique per change row: Relay stores each event once under it.</summary>
    [GraphQLType(typeof(NonNullType<IdType>))]
    public string Id => Convert.ToBase64String(Encoding.UTF8.GetBytes(
        string.Create(CultureInfo.InvariantCulture, $"FactActivityItem:{change.Seq}")));

    public string FactDisplayId => change.DisplayId;

    public string What => change.Said(redact);

    /// <summary><c>s:</c> and the session's first 8 characters, else the agent; null when the row names neither.</summary>
    public string? By => change.By;

    public DateTimeOffset At => change.At;
}
