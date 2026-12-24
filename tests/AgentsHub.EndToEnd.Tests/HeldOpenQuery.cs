using HotChocolate.Types;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A test-only query that answers only when its request is cancelled: a response held open.</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class HeldOpenQuery
{
    private readonly TimeSpan _never = Timeout.InfiniteTimeSpan;

    public async Task<bool> GetHeldOpenAsync(CancellationToken ct)
    {
        HeldRequests.Enter();
        await Task.Delay(_never, ct);
        return true;
    }
}
