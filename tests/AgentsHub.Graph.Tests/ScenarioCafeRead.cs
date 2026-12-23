using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Graph.Tests;

/// <summary>The class's shared Cafe setup, read outside every test's time.</summary>
public sealed class ScenarioCafeRead
{
    public ProjectSetup Setup { get; } = ScenarioTests.Cafe;
}
