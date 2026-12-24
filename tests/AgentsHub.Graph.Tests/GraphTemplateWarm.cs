using AgentsHub.Graph.Tests;

[assembly: AssemblyFixture(typeof(GraphTemplateWarm))]

namespace AgentsHub.Graph.Tests;

/// <summary>Warms the template <see cref="GraphTestHost.CreateAsync" /> copies.</summary>
public sealed class GraphTemplateWarm() : TemplateWarm(async () => await GraphTestHost.CreateAsync()), IAsyncLifetime;
