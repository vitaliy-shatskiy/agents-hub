using System.Reflection;
using System.Runtime.ExceptionServices;
using AgentsHub.Graph;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A pass-through graph that runs <see cref="AfterPaths" /> once a path search returned: a write racing a read.</summary>
public class RaisingGraph : DispatchProxy
{
    private IGraphService? _inner;

    public Func<IGraphService, Task>? AfterPaths { get; set; }

    /// <summary>Replaces the last registration of the graph.</summary>
    public static RaisingGraph Replace(IServiceCollection services)
    {
        var original = services.Last(d => d.ServiceType == typeof(IGraphService));
        var proxy = Create<IGraphService, RaisingGraph>();
        var me = (RaisingGraph)proxy;
        services.Remove(original);
        services.AddSingleton(s =>
        {
            me._inner ??= (IGraphService)(original.ImplementationInstance ?? original.ImplementationFactory?.Invoke(s)
                ?? ActivatorUtilities.CreateInstance(s, original.ImplementationType!));
            return proxy;
        });
        return me;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        return string.Equals(targetMethod.Name, nameof(IGraphService.PathsAsync), StringComparison.Ordinal) &&
               AfterPaths is { } after
            ? ThenAsync(targetMethod, args, after)
            : Call(targetMethod, args);
    }

    private object? Call(MethodInfo method, object?[]? args)
    {
        try
        {
            return method.Invoke(_inner, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }

    private async Task<GraphPathSet> ThenAsync(MethodInfo method, object?[]? args, Func<IGraphService, Task> after)
    {
        var set = await ((Task<GraphPathSet>)Call(method, args)!).ConfigureAwait(false);
        await after(_inner!).ConfigureAwait(false);
        return set;
    }
}
