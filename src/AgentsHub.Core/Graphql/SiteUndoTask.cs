using HotChocolate;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

[GraphQLName("UndoTask")]
public sealed record SiteUndoTask([property: ID("Task")] long TaskId, string DisplayId, long Revision);
