namespace AgentsHub.Hooks;

/// <summary>The cap on the acknowledgement a turn nobody typed sends: <see cref="Cap" />.</summary>
public static class NotTypedAck
{
    /// <summary>
    ///     How long a turn nobody typed may wait for its acknowledgement: <see cref="HookCommand.Budget" /> from now, or from
    ///     the prompt budget's start when that is later. The later start happens only under the parity tests' seam
    ///     (AGHUB_HOOK_TEST_NO_BUDGET), which moves it ahead so a loaded machine does not cut the acknowledgement.
    /// </summary>
    /// <param name="deadlineUtc">
    ///     The prompt run's deadline (its budget's start plus <see cref="HookCommand.PromptBudget" />); null for
    ///     none.
    /// </param>
    /// <param name="nowUtc">The instant the acknowledgement starts.</param>
    public static TimeSpan Cap(DateTime? deadlineUtc, DateTime nowUtc)
    {
        if (deadlineUtc is not { } end)
            return HookCommand.Budget;
        var fromStart = end - HookCommand.PromptBudget + HookCommand.Budget - nowUtc;
        return fromStart > HookCommand.Budget ? fromStart : HookCommand.Budget;
    }
}
