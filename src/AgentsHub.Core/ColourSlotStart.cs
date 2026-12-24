using AgentsHub.Storage;
using AgentsHub.Ubt;

namespace AgentsHub.Core;

/// <summary>
///     Gives every confirmed project without a colour slot its slot, after <see cref="HubMigration" /> and before the pipe
///     opens.
/// </summary>
internal sealed class ColourSlotStart(IUbtService ubt) : IHostedLifecycleService
{
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        return ubt.EnsureColourSlotsAsync(ChangeContext.Hub, cancellationToken);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StoppingAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
