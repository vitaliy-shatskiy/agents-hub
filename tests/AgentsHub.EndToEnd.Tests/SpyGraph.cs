using System.Reflection;
using System.Runtime.ExceptionServices;
using AgentsHub.Graph;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Counts the mirror's runs (one <c>ParsedSourcesOfAsync</c> each); <see cref="Fail" /> makes writes throw.</summary>
public class SpyGraph : DispatchProxy
{
    private volatile bool _fail;
    private IGraphService? _inner;

    private int _reconciles;

    public bool Fail
    {
        get => _fail;
        set => _fail = value;
    }

    public int Reconciles => Volatile.Read(ref _reconciles);

    public IGraphService Graph { get; private set; } = null!;

    public static SpyGraph Over(IGraphService inner)
    {
        var graph = Create<IGraphService, SpyGraph>();
        var proxy = (SpyGraph)graph;
        proxy._inner = inner;
        proxy.Graph = graph;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        if (string.Equals(targetMethod.Name, nameof(IGraphService.ParsedSourcesOfAsync), StringComparison.Ordinal))
            Interlocked.Increment(ref _reconciles);
        if (Fail && targetMethod.Name is nameof(IGraphService.UpsertNodesAsync) or nameof(IGraphService.PlaceNodesAsync)
                or nameof(IGraphService.ReplaceEdgesAsync))
            throw new InvalidOperationException("the graph is down (test)");
        try
        {
            return targetMethod.Invoke(_inner, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }
}
