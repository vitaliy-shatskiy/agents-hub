using AgentsHub.Ubt;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The owner's undo stack as the site reads it: steps newest first, <c>capReached</c> when the next step
///     would pass the
///     bulk cap.
/// </summary>
[GraphQLName("UndoPreview")]
public sealed record SiteUndoPreview(IReadOnlyList<SiteUndoStep> Steps, bool More, bool CapReached)
{
    internal static SiteUndoPreview Of(UndoPreview p)
    {
        return new SiteUndoPreview(
            [
                .. p.Steps.Select(s => new SiteUndoStep(s.WriteId, s.At,
                    [.. s.Tasks.Select(t => new SiteUndoTask(t.Id, t.DisplayId, t.Revision))], s.Changes))
            ],
            p.More, p.CapReached);
    }
}
