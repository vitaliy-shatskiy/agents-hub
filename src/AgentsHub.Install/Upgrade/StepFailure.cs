namespace AgentsHub.Install.Upgrade;

/// <summary>
///     Which exceptions a swap step turns into a line instead of ending the run. A cancellation is never one: it unwinds,
///     and the finally blocks restore.
/// </summary>
public static class StepFailure
{
    public static bool Is(Exception exception)
    {
        return exception is not OperationCanceledException;
    }

    /// <summary>The innermost message, trimmed.</summary>
    public static string Message(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.GetBaseException().Message.Trim();
    }
}
