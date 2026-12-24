using AgentsHub.Graph;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A graph node one hop from the task: its kind and key, its label as stored, the edge's kind and whether the
///     task is its source.
/// </summary>
public sealed record GraphNeighbour(string Kind, string Key, string Label, string Edge, bool Outgoing)
{
    internal static GraphNeighbour Of(WalkNodeView n, EdgeView step, NodeRef task)
    {
        return new GraphNeighbour(n.Node.Ref.Kind, n.Node.Ref.Key, n.Node.Label, step.Kind, step.From == task);
    }
}
