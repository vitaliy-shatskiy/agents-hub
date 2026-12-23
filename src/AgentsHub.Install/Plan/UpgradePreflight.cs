using System.Globalization;
using AgentsHub.Hooks;
using AgentsHub.Install.Lock;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Plan;

/// <summary>
///     The preflight of an upgrade or a switches-only run: changes nothing, collects every problem as a blocked line. A swap
///     an earlier run left turns the blocked lines into notes; the path conflict and the lock block it still.
/// </summary>
internal sealed class UpgradePreflight(PlanRun run, RegisteredService service)
{
    private const string Step = PlanSteps.Preflight;
    private const long BackupSpare = 64L * 1024 * 1024;

    private static readonly IReadOnlyDictionary<ServiceState, string> StateNames = new Dictionary<ServiceState, string>
    {
        [ServiceState.Stopped] = "Stopped",
        [ServiceState.StartPending] = "Start Pending",
        [ServiceState.StopPending] = "Stop Pending",
        [ServiceState.Running] = "Running",
        [ServiceState.ContinuePending] = "Continue Pending",
        [ServiceState.PausePending] = "Pause Pending",
        [ServiceState.Paused] = "Paused",
    };

    private static readonly IReadOnlyDictionary<ServiceStartMode, string> StartModeNames =
        new Dictionary<ServiceStartMode, string>
        {
            [ServiceStartMode.Boot] = "Boot",
            [ServiceStartMode.System] = "System",
            [ServiceStartMode.Automatic] = "Auto",
            [ServiceStartMode.Manual] = "Manual",
            [ServiceStartMode.Disabled] = "Disabled",
        };

    private readonly List<string> _blocked = [];
    private readonly ServiceFacts _facts = service.Facts ?? throw new ArgumentException("no service installed", nameof(service));

    private ResolvedOptions O => run.Options;

    private PlanText Text => run.Text;

    private CommandNames C => run.Inputs.Commands;

    private string State => StateNames[_facts.State];

    public UpgradeFacts Run()
    {
        var liveExe = _facts.ImagePath;
        var liveDir = Path.GetDirectoryName(liveExe) ?? liveExe;
        var liveVersion = Path.GetFileName(liveDir);
        var journal = Path.Join(Path.TrimEndingDirectorySeparator(Path.GetFullPath(O.BinRoot)), SwapJournal.FileName);
        var mode = SwapMode(journal);
        var account = run.Machine.Accounts.Find(O.Account);
        if (!string.Equals(_facts.StartName, $@".\{O.Account}", StringComparison.OrdinalIgnoreCase))
            _blocked.Add(
                $@"service {RegisteredService.Name} runs as {_facts.StartName}, not .\{O.Account}: run {C.Uninstall} first, or pass {C.Flag("Account")}");
        if (account is null)
            _blocked.Add($"the account {O.Account} does not exist");
        Versions(liveExe, liveDir, liveVersion, mode);
        ServiceLines(account?.Sid, mode, journal);
        var liveBackupDir = Space(liveDir);
        var liveCli = Cli(liveDir);
        Switches();
        var grants = account is null
            ? GrantPlan.None
            : run.Seams.Grants.Plan(new GrantPlanRequest(O, SettingLines.MemoryRoots(run.NewSettings), account.Sid, C,
                run.Machine));
        new GrantPreflight(run, _blocked).Print(grants);
        if (mode is InstallMode.RepairOnly or InstallMode.OpenOnly)
        {
            // the repair needs none of what the preflight checks; the next run checks it all again on the repaired service
            Text.SayNotes(_blocked);
            _blocked.Clear();
        }

        PathConflicts();
        LockHolder();
        return new UpgradeFacts(liveExe, liveDir, liveVersion, liveCli, liveBackupDir, journal, mode, grants, _blocked);
    }

    private InstallMode SwapMode(string journal)
    {
        var state = run.Seams.Reads.SwapJournal(O.BinRoot);
        var isPrivate = run.Existing.Any(l => l.StartsWith(Contracts.Security.SwapPipe.Setting, StringComparison.OrdinalIgnoreCase));
        if (state is SwapJournalState.Cut or SwapJournalState.Unreadable)
            return InstallMode.RepairOnly;
        if (state == SwapJournalState.Finished && (isPrivate || _facts.State != ServiceState.Running))
            return InstallMode.OpenOnly;
        if (state == SwapJournalState.None && isPrivate)
            _blocked.Add(
                $@"the service is registered for a swap-private start (Hub__Swap) with no swap journal: agents cannot reach it - remove that line from the Environment value of HKLM\{RegisteredService.Key}, run {C.Restart}, then run this again");
        if (state == SwapJournalState.Finished)
            Text.Say(Step, $"{journal} is left by a swap that finished: {C.Apply} removes it first");
        return O.SwitchesOnly ? InstallMode.SwitchesOnly : InstallMode.Upgrade;
    }

    private void Versions(string liveExe, string liveDir, string liveVersion, InstallMode mode)
    {
        var product = run.Machine.Files.ProductVersion(Path.Join(liveDir, "AgentsHub.Core.dll")) ?? "unknown";
        if (O.SwitchesOnly)
        {
            Text.Say(Step, $"mode: switches only - no build; the installed version {liveVersion} ({product}) stays");
            if (O.Given.Version is not null)
                _blocked.Add(
                    $"{C.Flag("Version")} does not go with {C.Flag("Enable")} or {C.Flag("Disable")}: upgrade first, turn switches on in a run of their own");
            // the probe runs the build, which writes under <DataDir>\preflight: under apply only; a repair skips it
            if (mode is not (InstallMode.RepairOnly or InstallMode.OpenOnly))
                Text.Say(Step,
                    $"{C.Apply} first asks the installed build for the preflight verb (a child on a file of its own in {O.DataDir}\\preflight\\<id>\\, removed after); a build without it ends the run, nothing changed");
            return;
        }

        var dirty = run.Inputs.Checkout.DirtyCount;
        Text.Say(Step, $"installed: {liveVersion} ({product}), image {liveExe}");
        Text.Say(Step, $"to install: {O.Version} from {O.Repo}" + (dirty > 0
            ? string.Create(CultureInfo.InvariantCulture,
                $" - NOTE: {dirty} uncommitted change(s) in the checkout are built under that name")
            : ""));
        if (!run.Inputs.Checkout.DotnetOnPath)
            _blocked.Add("dotnet is not on PATH: the build cannot be published");
        if (!run.Inputs.Checkout.PnpmOnPath)
            _blocked.Add("pnpm is not on PATH: the site cannot be built (corepack enable, or install pnpm)");
        Text.Say(Step, string.Create(CultureInfo.InvariantCulture,
            $"site: built from {O.Repo}\\web into <version>\\wwwroot (a failed web build ends the run, nothing stopped); served on 127.0.0.1:{HubLines.SitePort} after the open, probed there (GET /healthz)"));
    }

    private void ServiceLines(string? accountSid, InstallMode mode, string journal)
    {
        var startMode = StartModeNames[_facts.StartMode];
        var problem = service.StartModeProblem();
        var keeps = _facts.StartMode == ServiceStartMode.Automatic ? "the swap sets delayed automatic" : "kept as it is";
        var note = problem is null ? "" : $" - note: {problem}; {keeps}";
        Text.Say(Step, $"service: {State}, start mode {startMode}{note}, account {_facts.StartName} ({accountSid})");
        if (_facts.StartMode == ServiceStartMode.Disabled)
            _blocked.Add(
                $"service {RegisteredService.Name} is disabled: somebody turned it off; enable it first (sc.exe config {RegisteredService.Name} start= delayed-auto)");
        if (mode == InstallMode.OpenOnly)
            Text.Say(Step,
                $"OPEN ONLY: {journal} is committed but the service is {(run.Existing.Any(l => l.StartsWith(Contracts.Security.SwapPipe.Setting, StringComparison.OrdinalIgnoreCase)) ? "still swap-private" : State)}. {C.Apply} now only opens the committed version: registers it as published, starts it, checks the agents' pipe, and ends (exit 1); run again after it to upgrade");
        else if (mode == InstallMode.RepairOnly)
            Text.Say(Step,
                $"REPAIR ONLY: {journal} is there - an earlier run was cut inside the swap. {C.Apply} now only puts back the stopped snapshot it names (unless the registration rules out that the new build ran) and the registration it names, starts it and ends (exit 1); run again after it to upgrade");
        else if (_facts.State != ServiceState.Running)
            _blocked.Add(
                $"service {RegisteredService.Name} is {State}: the backup needs the running hub; start it ({C.Restart})");
        if (SettingLines.ValueOf(run.Existing, "Hub__OwnerSid") is { Length: > 0 } owner &&
            !string.Equals(owner, O.OwnerSid, StringComparison.OrdinalIgnoreCase))
            _blocked.Add(
                $"this user ({O.OwnerSid}) is not the hub's owner ({owner}): run as the user whose agents call the hub");
    }

    /// <summary>Returns the registered backup directory.</summary>
    private string? Space(string liveDir)
    {
        var files = run.Machine.Files;
        var dbPath = SettingLines.ValueOf(run.Existing, "Hub__DataPath");
        var dbSize = dbPath is null ? 0 : DatabaseSize(dbPath);
        Text.Say(Step, string.Create(CultureInfo.InvariantCulture, $"database: {dbPath}, {dbSize:N0} bytes with its -wal and -shm"));
        var swapFree = files.FreeBytes(O.DataDir);
        Text.Say(Step, string.Create(CultureInfo.InvariantCulture,
            $"swap copies: {O.DataDir}, {swapFree:N0} bytes free, {4 * dbSize:N0} needed (4 x the database)"));
        if (swapFree < 4 * dbSize)
            _blocked.Add(string.Create(CultureInfo.InvariantCulture,
                $"not enough free space on the drive of {O.DataDir} for the swap's copies of the database (4 x {dbSize} bytes)"));
        var liveBackupDir = SettingLines.ValueOf(run.Existing, "Hub__BackupDir") is { Length: > 0 } registered
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(registered))
            : null;
        if (liveBackupDir is null)
            _blocked.Add("the installed service has no Hub__BackupDir (backups are off): no verified backup can be made");
        else if (files.Stat(liveBackupDir) is not { IsDirectory: true })
            _blocked.Add($"the backup directory {liveBackupDir} does not exist");
        else
        {
            var free = files.FreeBytes(liveBackupDir);
            var need = (2 * dbSize) + BackupSpare;
            Text.Say(Step, string.Create(CultureInfo.InvariantCulture,
                $"backups: {liveBackupDir}, {free:N0} bytes free, {need:N0} needed for two copies"));
            if (free < need)
                _blocked.Add($"not enough free space in {liveBackupDir} for the backup");
        }

        if (!O.SwitchesOnly)
        {
            var liveSize = DirectorySize(liveDir);
            var binFree = files.FreeBytes(O.BinRoot);
            Text.Say(Step, string.Create(CultureInfo.InvariantCulture,
                $"binaries: {O.BinRoot}, {binFree:N0} bytes free, {2 * liveSize:N0} needed (twice the installed build)"));
            if (binFree < 2 * liveSize)
                _blocked.Add($"not enough free space in {O.BinRoot} for the new build");
        }

        return liveBackupDir;
    }

    private string? Cli(string liveDir)
    {
        var cli = CliTrust.Beside(run.Machine.Files, liveDir);
        if (cli is null)
            _blocked.Add($"no aghub.exe beside the installed service ({liveDir}\\cli): the backup cannot be asked for");
        else if (CliTrust.Refusal(run.Machine, cli, O.BinRoot) is { } refusal)
            _blocked.Add($"the CLI for the backup may not run elevated: {refusal}");
        return cli;
    }

    private void Switches()
    {
        var before = HubSwitches.Enabled(run.Existing);
        var after = HubSwitches.Enabled(run.NewSettings);
        Text.Say(Step, $"switches: on now: {Names(before)}; on after this run: {Names(after)}");
        if (HubSwitches.Problem([.. after]) is { } problem)
            _blocked.Add($"the hub would refuse to start: {problem}");
    }

    private static string Names(IReadOnlyList<string> on)
    {
        return on.Count == 0 ? "none" : string.Join(", ", on);
    }

    /// <summary>An upgrade never moves the data or the backups.</summary>
    private void PathConflicts()
    {
        var registeredData = SettingLines.ValueOf(run.Existing, "Hub__DataPath") is { Length: > 0 } dataPath
            ? Path.GetDirectoryName(Path.GetDirectoryName(dataPath))
            : null;
        var registeredBackup = SettingLines.ValueOf(run.Existing, "Hub__BackupDir");
        (string Name, string? Given, string? Registered)[] pairs =
        [
            ("BackupDir", O.Given.BackupDir is null ? null : O.BackupDir, registeredBackup),
            ("DataDir", O.Given.DataDir is null ? null : O.DataDir, registeredData),
        ];
        foreach (var (name, given, registered) in pairs)
            if (given is { Length: > 0 } && registered is { Length: > 0 } &&
                !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(given)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(registered)), StringComparison.OrdinalIgnoreCase))
                _blocked.Add(
                    $"{C.Flag(name)} {given} is not the installed service's {registered}: an upgrade never moves it (leave the parameter out)");
    }

    private void LockHolder()
    {
        var path = InstallLock.PathIn(O.DataDir);
        var holder = new InstallLock(run.Machine).Holder(path);
        if (holder is { Alive: true })
            _blocked.Add(string.Create(CultureInfo.InvariantCulture,
                $"another install run holds {path} (process {holder.ProcessId}, started {holder.Started} UTC)"));
        else if (holder is not null)
            Text.Say(Step, string.Create(CultureInfo.InvariantCulture,
                $"{path} is left by a run that ended (process {holder.ProcessId}): {C.Apply} takes it over"));
    }

    private long DatabaseSize(string dbPath)
    {
        var files = run.Machine.Files;
        var dir = Path.GetDirectoryName(dbPath) ?? "";
        var leaf = Path.GetFileName(dbPath);
        if (files.Stat(dir) is not { IsDirectory: true })
            return 0;
        return files.List(dir)
            .Where(p => Path.GetFileName(p).StartsWith(leaf, StringComparison.OrdinalIgnoreCase))
            .Select(files.Stat)
            .Where(f => f is { IsDirectory: false })
            .Sum(f => f?.Length ?? 0);
    }

    private long DirectorySize(string dir)
    {
        var files = run.Machine.Files;
        long sum = 0;
        foreach (var path in files.List(dir))
            sum += files.Stat(path) switch
            {
                { IsDirectory: true, IsReparsePoint: false } => DirectorySize(path),
                { IsDirectory: false } file => file.Length,
                _ => 0,
            };
        return sum;
    }
}
