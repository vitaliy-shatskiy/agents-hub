using System.Reflection;
using AgentsHub.Graph;

namespace AgentsHub.Atlas.Tests;

public class CappedGraph : DispatchProxy
{
    public IGraphService Inner { get; set; } = null!;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        return string.Equals(targetMethod.Name, nameof(IGraphService.ParsedSetAsync), StringComparison.Ordinal)
            ? CappedAsync(targetMethod, args)
            : targetMethod.Invoke(Inner, args);
    }

    private async Task<ParsedSet> CappedAsync(MethodInfo method, object?[]? args)
    {
        var set = await (Task<ParsedSet>)method.Invoke(Inner, args)!;
        return set with { NodesCapped = true };
    }
}
