namespace AgentsHub.Storage;

/// <summary>
///     A value built once, on the first read, and awaited by every caller. A build that threw or was cancelled is not
///     kept: the next read builds again (a <see cref="Lazy{T}" /> of a task would keep the fault for good).
/// </summary>
public sealed class SharedBuild<T>(Func<CancellationToken, Task<T>> build)
{
    private readonly Lock _gate = new();
    private Task<T>? _built;

    /// <summary>The built value. <paramref name="ct" /> ends this caller's wait only, never the shared build.</summary>
    public Task<T> GetAsync(CancellationToken ct)
    {
        Task<T> built;
        lock (_gate)
        {
            if (_built is null || _built.IsFaulted || _built.IsCanceled)
                // One caller's cancellation never cancels the build the others await.
                _built = build(CancellationToken.None);
            built = _built;
        }

        return built.WaitAsync(ct);
    }
}
