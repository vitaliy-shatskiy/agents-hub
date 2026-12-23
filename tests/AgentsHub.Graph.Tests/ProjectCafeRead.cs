using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Graph.Tests;

/// <summary>The class's shared Cafe setup, read outside every test's time.</summary>
public sealed class ProjectCafeRead
{
    public ProjectSetup Setup { get; } = ProjectParserTests.Setup;

    /// <summary>Configured by a path relative to the current directory.</summary>
    public ProjectSetup Relative { get; } = ProjectParserTests.RelativeSetup();

    /// <summary>Configured with none of the optional names (log entity, hook run, spec).</summary>
    public ProjectSetup Bare { get; } = ProjectParserTests.BareSetup();
}
