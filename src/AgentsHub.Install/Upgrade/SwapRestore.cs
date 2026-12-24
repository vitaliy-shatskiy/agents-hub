using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     The rollback of a swap. It never throws a step's failure, and the journal goes only once the previous version serves.
///     A data restore that fails leaves the service STOPPED with the journal, since the previous build must not run on the
///     migrated database; otherwise the service is never left stopped while a start is possible.
/// </summary>
public static class SwapRestore
{
    public const int Starts = 3;

    /// <param name="started">The journal says the new build was registered (snapshot taken, started written).</param>
    /// <param name="registered">The registration read when the run started, for the guard; null when unread.</param>
    public static async Task<SwapResult> RunAsync(SwapContext context, HubRegistration previous, string? snapshot,
        bool started, string id, HubRegistration? registered, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(previous);
        var hub = new HubService(context.Machine);
        List<string> lines = [];
        await StopAsync(hub, lines, ct).ConfigureAwait(false);
        if (started && snapshot is { Length: > 0 })
        {
            var skip = RestoreGuard.Skip(context.Machine.Files, context.Journal, previous, registered,
                Path.GetFileName(context.Database));
            if (skip.Count > 0)
                lines.AddRange(skip);
            else if (await RestoreDataAsync(context, hub, snapshot, id, lines, ct).ConfigureAwait(false) is { } stopped)
                return stopped;
        }

        var registeredBack = Try(lines, "the previous registration could not be put back",
            () => RegistrationWriter.Write(context.Machine, previous));
        if (registeredBack)
            lines.Add($"registered again: {previous.BinPath} with its previous settings");
        if (previous.Dir is { } dir)
            Try(lines, "current could not be pointed back", () => CurrentLink.Point(context.Machine, context.BinDir, dir));
        var serving = await StartAsync(context, hub, registeredBack, lines, ct).ConfigureAwait(false);
        var state = hub.State();
        lines.Add(Ending(context, serving, state, registeredBack, previous));
        return new SwapResult(HubService.Is(state, ServiceState.Running), serving, lines);
    }

    private static async Task StopAsync(HubService hub, List<string> lines, CancellationToken ct)
    {
        ProcessFacts? process = null;
        Try(lines, "the service's process could not be read", () => process = hub.Process());
        // a stop that outlasted the 30 s stop wait is still pending: a start is refused until it ends
        try
        {
            await hub.StopAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            lines.Add($"the service could not be stopped: {StepFailure.Message(e)}");
        }

        var settled = await hub.WaitStateAsync([ServiceState.Stopped], HubService.RestoreWait, HubService.RestorePoll, ct)
            .ConfigureAwait(false);
        if (!HubService.Is(settled, ServiceState.Stopped))
            lines.Add($"the service did not stop within {HubService.RestoreWait.TotalSeconds:0} s (state {settled})");
        if (process is null)
            return;
        // a process that still runs keeps hub.db open: the restore's first move then refuses it
        try
        {
            lines.Add(await hub.WaitExitAsync(process, ct).ConfigureAwait(false));
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            lines.Add($"the stopped service's process: {StepFailure.Message(e)}");
        }
    }

    /// <summary>Null when the data is back.</summary>
    private static async Task<SwapResult?> RestoreDataAsync(SwapContext context, HubService hub, string snapshot, string id,
        List<string> lines, CancellationToken ct)
    {
        try
        {
            lines.AddRange(await DataRestore.RunAsync(context, snapshot, id, ct).ConfigureAwait(false));
            return null;
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            lines.Add($"the database could not be put back: {StepFailure.Message(e)}");
            var state = hub.State();
            var left = state switch
            {
                nameof(ServiceState.Stopped) => "left STOPPED",
                "unknown" => "in a state that could not be read (it must be stopped)",
                _ => $"{state}, NOT stopped as it must be",
            };
            lines.Add(
                $"the service is {left}: the previous build must not run on the migrated database and the new one is not verified; agents queue their writes meanwhile - fix the cause, then run {context.ApplyCommand}: its repair puts back {snapshot}");
            return new SwapResult(HubService.Is(state, ServiceState.Running), Serving.None, lines);
        }
    }

    /// <summary>Starts whatever is registered.</summary>
    private static async Task<Serving> StartAsync(SwapContext context, HubService hub, bool registeredBack, List<string> lines,
        CancellationToken ct)
    {
        for (var attempt = 1; attempt <= Starts; attempt++)
        {
            try
            {
                if (await hub.WaitStateAsync([ServiceState.Stopped, ServiceState.Running], HubService.RestoreWait,
                        HubService.RestorePoll, ct).ConfigureAwait(false) is var now && !HubService.Is(now, ServiceState.Running))
                    hub.Start();
                await hub.ServesAsync(context.PipeName, context.AccountSid, ct).ConfigureAwait(false);
                return registeredBack ? Serving.Previous : Serving.Unverified;
            }
            catch (Exception e) when (StepFailure.Is(e))
            {
                lines.Add($"start {attempt} of {Starts}: {StepFailure.Message(e)}");
            }
        }

        return Serving.None;
    }

    private static string Ending(SwapContext context, Serving serving, string state, bool registeredBack, HubRegistration previous)
    {
        var journal = Path.GetFileName(context.Journal);
        if (serving == Serving.Previous)
        {
            var left = SwapJournalFile.Remove(context.Machine.Files, context.BinDir);
            return left.Count == 0
                ? $"the service is RUNNING the previous version ({previous.BinPath})"
                : $"the service is RUNNING the previous version ({previous.BinPath}); {left[0]}";
        }

        if (HubService.Is(state, ServiceState.Running))
            return
                $"the service is Running, NOT verified ({(registeredBack ? previous.BinPath : "whatever is registered")}); {journal} is kept: run {context.ApplyCommand} again to repair";
        return
            $"the service is NOT RUNNING (state {state}): once it has stopped run, elevated, sc.exe start {HubService.Name}, then {context.ApplyCommand} to repair from {journal}";
    }

    private static bool Try(List<string> lines, string what, Action step)
    {
        try
        {
            step();
            return true;
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            lines.Add($"{what}: {StepFailure.Message(e)}");
            return false;
        }
    }
}
