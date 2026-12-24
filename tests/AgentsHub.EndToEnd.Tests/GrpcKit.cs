using Grpc.Core;

namespace AgentsHub.EndToEnd.Tests;

internal static class GrpcKit
{
    internal static Envelope Owner => TestHub.Owner;

    internal static async Task<RpcException> AssertStatus<T>(StatusCode code, AsyncUnaryCall<T> call)
    {
        var ex = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);
        Assert.Equal(code, ex.StatusCode);
        return ex;
    }
}
