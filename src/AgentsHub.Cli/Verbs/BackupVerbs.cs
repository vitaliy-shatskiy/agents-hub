using System.CommandLine;
using AgentsHub.Contracts;

namespace AgentsHub.Cli.Verbs;

public static class BackupVerbs
{
    private static readonly TimeSpan RunDeadline = TimeSpan.FromSeconds(60);

    /// <summary>Exit 0 when the newest copy is verified and the last attempt was clean, 1 when not, 2 without a hub or backup directory.</summary>
    public static Command Backup(Bind bind)
    {
        var now = new Option<bool>("--now")
        { Description = "Make a copy now (writes at once), verify it and print the result" };
        var command = new Command("backup",
                "The newest copy of the hub database and how many verified copies are kept; exit 1 when it is not verified")
            { now };
        bind(command, false, async run =>
        {
            var runNow = run.Value(now);
            var reply = await run.Hub.BackupAsync(new BackupRequest { Envelope = run.ReadEnvelope(), RunNow = runNow },
                runNow ? run.CallWithin(RunDeadline) : run.Call);
            if (reply.SiteProblem.Length > 0)
                await run.Error.WriteLineAsync($"warning: {reply.SiteProblem}").ConfigureAwait(false);
            if (!reply.Enabled)
            {
                await run.Error
                    .WriteLineAsync(
                        "error: backups are off - the hub has no Hub:BackupDir; aghub install --backup-dir sets it")
                    .ConfigureAwait(false);
                return Exit.CouldNotRun;
            }

            await run.PrintAsync(reply, () => Output.Backup(reply)).ConfigureAwait(false);
            return reply.LastVerified && reply.Problems.Count == 0 ? Exit.Ok : Exit.Refused;
        });
        return command;
    }
}