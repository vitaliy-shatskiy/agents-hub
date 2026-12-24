namespace AgentsHub.EndToEnd.Tests;

/// <summary>A class fixture holding one expensive world that read-only tests share; the first call builds it.</summary>
public sealed class SharedWorld : IAsyncDisposable
{
    private readonly Lock _lock = new();
    private Func<ValueTask>? _dispose;
    private object? _world;

    public async ValueTask DisposeAsync()
    {
        if (_dispose is { } dispose)
            await dispose();
    }

    /// <summary>Built on the first call; <paramref name="dispose" /> runs when the class ends.</summary>
    public Task<T> GetAsync<T>(Func<Task<T>> build, Func<T, ValueTask> dispose)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(dispose);
        lock (_lock)
        {
            if (_world is null)
            {
                var task = build();
                _world = task;
                // a world that failed to build failed its tests already: nothing to dispose
                _dispose = async () =>
                {
                    if (task.IsCompletedSuccessfully)
                        await dispose(await task);
                };
            }

            return (Task<T>)_world;
        }
    }
}
