using HotChocolate.AspNetCore;
using HotChocolate.AspNetCore.Subscriptions;
using HotChocolate.Execution;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The site's WebSocket serves subscriptions only (D110): the site header and POST rules do not apply there. A
///     persisted operation id with the empty query graphql-ws requires runs the id.
/// </summary>
internal sealed class SubscriptionsOnly : DefaultSocketSessionInterceptor
{
    public override async ValueTask OnRequestAsync(ISocketSession session, string operationSessionId,
        OperationRequestBuilder requestBuilder,
        CancellationToken cancellationToken)
    {
        await base.OnRequestAsync(session, operationSessionId, requestBuilder, cancellationToken).ConfigureAwait(false);
        requestBuilder.SetFlags(RequestFlags.AllowSubscription);
    }
}
