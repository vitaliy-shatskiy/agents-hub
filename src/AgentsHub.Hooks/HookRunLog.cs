using AgentsHub.Contracts;

namespace AgentsHub.Hooks;

/// <summary>
///     Appends a live hook run's row to the journal's month file (<see cref="HookRunJournal" />) and, for a cut run of a
///     verb in <see cref="CutLogged" />, its cut log line (<see cref="HookCommand.LogCutAsync" />). Both are written off the
///     run's thread and waited for at most <see cref="Cap" />, whatever the budget left, so a run ends at most that far
///     past it; a stalled write is abandoned at process exit, a failed one costs one stderr line, neither throws.
/// </summary>
public static class HookRunLog
{
    /// <summary>The longest a run waits for its writes, and so the most it may end past its budget.</summary>
    public static readonly TimeSpan Cap = TimeSpan.FromMilliseconds(100);

    /// <summary>
    ///     The verbs whose cut runs leave a cut log line: a copy of the private <c>HookCommand.LogsCuts</c>;
    ///     <c>HookRunLogTests.CutLogged_MatchesHookCommand</c> holds the pair.
    /// </summary>
    public static readonly IReadOnlySet<string> CutLogged =
        new HashSet<string>(["prompt", "subagent-start", "pre-tool"], StringComparer.Ordinal);

    /// <summary>
    ///     Writes the row of a run of <paramref name="args" /> that began at <paramref name="startedUtc" /> (its budget's
    ///     start), now ended, and its cut line when <paramref name="cut" />; waits at most <see cref="Cap" />.
    /// </summary>
    public static async Task WriteAsync(HookHost host, string[] args, DateTime startedUtc, MachineTimes begin, bool cut)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(args);
        var verb = string.Join(' ', args);
        var journalled = !string.Equals(verb, HookContract.Verb, StringComparison.Ordinal);
        var logCut = cut && args.Length == 1 && CutLogged.Contains(args[0]);
        if (!(journalled || logCut) || host.Env("LOCALAPPDATA") is not { Length: > 0 } local)
            return;
        var now = host.Clock.GetUtcNow().UtcDateTime;
        // One timer, made before the write starts: run's end + Cap on the budget's clock, however long the write takes.
        using var limit = new CancellationTokenSource(Cap, host.Clock);
        string? failure;
        try
        {
            failure = await Task.Run(async () =>
            {
                // never throws: a failure is its own stderr line
                if (logCut)
                    await HookCommand.LogCutAsync(host, verb, now - startedUtc).ConfigureAwait(false);
                return journalled
                    ? await TryAsync(() => host.AppendRun(HookRunJournal.MonthFile(HookRunJournal.PathUnder(local), now),
                        HookRunJournal.Line(Row(host, verb, startedUtc, begin, cut, now)), limit.Token)).ConfigureAwait(false)
                    : null;
            }, limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            failure = $"the write outlasted {Cap.TotalMilliseconds:0} ms";
        }

        if (failure is not null)
            await host.Error.WriteLineAsync($"aghub hook {verb}: run journal not written: {failure}")
                .ConfigureAwait(false);
    }

    private static HookRun Row(HookHost host, string verb, DateTime startedUtc, MachineTimes begin, bool cut,
        DateTime now)
    {
        var sample = host.Meter.End(begin);
        return new HookRun(now, verb, Ms(now - (sample.ProcessStartUtc ?? startedUtc)), Ms(now - startedUtc),
            sample.CpuMs, sample.Load, HookPowerState.Read(host.Env, now), cut);
    }

    /// <summary>Null when <paramref name="write" /> succeeded, else why not.</summary>
    private static async Task<string?> TryAsync(Func<Task> write)
    {
        try
        {
            await write().ConfigureAwait(false);
            return null;
        }
        // A path the file system refuses included: the run must still exit 0. Cancellation by the cap goes on to
        // WriteAsync, which reports it once.
        catch (Exception ex) when (IsWriteFailure(ex))
        {
            return ex.Message;
        }
    }

    /// <summary>What a journal write may throw, all of it a line on stderr and no more.</summary>
    private static bool IsWriteFailure(Exception ex)
    {
        return ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException;
    }

    /// <summary>
    ///     The writer: appends <paramref name="line" /> to <paramref name="path" />, its directory made on demand; shared for
    ///     writing, as sessions append at once. The write that makes a journal month file deletes the month files over
    ///     <see cref="HookRunJournal.KeepMonths" /> older; a file that will not go is left for the next month.
    /// </summary>
    public static async Task AppendAsync(string path, byte[] line, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir)
            Directory.CreateDirectory(dir);
        var first = !File.Exists(path);
        var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, true);
        await using (file.ConfigureAwait(false))
            await file.WriteAsync(line, ct).ConfigureAwait(false);
        if (first && HookRunJournal.MonthOf(path) is { } month)
            DeleteMonthsBefore(Path.GetDirectoryName(path) ?? "", month.AddMonths(-HookRunJournal.KeepMonths));
    }

    private static void DeleteMonthsBefore(string dir, DateTime oldest)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir).Where(f => HookRunJournal.MonthOf(f) < oldest))
                TryDelete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the listing failed: the next month's first write tries again
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // held open by a reader or denied: the next month's first write tries again
        }
    }

    private static double Ms(TimeSpan span)
    {
        return Math.Max(0, span.TotalMilliseconds);
    }
}
