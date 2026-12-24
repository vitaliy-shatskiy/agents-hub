using System.Reflection;
using System.Runtime.ExceptionServices;
using AgentsHub.Graph;

namespace AgentsHub.Atlas.Tests;

public class FailingSecondWrite : DispatchProxy
{
    private int _writes;

    public IGraphService Inner { get; set; } = null!;

    /// <summary>Cancelled where the second write fails, or, with <see cref="Fail" /> false, right after the <see cref="CancelAfter" />-th write completes.</summary>
    public CancellationTokenSource? Cancel { get; set; }

    public bool Fail { get; set; } = true;

    public int CancelAfter { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        var write = string.Equals(targetMethod.Name, nameof(IGraphService.ReplaceEdgesAsync), StringComparison.Ordinal) ? ++_writes : 0;
        if (Fail && write == 2)
        {
            Cancel?.Cancel();
            throw new IOException("the hub stopped");
        }

        return !Fail && write > 0 && write == CancelAfter
            ? CancelWhenWrittenAsync(targetMethod, args)
            : Call(targetMethod, args);
    }

    private async Task<EdgeDiff> CancelWhenWrittenAsync(MethodInfo method, object?[]? args)
    {
        var diff = await ((Task<EdgeDiff>)Call(method, args)!).ConfigureAwait(false);
        if (Cancel is not null)
            await Cancel.CancelAsync().ConfigureAwait(false);
        return diff;
    }

    private object? Call(MethodInfo method, object?[]? args)
    {
        try
        {
            return method.Invoke(Inner, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
