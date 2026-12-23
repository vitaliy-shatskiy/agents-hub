using AgentsHub.Core;
using Grpc.Core;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A transport whose answer the test sets.</summary>
internal sealed class FixedCaller : ICallerIdentity
{
    public bool Owner { get; set; }

    public bool IsOwner(ServerCallContext call)
    {
        return Owner;
    }

    public bool IsOwnerUser(ServerCallContext call)
    {
        return true;
    }
}
