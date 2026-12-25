using System.Reflection;

namespace AgentsHub.Atlas.Tests;

/// <summary>A graph that fails on any call: what a test runs over it decided before it read or wrote anything.</summary>
public class UntouchedGraph : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        throw new InvalidOperationException($"the graph was asked: {targetMethod?.Name}");
    }
}
