namespace AgentsHub.Hooks;

/// <summary>
///     The machine side of a hook run's journal row: <see cref="SystemHookRunMeter" /> reads this process and the machine;
///     a test gives fixed figures.
/// </summary>
public interface IHookRunMeter
{
    /// <summary>The machine's CPU times when the run begins.</summary>
    MachineTimes Begin();

    /// <summary>The process's start and CPU time, and the machine's load since <paramref name="begin" />.</summary>
    HookRunSample End(MachineTimes begin);
}
