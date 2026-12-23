// The test seam of aghub-hook.exe, compiled in only by the test build's publish (-p:AghubHookTestSeam=true, which also defines AGHUB_HOOK_TEST_SEAM): a shipped build holds neither these methods nor their calls.

using System.Globalization;

namespace AgentsHub.HookExe;

internal static class HookExeTestSeam
{
    /// <summary>AGHUB_HOOK_TEST_FAULT=1 throws before the verb runs, so a test reaches Program.cs's own catch-all.</summary>
    internal static void Fault()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("AGHUB_HOOK_TEST_FAULT"), "1", StringComparison.Ordinal))
            throw new InvalidOperationException("test fault outside the verb");
    }

    /// <summary>AGHUB_HOOK_TEST_LATE_MAIN_MS=&lt;ms&gt; blocks the thread that long before the main point, as a preempted thread on a loaded machine.</summary>
    internal static void LateMain()
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("AGHUB_HOOK_TEST_LATE_MAIN_MS"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var ms) && ms > 0)
            Thread.Sleep(ms);
    }

    /// <summary>AGHUB_HOOK_TEST_NO_BUDGET=1 starts the budget an hour after main: the parity test judges bytes, and a run cut by a loaded machine is no parity break.</summary>
    internal static void BudgetStart(ref DateTime started)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("AGHUB_HOOK_TEST_NO_BUDGET"), "1", StringComparison.Ordinal))
            started += TimeSpan.FromHours(1);
    }
}
