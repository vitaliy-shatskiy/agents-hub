using System.Diagnostics;

namespace AgentsHub.Hooks;

/// <summary>
///     A live hook run: <see cref="HookCommand.RunAsync(string[], Stream, HookHost, CancellationToken, HookTrace?, DateTime?)" />
///     under the budget, then its journal row and, when cut, its cut log line in one write (<see cref="HookRunLog" />)
///     waited for no longer than <see cref="HookRunLog.Cap" />. aghub.exe and aghub-hook.exe call this; tests of the hook
///     logic call <see cref="HookCommand" /> itself.
/// </summary>
public static class JournalledHook
{
    /// <summary>Runs <c>aghub hook <paramref name="args" /></c> and journals it; never throws.</summary>
    /// <param name="startedUtc">The instant the budget counts from; null = this process's start (tests give their own).</param>
    public static async Task RunAsync(string[] args, Stream stdin, HookHost host, HookTrace? trace = null,
        DateTime? startedUtc = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(host);
        var machine = host.Meter.Begin();
        var started = startedUtc ?? ProcessStartUtc();
        // the budget as HookCommand.RunAsync(args, stdin, host, trace, startedUtc) sets it, without its own cut log write
        var deadline = DateTime.SpecifyKind(started + HookCommand.BudgetFor(args), DateTimeKind.Utc);
        var left = deadline - host.Clock.GetUtcNow().UtcDateTime;
        using var budget = new CancellationTokenSource(left > TimeSpan.Zero ? left : TimeSpan.Zero, host.Clock);
        await HookCommand.RunAsync(args, stdin, host, budget.Token, trace, deadline).ConfigureAwait(false);
        // the calls' deadline and the budget's timer aim at one instant: a call that ended with DeadlineExceeded first is a cut too
        var cut = budget.IsCancellationRequested || host.Clock.GetUtcNow().UtcDateTime >= deadline;
        await HookRunLog.WriteAsync(host, args, started, machine, cut).ConfigureAwait(false);
    }

    private static DateTime ProcessStartUtc()
    {
        using var self = Process.GetCurrentProcess();
        return self.StartTime.ToUniversalTime();
    }
}
