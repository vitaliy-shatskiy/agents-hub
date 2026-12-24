using AgentsHub.Atlas;
using AgentsHub.Graph;

namespace AgentsHub.Core.Graphql;

/// <summary>What a node detail's later pages re-read with: the view, the node, the toolbar's scope and the instant.</summary>
internal sealed record AtlasNodeRead(AtlasView View, NodeRef Node, GraphScopeInput Scope, DateTimeOffset? AsOf);
