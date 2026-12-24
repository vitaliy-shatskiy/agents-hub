using HotChocolate.Execution;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Test hubs build the GraphQL schema on first use (<see cref="LazyGraphql" />), not at start.</summary>
public sealed class GraphqlLazyInitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TestHub_Start_SchemaBuiltOnFirstUseOnly()
    {
        var built = new Counter();
        await using var hub = await LiveHubFixture.StartAsync(configure: b => Count(b, built));
        Assert.Equal(0, built.Value);

        await hub.App.Services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync(cancellationToken: Ct);
        Assert.Equal(1, built.Value);
    }

    private static void Count(WebApplicationBuilder b, Counter built)
    {
        b.Services.AddGraphQLServer().AddWarmupTask((_, _) =>
        {
            Interlocked.Increment(ref built.Value);
            return Task.CompletedTask;
        });
    }

    private sealed class Counter
    {
        public int Value;
    }
}
