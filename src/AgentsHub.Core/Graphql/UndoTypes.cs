using System.Globalization;
using System.Security.Claims;
using AgentsHub.Site;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

[ExtendObjectType(OperationTypeNames.Query)]
public sealed class UndoQueries
{
    /// <summary>
    ///     The newest <paramref name="steps" /> (1 to 50) of the undo or redo stack, read anew each time (no client
    ///     stack).
    /// </summary>
    public async Task<SiteUndoPreview> UndoPreviewAsync(UndoDirection direction, int steps, [Service] IUbtService ubt,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return SiteUndoPreview.Of(await ubt.UndoPreviewAsync(direction, steps, ct).ConfigureAwait(false));
    }
}

[ExtendObjectType(OperationTypeNames.Mutation)]
public sealed class UndoMutations
{
    /// <summary>
    ///     Reverts (or puts back) the previewed steps in one write. A stack that moved is <c>CONFLICT</c> with
    ///     <c>
    ///         reason:
    ///         UNDO_STACK_CHANGED
    ///     </c>
    ///     ; a task at another revision <c>CONFLICT</c> with <c>stale</c>; a resent <paramref name="key" /> writes once.
    /// </summary>
    public async Task<SiteUndoResult> ApplyUndoAsync(UndoDirection direction, IReadOnlyList<SiteUndoStepInput> steps,
        string key, [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(ubt);
        var ctx = TaskMutations.Keyed(site, user, $"{(direction == UndoDirection.Undo ? "undo" : "redo")}:{key}");
        var input = steps.Select(s => new UndoStepInput(s.WriteId,
            [
                .. s.Tasks.Select(t =>
                    new TaskAt(TaskRef.Parse("#" + t.Id.ToString(CultureInfo.InvariantCulture)), t.Revision))
            ],
            [.. (s.Confirmed ?? []).Select(c => new UndoFieldRef(c.Entity, c.EntityId, c.Field))])).ToList();
        var r = await ubt.ApplyUndoAsync(direction, input, ctx, ct).ConfigureAwait(false);
        return new SiteUndoResult([.. r.Tasks.Select(v => new TaskNode(v))], r.Reverted, r.Kept);
    }
}
