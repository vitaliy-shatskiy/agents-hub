using AgentsHub.Graph.Parsing;

namespace AgentsHub.Graph.Tests;

/// <summary>The Cafe install script parsed once, outside every test's time.</summary>
public sealed class DeployCafeRead
{
    public ParseResult Result { get; } = DeployScriptTests.Cafe();
}
