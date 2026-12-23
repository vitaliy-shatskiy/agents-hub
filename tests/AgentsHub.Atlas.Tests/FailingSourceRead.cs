using System.Reflection;
using AgentsHub.Graph;

namespace AgentsHub.Atlas.Tests;

public class FailingSourceRead : DispatchProxy
{
    public IGraphService Inner { get; set; } = null!;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        return string.Equals(targetMethod.Name, nameof(IGraphService.SlotSourcesChangedAsync), StringComparison.Ordinal)
            ? Task.FromException<int>(new IOException("the store is gone"))
            : targetMethod.Invoke(Inner, args);
    }
}
