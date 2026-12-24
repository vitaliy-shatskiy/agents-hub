namespace AgentsHub.Install.Upgrade;

/// <summary>
///     Retries a write over a file another process holds open: the owner's programs may read <c>bin\</c>, and any reader
///     of the swap journal or its mark makes a replace fail. Any other error is thrown at once.
/// </summary>
public static class SharingRetry
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    public static async Task RunAsync(Action write, TimeProvider time, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(time);
        var deadline = time.GetUtcNow() + Limit;
        while (true)
        {
            try
            {
                write();
                return;
            }
            catch (Exception e) when (IsHeldOpen(e) && time.GetUtcNow() < deadline)
            {
                await Task.Delay(Poll, time, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Access denied (a replace over a held file), or a sharing or lock violation (a write to it).</summary>
    public static bool IsHeldOpen(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var base_ = exception.GetBaseException();
        return base_ is UnauthorizedAccessException || (base_ is IOException && (base_.HResult & 0xFFFF) is 32 or 33);
    }
}
