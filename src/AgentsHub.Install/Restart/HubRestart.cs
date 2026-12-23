using System.Globalization;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Restart;

/// <summary>
///     <c>aghub install restart [--wipe-data]</c>: nothing stops before every check passed, and a wipe takes a verified copy
///     first unless told not to.
/// </summary>
public static class HubRestart
{
    public static async Task<VerbRun> RunAsync(InstallMachine machine, CommandNames commands, RestartOptions o, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(o);
        List<string> lines = [];
        var at = new Progress();
        // an expected refusal is a returned run; only a failing step throws into the catch below
        VerbRun Refused(string why) => new(VerbRun.Remains, [.. lines, $"FAILED step '{at.Step}': {why}"]);
        try
        {
            var check = Check(machine, commands, o, at);
            if (check.Target is not { } target)
                return Refused(check.Refusal ?? "");
            var (registered, facts, account) = target;
            var versionDir = Path.GetDirectoryName(facts.ImagePath) ?? "";
            var binDir = Path.GetDirectoryName(versionDir) ?? "";
            var pipe = SettingLines.ValueOf(registered.Environment, "Hub__PipeName") is { Length: > 0 } named ? named : HubLines.PipeName;

            IReadOnlyList<string> wipe = [];
            if (o.WipeData)
            {
                at.Step = "database path";
                if (DatabaseWipe.FileSet(machine, registered.Environment, binDir, out wipe) is { } notWiped)
                    return Refused(notWiped);
                at.Step = "backup before the wipe";
                if (await BackupAsync(machine, commands, o, registered.Environment, versionDir, pipe, lines, ct).ConfigureAwait(false) is { } noCopy)
                    return noCopy.Untrusted ? new VerbRun(VerbRun.Blocked, [.. lines, noCopy.Why]) : Refused(noCopy.Why);
            }

            var service = new HubService(machine);
            at.Step = string.Create(CultureInfo.InvariantCulture, $"stop ({HubService.StopWait.TotalSeconds:0} s)");
            at.StopAttempted = true;
            await service.StopAsync(ct).ConfigureAwait(false);
            if (wipe.Count > 0)
            {
                at.Step = "wipe the database";
                lines.AddRange(DatabaseWipe.Delete(machine.Files, wipe));
            }

            at.Step = "start";
            service.Start();
            at.Step = string.Create(CultureInfo.InvariantCulture, $"wait for the pipe ({HubService.StopWait.TotalSeconds:0} s)");
            await service.WaitPipeAsync(pipe, ct).ConfigureAwait(false);
            at.Step = "pipe owner";
            await service.AssertOwnerAsync(pipe, account.Sid, ct).ConfigureAwait(false);
            lines.Add($"restarted: service {RegisteredService.Name} {Path.GetFileName(versionDir)}, pipe {pipe}{(o.WipeData ? ", on an empty database" : "")}");
            lines.Add($"image: {facts.ImagePath}");
            return new VerbRun(VerbRun.Clean, lines);
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            lines.Add($"FAILED step '{at.Step}': {StepFailure.Message(e)}{(at.StopAttempted ? $"; the service may be stopped: run {commands.Restart} again" : "")}");
            return new VerbRun(VerbRun.Remains, lines);
        }
    }

    /// <summary>Why no copy was made before the wipe; <paramref name="Untrusted" />: the CLI may not run elevated (exit 2).</summary>
    private sealed record NoCopy(string Why, bool Untrusted);

    private static Checked Check(InstallMachine machine, CommandNames commands, RestartOptions o, Progress at)
    {
        if (OptionRefusal(commands, o) is { } refused)
            return new Checked(null, refused);
        at.Step = "service registration";
        var registered = RegisteredService.Read(machine);
        if (registered.Facts is not { } facts)
            return new Checked(null, $"service {RegisteredService.Name} is not installed: run {commands.Install}");
        return machine.Accounts.Find(facts.StartName.Replace(@".\", "", StringComparison.Ordinal)) is { } account
            ? new Checked(new Target(registered, facts, account), null)
            : new Checked(null, $"the account {facts.StartName} of service {RegisteredService.Name} does not exist");
    }

    private sealed record Target(RegisteredService Registered, ServiceFacts Facts, LocalAccount Account);

    private sealed record Checked(Target? Target, string? Refusal);

    /// <summary>The step a failure names, and whether the stop was attempted.</summary>
    private sealed class Progress
    {
        public string Step { get; set; } = "checks";

        public bool StopAttempted { get; set; }
    }

    private static string? OptionRefusal(CommandNames c, RestartOptions o)
    {
        var confirm = c.Flag("IUnderstandThisDeletesTheDatabase");
        if (o.WipeData && !o.ConfirmWipe)
            return $"{c.Flag("WipeData")} deletes the hub database: add {confirm} to confirm; nothing was changed";
        return !o.WipeData && (o.ConfirmWipe || o.NoBackup || o.Aghub is not null)
            ? $"{confirm}, {c.Flag("NoBackup")} and {c.Flag("Aghub")} belong to {c.Flag("WipeData")}; nothing was changed"
            : null;
    }

    /// <summary>A verified copy by the service's own hub; null when made or skipped by the option, else nothing is stopped.</summary>
    private static async Task<NoCopy?> BackupAsync(InstallMachine machine, CommandNames c, RestartOptions o, IReadOnlyList<string> environment,
        string versionDir, string pipe, List<string> lines, CancellationToken ct)
    {
        var noBackup = c.Flag("NoBackup");
        if (o.NoBackup)
        {
            lines.Add($"backup: skipped ({noBackup})");
            return null;
        }

        if (SettingLines.ValueOf(environment, "Hub__BackupDir") is not { Length: > 0 } backupDir)
            return new NoCopy(
                $"service {RegisteredService.Name} has no Hub__BackupDir setting (backups are off): pass {noBackup} to wipe without a copy; nothing was changed", false);
        if (FindCli(machine.Files, o.Aghub, versionDir) is not { } cli)
            return new NoCopy(
                $"aghub was not found{(o.Aghub is not null ? $" at '{o.Aghub}' (a full path to the file is needed)" : $@" beside the service binary ({versionDir}\cli)")}: " +
                $"run {c.Install} from a current checkout (it publishes the CLI there), or pass {noBackup} to wipe without a copy; nothing was changed", false);
        var binDir = Path.GetDirectoryName(versionDir) ?? "";
        if (CliTrust.Refusal(machine, cli, binDir) is { } refusal)
            return new NoCopy($"REFUSED to run aghub elevated: {refusal}; nothing was changed", true);

        lines.Add($"backup: asking the service's hub on pipe {pipe} through {cli}");
        // without the pin a development hub would be copied and the service's database wiped
        var startedUtc = machine.Time.GetUtcNow();
        var run = await HubCli.RunAsync(machine, binDir, cli, ["backup", "--now", "--json"],
            new Dictionary<string, string?>(StringComparer.Ordinal) { [Hooks.HubClient.PipeVariable] = pipe }, binDir, null, ct).ConfigureAwait(false);
        lines.AddRange(Lines(run.Output).Select(l => $"backup: {l}"));
        lines.AddRange(Lines(run.Error).Select(l => $"backup (stderr): {l}"));
        if (run.ExitCode != 0)
            return new NoCopy(string.Create(CultureInfo.InvariantCulture,
                $"aghub backup --now exited {run.ExitCode} (0 = a verified copy): nothing was stopped or deleted; fix the backup, or pass {noBackup} to wipe without a copy"), false);
        lines.Add($"backup copy: {VerifiedBackup.Copy(machine.Files, run.Output, backupDir, startedUtc)}");
        return null;
    }

    /// <summary>The CLI given (a full path to a file), else the one beside the service binary. PATH is never searched.</summary>
    private static string? FindCli(IFiles files, string? given, string versionDir)
    {
        if (given is null)
            return CliTrust.Beside(files, versionDir);
        return Path.IsPathFullyQualified(given) && files.Stat(given) is { IsDirectory: false } ? Path.GetFullPath(given) : null;
    }

    private static IEnumerable<string> Lines(string text)
    {
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
