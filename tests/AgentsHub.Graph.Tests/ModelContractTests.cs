using AgentsHub.Graph.Persistence;

namespace AgentsHub.Graph.Tests;

public class ModelContractTests
{
    [Fact]
    public void GraphModel_KeepsPrefixLogEntityAndRevision()
    {
        Assert.Empty(ModelContract.Violations(ModelContract.ModelOf<GraphDbContext>(), "graph_"));
    }
}