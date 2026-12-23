using AgentsHub.Scheduling.Persistence;

namespace AgentsHub.Scheduling.Tests;

public class ModelContractTests
{
    [Fact]
    public void SchedulingModel_KeepsPrefixLogEntityAndRevision()
    {
        Assert.Empty(ModelContract.Violations(ModelContract.ModelOf<SchedulingDbContext>(), "sched_"));
    }
}