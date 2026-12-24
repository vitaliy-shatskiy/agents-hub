using System.Globalization;
using AgentsHub.Contracts.Security;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Plan;

/// <summary>
///     Prints an upgrade's dry run after a preflight with nothing blocked, or the one line of a repair or an open. Reads the
///     machine only for where the build would be published.
/// </summary>
internal sealed class UpgradeDryRun(PlanRun run, UpgradeFacts facts)
{
    private const string Pipe = HubLines.PipeName;

    private ResolvedOptions O => run.Options;

    private PlanText Text => run.Text;

    private CommandNames C => run.Inputs.Commands;

    public void Print()
    {
        if (facts.Mode == InstallMode.OpenOnly)
        {
            Text.Say(PlanSteps.Repair,
                $"{C.Apply} now only opens the committed version from {facts.Journal}: registers it as published, starts it, checks the agents' pipe, and ends with exit 1; nothing else, no data restored");
            Text.Plain($"dry run: nothing was changed. Open: {C.Install} {C.Apply}, then run this again");
            return;
        }

        if (facts.Mode == InstallMode.RepairOnly)
        {
            Text.Say(PlanSteps.Repair,
                $"{C.Apply} would only undo the cut swap from {facts.Journal} (put back the stopped snapshot it names when the new build may have run, register what it names as previous, start it, check its pipe) and end with exit 1; nothing else");
            Text.Plain($"dry run: nothing was changed. Repair: {C.Install} {C.Apply}, then run this again");
            return;
        }

        var stage = O.SwitchesOnly ? facts.LiveDir : PublishStage();
        BackupAndSwap(Path.Join(stage, "AgentsHub.Core.exe"));
        if (!O.SwitchesOnly)
            Retention(stage);
        Grants();
        Text.SayAll(PlanSteps.Config, run.NewSettings.Select(l => $"setting: {l}"));
        After();
        Text.Say(PlanSteps.Undo,
            $"{C.Uninstall} removes exactly the grants in {O.InstallLog}; the database is restored automatically only from the stopped snapshot of a swap that failed before its commit, otherwise by hand");
        if (!O.SwitchesOnly)
            Text.Say(PlanSteps.Next,
                $"after {C.Apply} and a check that tasks work: {C.Install} {C.Flag("Enable")} Graph,Memory[,Search,Scheduling]   (dry run; {C.Apply} to do it)");
        Text.Plain($"dry run: nothing was changed. Apply: {C.Install} {SwitchOptions()}{C.Apply}");
    }

    /// <summary>The options a switches-only run is applied with, each followed by a space.</summary>
    private string SwitchOptions()
    {
        if (!O.SwitchesOnly)
            return "";
        var enable = O.Enable.Count > 0 ? $"{C.Flag("Enable")} {string.Join(',', O.Enable)} " : "";
        var disable = O.Disable.Count > 0 ? $"{C.Flag("Disable")} {string.Join(',', O.Disable)} " : "";
        return enable + disable;
    }

    private void BackupAndSwap(string stageExe)
    {
        Text.Say(PlanSteps.Backup,
            $"would run: \"{facts.LiveCli}\" backup --now --json on pipe {Pipe}; the copy must be verified, in {facts.LiveBackupDir} and written by that call - else stop, nothing replaced");
        Text.Say(PlanSteps.Backup,
            @"this copy is restored by hand only (docs\operations.md, Restore); a swap that fails before its commit puts back the stopped snapshot itself");
        Text.Say(PlanSteps.Binaries,
            $@"preflight: the new build migrates a copy of that backup in {O.DataDir}\preflight\<id>\ (removed after) and verifies it; a problem ends the run, nothing stopped");
        Text.Say(PlanSteps.Binaries, O.SwitchesOnly
            ? $"no build: the service is stopped, given the new settings and started on the same image {facts.LiveExe}"
            : $"would publish into {Path.GetDirectoryName(stageExe)} while the service runs {facts.LiveVersion} (a build that fails changes nothing)");
        Text.Say(PlanSteps.Binaries,
            $"the only stopped window: journal {facts.Journal} -> stop, the process waited for -> snapshot {O.DataDir}\\preswap\\<id> -> journal (snapshot, started) -> sc.exe config {RegisteredService.Name} settings + Hub__Swap=<id>, then binPath= \"{stageExe}\" (swap-private: only pipe {SwapPipe.Name(Pipe, "<id>")}; agents see the hub down, writes queue) -> start -> step 6 over the swap pipe -> bin\\current -> finished mark (the commit) -> the open: stop, registered as published, start, pipe {Pipe} checked -> journal removed (a failed removal is a warning)");
        Text.Say(PlanSteps.Binaries,
            $"on any failure before the commit, or Ctrl+C: the stopped snapshot back (the migrated set kept in {O.DataDir}\\failed-swap\\<id>, the writes it got since the snapshot counted), then \"{facts.LiveExe}\" with its settings (a slow stop waited for up to 120 s, three starts) and checked; a snapshot that cannot be put back leaves the service STOPPED; after the commit nothing restores data, a failed open is finished by the next {C.Apply}; killed in between: the next {C.Apply} only repairs from the journal and ends. {facts.LiveDir} is not deleted");
    }

    private void Retention(string stage)
    {
        Text.Say(PlanSteps.Binaries,
            $@"after a verified upgrade bin\ keeps {Path.GetFileName(stage)} (current) and {Path.GetFileName(facts.LiveDir)} (the rollback); what is in use stays for a later run");
        try
        {
            Text.SayAll(PlanSteps.Binaries, run.Seams.Retention.DryRun(O.BinRoot, O.Version, [stage, facts.LiveDir], 1, stage));
        }
        catch (Exception ex) when (PortFailure.Is(ex))
        {
            Text.Say(PlanSteps.Binaries, $@"the bin\ cleanup could not be listed: {ex.Message}");
        }
    }

    private void Grants()
    {
        if (O.SwitchesOnly)
        {
            Text.Say(PlanSteps.Rights,
                "no memory-root grant in a switches-only run (the upgrade made them); the eco folder as planned above");
            return;
        }

        Text.SayAll(PlanSteps.Rights, facts.Grants.MemoryGrantLines);
        if (!facts.Grants.AnyGrant)
            Text.Say(PlanSteps.Rights, "no grant to make");
        Text.Say(PlanSteps.Rights,
            $"each grant is logged in {O.InstallLog} before it is applied and read back after; no write right is granted (Modify on a flipped memory directory is {C.FlipGrant}'s, a run of its own)");
    }

    private void After()
    {
        const string reads = "aghub projects, aghub list --limit 1";
        Text.Say(PlanSteps.After,
            $"over the swap pipe: pipe and its owner; the agents' pipe {Pipe} not served; running image = registered image; service build = CLI build = Indexer worker build; reads only: {reads}");
        Text.Say(PlanSteps.After,
            "a second verified copy: its task count may not be lower, its schema must equal the preflight's migrated copy (the new build's migrations for the switches after this run), whose migration may only add objects and NULL-able or defaulted columns (listed); a changed or removed object, column, foreign key or constraint, or fewer rows in a table, fails" +
            (O.Given.AllowSchemaChange ? $" - here accepted ({C.Flag("AllowSchemaChange")})" : ""));
        Text.Say(PlanSteps.After, string.Create(CultureInfo.InvariantCulture,
            $"after the open, not before (the swap-private start has no site): GET http://127.0.0.1:{HubLines.SitePort}/healthz = 200 ok; a failure exits 1 and rolls nothing back, restores no data (the commit is behind it)"));
        var git = O.GitPath.Length > 0 && HubSwitches.Enabled(run.NewSettings).Contains("Memory", StringComparer.Ordinal);
        Text.Say(PlanSteps.After, git
            ? $"then aghub memory git on pipe {Pipe}: the service runs git's start checks and reads HEAD of each configured repository - 'git: OK ...', or 'git: FAILED <reason>' and exit 1 with the new version kept"
            : $"git: not checked (no {C.Flag("GitPath")}, or Memory off)");
    }

    /// <summary>The version directory when it does not exist, else a new stamped sibling, never a directory that exists.</summary>
    private string PublishStage()
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Join(O.BinRoot, O.Version)));
        var files = run.Machine.Files;
        if (files.Stat(dir) is null)
            return dir;
        var stamp = run.Machine.Time.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var sibling = $"{dir}.{stamp}";
        var n = 2;
        while (files.Stat(sibling) is not null)
            sibling = string.Create(CultureInfo.InvariantCulture, $"{dir}.{stamp}-{n++}");
        return sibling;
    }
}
