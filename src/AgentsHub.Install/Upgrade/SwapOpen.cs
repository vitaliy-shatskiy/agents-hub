using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     Opens a committed swap to the agents and removes the journal. Nothing here restores data: the commit is behind it.
/// </summary>
public static class SwapOpen
{
    public static async Task<OpenOutcome> RunAsync(SwapContext context, HubRegistration next, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var hub = new HubService(context.Machine);
        List<string> lines = [];
        ProcessFacts? process = null;
        (string Name, Func<Task> Run)[] steps =
        [
            ("process", () =>
            {
                process = hub.Process();
                return Task.CompletedTask;
            }),
            ("stop", () => hub.StopAsync(ct)),
            ("wait-exit", async () =>
            {
                if (process is not null)
                    lines.Add(await hub.WaitExitAsync(process, ct).ConfigureAwait(false));
            }),
            ("register", () =>
            {
                RegistrationWriter.Write(context.Machine, next);
                return Task.CompletedTask;
            }),
            ("start", () =>
            {
                hub.Start();
                return Task.CompletedTask;
            }),
            ("serves", () => hub.ServesAsync(context.PipeName, context.AccountSid, ct)),
        ];
        foreach (var (name, run) in steps)
        {
            try
            {
                await run().ConfigureAwait(false);
            }
            catch (Exception e) when (StepFailure.Is(e))
            {
                return new OpenOutcome(lines, $"{name}: {StepFailure.Message(e)}");
            }
        }

        lines.Add($"opened: the agents' pipe is served by {next.BinPath}");
        lines.AddRange(SwapJournalFile.Remove(context.Machine.Files, context.BinDir));
        return new OpenOutcome(lines, null);
    }
}
