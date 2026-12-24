using HotChocolate.AspNetCore;
using HotChocolate.Execution;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The HTTP endpoint answers single results only: subscriptions and incremental delivery are refused, so streams run
///     on the WebSocket alone.
/// </summary>
internal sealed class SingleResultOnly : DefaultHttpRequestInterceptor
{
    public override async ValueTask OnCreateAsync(HttpContext context, IRequestExecutor requestExecutor,
        OperationRequestBuilder requestBuilder,
        CancellationToken cancellationToken)
    {
        await base.OnCreateAsync(context, requestExecutor, requestBuilder, cancellationToken).ConfigureAwait(false);
        requestBuilder.SetFlags(RequestFlags.AllowQuery | RequestFlags.AllowMutation);
    }
}
