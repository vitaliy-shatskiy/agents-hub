using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     One graph and memory hub per test class; each test takes its own world (<see cref="WorldAsync" />). Graph reads
///     see every personal organisation, so a test reads only what it reaches from its own nodes; one that searches, moves
///     the clock or needs the one work organisation starts its own hub.
/// </summary>
public sealed class SharedGraphHub : IAsyncLifetime
{
    private int _next;

    internal LiveHubFixture Hub { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Hub = await TaskHub.StartAsync(null, ["--Graph:Enabled=true", "--Memory:Enabled=true"]);
    }

    public async ValueTask DisposeAsync()
    {
        if (Hub is not null)
            await Hub.DisposeAsync();
    }

    /// <summary>A new personal and work project with their own node suffix. Disposing it leaves the hub running.</summary>
    internal async Task<GraphHub> WorldAsync()
    {
        var n = Interlocked.Increment(ref _next);
        var ubt = TaskHub.Ubt(Hub);
        var ct = TestContext.Current.CancellationToken;
        var cs = await ubt.AddProjectAsync(
            new NewProject($"GPersonal{n}", DataClass.Personal, $"GP{n}", $"Personal {n}"), ChangeContext.Owner, ct);
        var wk = await ubt.AddProjectAsync(new NewProject($"GWork{n}", DataClass.Work, $"GW{n}", $"Work {n}"),
            ChangeContext.Owner, ct);
        return new GraphHub(Hub, cs, wk, $"-t{n}", false);
    }
}
