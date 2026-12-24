using System.Reflection;
using System.Runtime.ExceptionServices;

namespace AgentsHub.Graph.Tests;

/// <summary>Records each <c>PlaceNodesAsync</c> batch, throws on <see cref="FailOn" />, can place nothing.</summary>
public class MirrorSpyGraph : DispatchProxy
{
    private IGraphService? _inner;

    public string? FailOn { get; set; }

    public bool PlaceNothing { get; set; }

    public List<int> Batches { get; } = [];

    public static (IGraphService Graph, MirrorSpyGraph Spy) Over(IGraphService inner)
    {
        var proxy = Create<IGraphService, MirrorSpyGraph>();
        var spy = (MirrorSpyGraph)proxy;
        spy._inner = inner;
        return (proxy, spy);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        ArgumentNullException.ThrowIfNull(args);
        if (targetMethod.Name == FailOn)
            throw new InvalidOperationException("the graph is down (test)");
        if (targetMethod.Name == nameof(IGraphService.PlaceNodesAsync))
        {
            Batches.Add(((IReadOnlyList<NodeRef>)args[1]!).Count);
            if (PlaceNothing)
                return Task.FromResult(0);
        }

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
