namespace AgentsHub.Graph.Tests;

/// <summary>A station switch is process-wide: a registration on another thread would get no container.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class StationSwitchRunsAlone
{
    public const string Name = "process window station switched";

    private StationSwitchRunsAlone()
    {
    }
}
