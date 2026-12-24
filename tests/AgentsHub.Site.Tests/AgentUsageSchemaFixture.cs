using AgentsHub.Core;
using AgentsHub.Core.Graphql;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.Site.Tests;

/// <summary>The hub's GraphQL schema built once per test class: a build costs about 250 ms of CPU, so a request carries its test's exporter instead.</summary>
public sealed class AgentUsageSchemaFixture : IAsyncLifetime
{
    // flows with the request only: two requests on two exporters never see each other's
    private readonly AsyncLocal<AgentUsageExporter?> _exporter = new();
    private IRequestExecutor? _executor;
    private ServiceProvider? _provider;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTransient(_ =>
            _exporter.Value ??
            throw new InvalidOperationException("a request without its exporter: run it through ExecuteAsync"));
        services.AddHubGraphql(false, "");
        // the request's own 30 s would judge the machine, not the exporter
        services.AddGraphQLServer().ModifyRequestOptions(o => o.ExecutionTimeout = TestTimeouts.Hang);
        _provider = services.BuildServiceProvider();
        _executor = await _provider.GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync(cancellationToken: TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_provider is not null)
            await _provider.DisposeAsync();
    }

    public async Task<IExecutionResult> ExecuteAsync(AgentUsageExporter exporter, string query, CancellationToken ct)
    {
        _exporter.Value = exporter;
        return await (_executor ?? throw new InvalidOperationException("the fixture is not initialized"))
            .ExecuteAsync(query, ct);
    }
}