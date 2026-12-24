using AgentsHub.Sessions;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core;

/// <summary>
///     Every unary call with a session in its envelope counts as that session's activity; kept in memory, so a tool call
///     costs no write.
/// </summary>
public sealed class SessionActivityRecorder(SessionActivity activity) : Interceptor
{
    public override Task<TResponse> UnaryServerHandler<TRequest, TResponse>(TRequest request, ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        if (request is IMessage message &&
            message.Descriptor.FindFieldByName("envelope")?.Accessor.GetValue(message) is Wire.Envelope envelope)
            activity.Touch(envelope.Session);
        return continuation(request, context);
    }
}