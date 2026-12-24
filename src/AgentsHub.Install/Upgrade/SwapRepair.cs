using AgentsHub.Hooks;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     Repairs what a run cut inside the swap left, by the journal's state, the registration read at the start and the
///     service state (see <see cref="Need" />). A journal that cannot be read only starts a stopped service on what is
///     registered and stops the run (default deny).
/// </summary>
public static class SwapRepair
{
    /// <summary>The one rule the preflight's mode shares.</summary>
    public static RepairNeed Need(SwapJournalState journal, bool isPrivate, string state)
    {
        return journal switch
        {
            SwapJournalState.Cut or SwapJournalState.Unreadable => RepairNeed.Repair,
            SwapJournalState.Finished when isPrivate || !HubService.Is(state, ServiceState.Running) => RepairNeed.Open,
            SwapJournalState.None when isPrivate => RepairNeed.Blocked,
            _ => RepairNeed.Nothing,
        };
    }

    /// <summary>Null when there is nothing to repair.</summary>
    public static async Task<SwapResult?> RunAsync(SwapContext context, HubRegistration? registered, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var hub = new HubService(context.Machine);
        var journalState = context.Reads.SwapJournal(context.BinDir);
        var state = hub.State();
        var running = HubService.Is(state, ServiceState.Running);
        switch (Need(journalState, registered?.IsPrivate == true, state))
        {
            case RepairNeed.Blocked:
                return new SwapResult(running, Serving.Blocked,
                [
                    $@"the service is registered for a swap-private start (Hub__Swap) with no swap journal: agents cannot reach it - remove that line from the Environment value of HKLM\{RegisteredService.Key}, run {context.Commands.Restart}, then run this again",
                ]);
            case RepairNeed.Open:
                return await OpenAsync(context, hub, ct).ConfigureAwait(false);
            case RepairNeed.Repair:
                return await RestoreAsync(context, hub, registered, ct).ConfigureAwait(false);
            case RepairNeed.Nothing when journalState == SwapJournalState.Finished:
                var left = SwapJournalFile.Remove(context.Machine.Files, context.BinDir);
                return left.Count > 0
                    ? new SwapResult(running, Serving.Stuck, left)
                    : new SwapResult(running, Serving.Finished, ["removed the journal of a swap that had finished: nothing to repair"]);
            default:
                RemoveOrphanMark(context);
                return null;
        }
    }

    private static async Task<SwapResult> OpenAsync(SwapContext context, HubService hub, CancellationToken ct)
    {
        var entry = SwapJournalFile.TryRead(context.Machine.Files, context.Journal);
        var next = entry is null ? null : SwapJournalFile.Registration(entry, "next");
        var failure = next is null ? "it names no next image" : null;
        if (next is not null)
        {
            var open = await SwapOpen.RunAsync(context, next, ct).ConfigureAwait(false);
            if (open.Failure is null)
                return new SwapResult(true, Serving.Opened, ["the committed swap was not open to the agents", .. open.Lines], next);
            failure = open.Failure;
        }

        return new SwapResult(HubService.Is(hub.State(), ServiceState.Running), Serving.Unopened,
        [
            $"COMMITTED, NOT OPEN at {failure} - the committed version is verified; nothing restores data after a commit; fix the cause, then run {context.ApplyCommand}: it only opens the committed version",
        ]);
    }

    private static async Task<SwapResult> RestoreAsync(SwapContext context, HubService hub, HubRegistration? registered,
        CancellationToken ct)
    {
        var entry = SwapJournalFile.TryRead(context.Machine.Files, context.Journal);
        var previous = entry is null ? null : SwapJournalFile.Registration(entry, "previous");
        if (entry is null || previous is null)
            return StartWhatIsRegistered(context, hub, entry is null ? "it is not a JSON object" : "it names no previous image");
        var started = SwapJournalFile.Field(entry, "started") is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<bool>(out var b) && b;
        return await SwapRestore.RunAsync(context, previous, SwapJournalFile.Text(entry, "snapshot"), started,
            SwapJournalFile.Text(entry, "id") ?? "", registered, ct).ConfigureAwait(false);
    }

    /// <summary>Default deny: the journal names nothing to restore, so only a stopped service is started.</summary>
    private static SwapResult StartWhatIsRegistered(SwapContext context, HubService hub, string why)
    {
        List<string> lines = [$"the journal {context.Journal} cannot be read ({why}): inspect the registration by hand, then delete it"];
        try
        {
            if (HubService.Is(hub.State(), ServiceState.Stopped))
            {
                hub.Start();
                lines.Add("the stopped service was started on what is registered");
            }
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            lines.Add($"the service could not be started: {StepFailure.Message(e)}");
        }

        return new SwapResult(HubService.Is(hub.State(), ServiceState.Running), Serving.Unverified, lines);
    }

    /// <summary>A mark whose journal is gone.</summary>
    private static void RemoveOrphanMark(SwapContext context)
    {
        var mark = SwapJournalFile.MarkPath(context.BinDir);
        if (context.Machine.Files.Stat(mark) is { IsDirectory: false })
            context.Machine.Files.Delete(mark);
    }
}
