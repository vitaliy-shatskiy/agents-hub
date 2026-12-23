using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     One <see cref="TaskHub" /> per test class; each test takes its own project. A test that reads global state, moves
///     the clock or changes the sign-in starts its own hub.
/// </summary>
public sealed class SharedTaskHub : IAsyncLifetime
{
    private int _next;

    public LiveHubFixture Hub { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Hub = await TaskHub.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Hub is not null)
            await Hub.DisposeAsync();
    }

    public async Task<string> ProjectAsync()
    {
        var n = Interlocked.Increment(ref _next);
        var key = $"T{n}";
        await TaskHub.Ubt(Hub).AddProjectAsync(new NewProject($"Personal{n}", DataClass.Personal, key, $"Test {key}"),
            ChangeContext.Owner,
            TestContext.Current.CancellationToken);
        return key;
    }
}
