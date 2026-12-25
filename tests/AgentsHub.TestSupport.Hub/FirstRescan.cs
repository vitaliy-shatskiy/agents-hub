using AgentsHub.Memory.BackFlow;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AgentsHub.TestSupport;

/// <summary>
/// The hub's back-flow, telling when the rescan the memory watcher makes at the hub's start has ended. That rescan runs
/// in the background and takes in every root whose organisation the hub knows by then.
/// </summary>
/// <remarks>Pattern: Decorator.</remarks>
internal sealed class FirstRescan(IBackFlow inner) : IBackFlow, IDisposable
{
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Dispose()
    {
        (inner as IDisposable)?.Dispose();
    }

    public Task<BackFlowResult> FileChangedAsync(string path, ChangeContext ctx, CancellationToken ct,
        bool force = false)
    {
        return inner.FileChangedAsync(path, ctx, ct, force);
    }

    public async Task<IReadOnlyList<BackFlowResult>> RescanAsync(ChangeContext ctx, CancellationToken ct)
    {
        try
        {
            return await inner.RescanAsync(ctx, ct);
        }
        finally
        {
            _ended.TrySetResult();
        }
    }

    /// <summary>Puts it in front of the back-flow registered last; every registration of one is a factory.</summary>
    public static void Watch(IServiceCollection services)
    {
        var create = services.Last(d => d.ServiceType == typeof(IBackFlow)).ImplementationFactory
                     ?? throw new InvalidOperationException("the back-flow is not registered by a factory");
        services.Replace(ServiceDescriptor.Singleton<IBackFlow>(s => new FirstRescan((IBackFlow)create(s))));
    }

    /// <summary>Waits for that rescan's end; a hub that makes none fails the start.</summary>
    public static Task EndedAsync(IServiceProvider services)
    {
        return ((FirstRescan)services.GetRequiredService<IBackFlow>())._ended.Task.WaitAsync(TestTimeouts.Hang);
    }
}
