using System.Globalization;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.UpgradeFinish;

/// <summary>
///     The embedding check after a verified upgrade: a find, which embeds its query when the vector index exists, then a wait
///     for the new version's Indexer worker. Embedding is optional: a warning at worst, never a failure.
/// </summary>
public static class EmbeddingCheck
{
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);

    public static async Task<string> RunAsync(InstallMachine machine, string binDir, string versionDir, string pipe, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        try
        {
            await HubCli.CheckAsync(machine, binDir, versionDir, ["find", "hub", "--limit", "1"], pipe, Wait, ct).ConfigureAwait(false);
            var exe = Path.Join(versionDir, "AgentsHub.Worker.Indexer.exe");
            var deadline = machine.Time.GetUtcNow() + Wait;
            while (true)
            {
                var worker = machine.Processes.Running().FirstOrDefault(p => string.Equals(p.ImagePath, exe, StringComparison.OrdinalIgnoreCase));
                if (worker is not null)
                    return string.Create(CultureInfo.InvariantCulture, $"embedding: worker {worker.Id} runs from {versionDir}");
                if (machine.Time.GetUtcNow() >= deadline)
                    return string.Create(CultureInfo.InvariantCulture,
                        $"warning: embedding: no worker started within {Wait.TotalSeconds:0} s of aghub find (no vector index yet, Embedding off, or the model failed to load: Application event log, source {RegisteredService.EventSource}); the 5-minute refresh tries again");
                await Task.Delay(Poll, machine.Time, ct).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            return $"warning: embedding check not done: {StepFailure.Message(e)}";
        }
    }
}
