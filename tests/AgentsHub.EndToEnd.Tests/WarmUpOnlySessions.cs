using System.Reflection;
using AgentsHub.Sessions;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A session service whose only working member is <c>WarmUpAsync</c>, which runs <see cref="WarmUp" />.</summary>
public class WarmUpOnlySessions : DispatchProxy
{
    public Func<CancellationToken, Task> WarmUp { get; set; } = _ => Task.CompletedTask;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        return string.Equals(targetMethod?.Name, nameof(ISessionService.WarmUpAsync), StringComparison.Ordinal)
            ? WarmUp((CancellationToken)args![0]!)
            : throw new NotSupportedException(targetMethod?.Name);
    }
}
