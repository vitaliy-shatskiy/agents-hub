using AgentsHub.Contracts.Security;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     The only stopped window of an upgrade, whose order is fixed: journal, stop and exit wait, stopped snapshot, journal
///     marked started, private registration, start, verify over the swap pipe, <c>current</c>, commit mark, open. Before
///     the commit a failure or a cancellation restores the previous version with the snapshot; after it nothing restores
///     data and an interrupted open runs once more.
/// </summary>
public static class HubSwap
{
    public static async Task<SwapRun> RunAsync(SwapContext context, HubRegistration previous, HubRegistration next,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        var id = Guid.NewGuid().ToString("N");
        var entry = SwapJournalFile.New(id, context.Machine.Time.GetUtcNow(), previous, next);
        await SwapJournalFile.WriteAsync(context.Machine, context.Journal, entry, ct).ConfigureAwait(false);
        var state = new Window(id, previous);
        var finished = false;
        try
        {
            await StoppedWindowAsync(context, entry, state, next, ct).ConfigureAwait(false);
            finished = true;
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            state.Failure = $"{state.Phase}: {StepFailure.Message(e)}";
        }
        finally
        {
            if (!finished)
                // also when the run is being cancelled: the service does not stay down behind an interrupted swap
                state.Restored = await SwapRestore.RunAsync(context, previous, state.Snapshot, state.Started, id, state.Registered,
                    CancellationToken.None).ConfigureAwait(false);
        }

        if (!finished)
        {
            // the finally set it, since the window did not finish
            var restored = state.Restored!;
            return new SwapRun(restored.Serving == Serving.Previous ? SwapOutcome.RolledBack : SwapOutcome.Failed,
                restored.Running, restored.Serving, state.Failure,
                [.. state.Lines, $"FAILED in the swap at {state.Failure}", .. restored.Lines]);
        }

        return await OpenAsync(context, next, state.Lines, ct).ConfigureAwait(false);
    }

    private static async Task StoppedWindowAsync(SwapContext context, System.Text.Json.Nodes.JsonObject entry, Window state,
        HubRegistration next, CancellationToken ct)
    {
        var hub = new HubService(context.Machine);
        var old = hub.Process();
        state.Phase = "stop";
        await hub.StopAsync(ct).ConfigureAwait(false);
        state.Phase = "wait-exit";
        if (old is not null)
            state.Lines.Add(await hub.WaitExitAsync(old, ct).ConfigureAwait(false));
        state.Phase = "snapshot";
        state.Snapshot = SwapSnapshot.Create(context, state.Id);
        state.Lines.Add($"snapshot: stopped database kept at {state.Snapshot}");
        entry["snapshot"] = state.Snapshot;
        entry["started"] = true;
        await SwapJournalFile.WriteAsync(context.Machine, context.Journal, entry, ct).ConfigureAwait(false);
        state.Started = true;
        state.Phase = "register";
        var @private = next.Private(state.Id);
        state.Registered = @private;
        RegistrationWriter.Write(context.Machine, @private);
        state.Phase = "start";
        hub.Start();
        state.Phase = "verify";
        // over the pipe the private build serves: its Hub__PipeName plus the swap id
        var served = SettingLines.ValueOf(@private.Environment, "Hub__PipeName") ??
                     throw new InvalidOperationException("the new registration names no Hub__PipeName: the swap pipe is unknown");
        state.Lines.AddRange(await context.Checks.VerifyAsync(next, SwapPipe.Name(served, state.Id), ct).ConfigureAwait(false));
        state.Phase = "link";
        if (next.Dir is { } dir)
        {
            CurrentLink.Point(context.Machine, context.BinDir, dir);
            if (context.Checks.CliPathProblem(dir) is { } problem)
                throw new InvalidOperationException(problem);
        }

        // the commit: from here on the new version is the last verified one, whatever happens to the journal file
        state.Phase = "commit";
        await SwapJournalFile.WriteMarkAsync(context.Machine, context.BinDir, state.Id, ct).ConfigureAwait(false);
    }

    private static async Task<SwapRun> OpenAsync(SwapContext context, HubRegistration next, List<string> lines, CancellationToken ct)
    {
        OpenOutcome? open = null;
        try
        {
            open = await SwapOpen.RunAsync(context, next, ct).ConfigureAwait(false);
        }
        finally
        {
            // an interrupted open runs once more, so the committed build is not left private
            open ??= await SwapOpen.RunAsync(context, next, CancellationToken.None).ConfigureAwait(false);
        }

        lines.AddRange(open.Lines);
        if (open.Failure is null)
            return new SwapRun(SwapOutcome.Committed, true, Serving.Next, null, [.. lines, $"the service is RUNNING {next.BinPath}"]);
        var running = HubService.Is(new HubService(context.Machine).State(), ServiceState.Running);
        return new SwapRun(SwapOutcome.Unopened, running, Serving.Unopened, open.Failure,
        [
            .. lines,
            $"COMMITTED, NOT OPEN at {open.Failure} - the new version is verified on the live database and committed; nothing restores data after a commit; fix the cause, then run {context.ApplyCommand}: it only opens the committed version",
        ]);
    }

    /// <summary>What the stopped window reached, for the restore of a window that did not finish.</summary>
    private sealed class Window(string id, HubRegistration previous)
    {
        public string Id { get; } = id;

        public string Phase { get; set; } = "process";

        public string? Snapshot { get; set; }

        public bool Started { get; set; }

        /// <summary>The previous registration until the private one is written.</summary>
        public HubRegistration Registered { get; set; } = previous;

        public string? Failure { get; set; }

        public SwapResult? Restored { get; set; }

        public List<string> Lines { get; } = [];
    }
}
