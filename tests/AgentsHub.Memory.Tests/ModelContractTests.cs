using AgentsHub.Memory.Persistence;

namespace AgentsHub.Memory.Tests;

public class ModelContractTests
{
    [Fact]
    public void MemoryModel_KeepsPrefixLogEntityAndRevision()
    {
        Assert.Empty(ModelContract.Violations(ModelContract.ModelOf<MemoryDbContext>(), "mem_"));
    }
}