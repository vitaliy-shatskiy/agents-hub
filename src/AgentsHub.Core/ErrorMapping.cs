using AgentsHub.Storage;
using AgentsHub.Ubt;
using Grpc.Core;
using Grpc.Core.Interceptors;

namespace AgentsHub.Core;

/// <summary>
///     Maps module exceptions to gRPC status codes: not found -> <c>NotFound</c>; refused, cycle or bad argument ->
///     <c>FailedPrecondition</c>; stale revision -> <c>Aborted</c>; client cancel -> <c>Cancelled</c>; anything else ->
///     <c>Internal</c> with a logged correlation id (no stack reaches the client).
/// </summary>
public sealed partial class ErrorMapping(ILogger<ErrorMapping> log) : Interceptor
{
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        try
        {
            return await continuation(request, context).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not RpcException)
        {
            throw Map(ex, context);
        }
    }

    private RpcException Map(Exception ex, ServerCallContext context)
    {
        var (code, message) = ex switch
        {
            NotFoundException => (StatusCode.NotFound, ex.Message),
            RefusedException or LinkCycleException or ArgumentException => (StatusCode.FailedPrecondition, ex.Message),
            ConcurrencyConflictException => (StatusCode.Aborted, ex.Message),
            OperationCanceledException when context.CancellationToken.IsCancellationRequested => (StatusCode.Cancelled,
                "cancelled"),
            _ => (StatusCode.Internal, "")
        };
        if (code == StatusCode.Internal)
        {
            var correlationId = Guid.NewGuid().ToString("N")[..12];
            LogFailed(log, ex, context.Method, correlationId);
            message = $"internal error, correlation id {correlationId}";
        }

        return new RpcException(new Status(code, message));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Method} failed, correlation id {CorrelationId}")]
    static partial void LogFailed(ILogger log, Exception ex, string method, string correlationId);
}