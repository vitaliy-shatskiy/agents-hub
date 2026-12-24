using AgentsHub.Storage;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Execution;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     Module exceptions as GraphQL error codes (D104): <c>CONFLICT</c> with entity, id and current revision (bulk:
///     <c>stale</c> naming every stale task), <c>REFUSED</c>, <c>NOT_FOUND</c>, our own <see cref="GraphQLException" />
///     as is, anything else <c>INTERNAL</c> with no exception text.
/// </summary>
public sealed class ErrorFilter : IErrorFilter
{
    public IError OnError(IError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Exception switch
        {
            null => error,
            ConcurrencyConflictException c => ErrorBuilder.FromError(error).SetMessage(c.Message).SetCode("CONFLICT")
                .SetExtension("entity", c.Entity)
                .SetExtension("id", c.Id).SetExtension("revision", c.CurrentRevision).SetException(null).Build(),
            StaleTasksException s => ErrorBuilder.FromError(error).SetMessage(s.Message).SetCode("CONFLICT")
                .SetExtension("stale",
                    s.Stale.Select(x => new Dictionary<string, object?>
                    { ["id"] = x.Id, ["displayId"] = x.DisplayId, ["revision"] = x.CurrentRevision }).ToList())
                .SetException(null).Build(),
            UndoStackChangedException u => ErrorBuilder.FromError(error).SetMessage(u.Message).SetCode("CONFLICT")
                .SetExtension("reason", "UNDO_STACK_CHANGED").SetException(null).Build(),
            LinkCycleException l => ErrorBuilder.FromError(error).SetMessage(l.Message).SetCode("REFUSED")
                .SetException(null).Build(),
            RefusedException r => ErrorBuilder.FromError(error).SetMessage(r.Message).SetCode("REFUSED")
                .SetException(null).Build(),
            NotFoundException n => ErrorBuilder.FromError(error).SetMessage(n.Message).SetCode("NOT_FOUND")
                .SetException(null).Build(),
            GraphQLException { Errors: [var own, ..] } => ErrorBuilder.FromError(error).SetMessage(own.Message)
                .SetCode(own.Code).SetException(null).Build(),
            _ => ErrorBuilder.FromError(error).SetMessage("internal error").SetCode("INTERNAL").SetException(null)
                .Build()
        };
    }
}