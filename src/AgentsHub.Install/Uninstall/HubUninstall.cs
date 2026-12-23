using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.PathEntry;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Uninstall;

/// <summary>
///     <c>aghub install uninstall</c>. The install log, the registration and every flip grant's state are checked before
///     anything stops: unreadable exits 2, still flipped exits 1, both with nothing changed.
/// </summary>
public sealed class HubUninstall
{
    private const string Service = RegisteredService.Name;

    private readonly CommandNames _commands;
    private readonly string _dataDir;
    private readonly GrantGuard _guard;
    private readonly UninstallOptions _o;
    private readonly List<string> _out = [];
    private readonly List<string> _remains = [];
    private bool _dataKept;
    private bool _registeredOffPath;
    private string _step = "registration and install log";

    private HubUninstall(GrantGuard guard, CommandNames commands, UninstallOptions options)
    {
        _guard = guard;
        _commands = commands;
        _o = options;
        _dataDir = GrantPaths.Full(options.DataDir);
    }

    private InstallMachine Machine => _guard.Machine;

    private string CurrentLinkPath => Path.Join(_dataDir, "bin", CurrentLink.Name);

    private string CliDir => CurrentLink.CliIn(Path.Join(_dataDir, "bin"));

    public static Task<VerbRun> RunAsync(GrantGuard guard, CommandNames commands, FlipAsk ask, UninstallOptions options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(options);
        return new HubUninstall(guard, commands, options).RunAsync(ask, ct);
    }

    private async Task<VerbRun> RunAsync(FlipAsk ask, CancellationToken ct)
    {
        InstallLog log;
        string? backupDir;
        IReadOnlyList<string> environment;
        UninstallKeeps keeps;
        try
        {
            keeps = new UninstallKeeps(_guard, _commands, _o, _dataDir);
            // read before the service's key goes
            environment = RegisteredService.Read(Machine).Environment;
            backupDir = SettingLines.ValueOf(environment, "Hub__BackupDir") is { Length: > 0 } dir ? GrantPaths.Full(dir) : null;
            log = InstallLog.Read(Machine.Files, Path.Join(_dataDir, InstallLog.FileName));
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            return new VerbRun(VerbRun.Blocked,
                [$"blocked: the service's registration or the install log in {_dataDir} cannot be read ({StepFailure.Message(e)}); nothing was changed"]);
        }

        if (_o.RemoveData && DataDirRefusal.Of(_guard, _commands, _dataDir, environment) is { } notTheHubs)
            return VerbRun.Block(VerbRun.Blocked, notTheHubs);

        if (!_o.KeepFlipGrants)
        {
            // asked before the service stops: a flip grant goes only once the running hub proves its directory unflipped
            var stillFlipped = await FlipState.RecordRefusalsAsync(log, ask, null, null, ct).ConfigureAwait(false);
            if (stillFlipped.Count > 0)
                return new VerbRun(VerbRun.Remains,
                [
                    .. stillFlipped.Select(w => $"blocked: {w}"),
                    $"nothing was changed; or pass {_commands.Flag("KeepFlipGrants")} to leave every flip grant (and the grants it needs to be revoked later) and their records in place",
                ]);
        }

        var select = _o.KeepFlipGrants ? KeepFlipGrants.Filter(log) : _ => true;
        var outside = backupDir is not null && !GrantPaths.IsOrContains(_dataDir, backupDir) ? backupDir : null;
        try
        {
            return _o.Apply ? await ApplyAsync(log, select, keeps, backupDir, outside, ct).ConfigureAwait(false) : DryRun(log, select, keeps, outside);
        }
        catch (OperationCanceledException)
        {
            // not rethrown: the lines would be lost, and only the wait for the service's stop ends this way
            return Failed($"cancelled: the service {Service} may be stopped, nothing is removed yet; run {_commands.Self} again");
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            return Failed(StepFailure.Message(e));
        }
    }

    /// <summary>What remains is named here too: a run that ends early never reaches the verify.</summary>
    private VerbRun Failed(string reason)
    {
        if (_registeredOffPath)
            _remains.Add($@"service {Service}, registered but no longer on the machine Path: run {_commands.Self} again with {CliDir}\aghub.exe");
        return new VerbRun(VerbRun.Remains, [.. _out, .. _remains.Select(r => VerbRun.RemainsPrefix + r), $"FAILED step '{_step}': {reason}"]);
    }

    private VerbRun DryRun(InstallLog log, Func<GrantRow, bool> select, UninstallKeeps keeps, string? outside)
    {
        _step = "dry run";
        if (Machine.Services.Query(Service) is not null)
            _out.Add($"would stop and delete the service {Service}");
        _out.Add($"would remove the event log source {RegisteredService.EventSource} and the junction {CurrentLinkPath}");
        var onPath = new MachinePath(Machine.Registry).Find(CliDir);
        if (onPath.Problem is { } unread)
            _out.Add($"the machine Path cannot be read ({unread}): whether it holds {CliDir} is not known");
        else if (onPath.Held)
            _out.Add($"would remove {CliDir} from the machine Path");
        var would = GrantRemover.Remove(_guard, log, select, false, FlipRestore.Revoker(_guard)).Lines;
        if (_o.KeepFlipGrants && log.Rows.Any(FlipRecord.IsFlip))
            _out.AddRange(UninstallHold.Of(log, _commands, _o, _dataDir).Lines.Select(l => $"would hold ({_commands.Flag("KeepFlipGrants")}): {l}"));
        _out.AddRange(would.Count > 0 ? would : [$"no grant is recorded in {log.Path}"]);
        if (_o.RemoveAccount)
            _out.Add($"would remove the account {_o.Account}, its rights, its profile and its access to {_o.QueueDir}");
        if (_o.RemoveAccount && _o.HookJournalDir is { } journal)
            _out.Add($"would remove the account's read grant on the hook journal directory {journal}; the directory and its journal stay");
        if (_o.RemoveData)
            _out.Add($"would delete {_dataDir}{(outside is null ? "" : $"; the backups in {outside} stay")}");
        _out.AddRange(keeps.DryRun());
        _out.Add($@"the database is not restored or rolled back by {_commands.Self}: docs\operations.md, Restore");
        _out.Add($"dry run: nothing was changed. Apply: add {_commands.Apply}");
        return new VerbRun(VerbRun.Clean, [.. _out]);
    }

    private async Task<VerbRun> ApplyAsync(InstallLog log, Func<GrantRow, bool> select, UninstallKeeps keeps, string? backupDir,
        string? outside, CancellationToken ct)
    {
        _step = "service";
        var registered = Machine.Services.Query(Service) is not null;
        if (registered)
            await new HubService(Machine).StopAsync(ct).ConfigureAwait(false);
        // while the registration still names the data directory: a run cut after this one's delete would look in the default
        var offPath = RemoveFromPath(registered);
        if (registered)
        {
            Machine.Services.Delete(Service);
            _registeredOffPath = false;
            _out.Add($"service {Service} deleted");
        }

        _step = "event log source";
        if (Machine.EventLog.SourceExists(RegisteredService.EventSource))
            Machine.EventLog.DeleteSource(RegisteredService.EventSource);

        _step = "link to the installed version";
        RemoveCurrentLink();

        _step = "grants of the hub account";
        // a row that cannot be removed stays in the log and is named
        foreach (var line in GrantRemover.Remove(_guard, log, select, true, FlipRestore.Revoker(_guard)).Lines)
        {
            if (VerbRun.IsRemains(line))
                _remains.Add(line[VerbRun.RemainsPrefix.Length..]);
            else
                _out.Add(line);
        }

        // a record left in the log keeps the account (its SID is on those entries) and the data directory (it holds the log)
        var hold = UninstallHold.Of(log, _commands, _o, _dataDir);
        _remains.AddRange(hold.Lines);
        if (_o.RemoveAccount && !hold.Account && RemoveAccount() is { } refused)
            return Failed(refused);

        _dataKept = hold.Data || !offPath;
        if (_o.RemoveData)
            await RemoveDataAsync(backupDir, outside, ct).ConfigureAwait(false);
        _step = "verify";
        _out.AddRange(keeps.Applied());
        return Verify(outside);
    }

    /// <summary>
    ///     False when the entry may still be there: then <c>&lt;DataDir&gt;</c> stays, since any user could make the directory
    ///     again, and it would lie on the machine Path.
    /// </summary>
    private bool RemoveFromPath(bool registered)
    {
        var path = new MachinePath(Machine.Registry);
        var held = path.Find(CliDir).Held;
        if (path.Remove(CliDir) is { } problem)
        {
            _remains.Add($"{CliDir} on the machine Path ({problem}): remove that entry by hand, then run {_commands.Self} again{DataDirAgain()}; {_dataDir} stays until then");
            return false;
        }

        if (held)
            _out.Add($"{CliDir} removed from the machine Path");
        _registeredOffPath = held && registered;
        return true;
    }

    /// <summary>The next run finds no registration, so it takes the default directory unless told.</summary>
    private string DataDirAgain()
    {
        return GrantPaths.Same(_dataDir, GrantPaths.Full(_o.DefaultDataDir)) ? "" : $" with {_commands.Flag("DataDir")} \"{_dataDir}\"";
    }

    /// <summary>The version directories stay unless the data goes.</summary>
    private void RemoveCurrentLink()
    {
        var current = CurrentLinkPath;
        if (Machine.Links.Read(current) is { Kind: LinkKind.Junction })
            Machine.Links.Delete(current);
        else if (Machine.Files.Stat(current) is not null)
            throw new InvalidOperationException($"{current} is not a junction: remove it by hand");
    }

    /// <summary>Only an account the installer made; null when done, else why not.</summary>
    private string? RemoveAccount()
    {
        _step = "account";
        var accounts = Machine.Accounts;
        var account = _o.Account;
        var user = accounts.Find(account);
        if (user is not null)
        {
            if (string.Equals(user.Sid, Machine.Processes.Current().UserSid, StringComparison.OrdinalIgnoreCase))
                return $"account {account} is the current user";
            if (!string.Equals(user.Description, FirstInstallDryRun.AccountDescription, StringComparison.Ordinal))
                return $"account {account} is not a hub account (its description is not '{FirstInstallDryRun.AccountDescription}'): not removed";
            if (user.InAdministrators)
                return $"account {account} is a member of Administrators: not removed";
            RevokeAccess(user.Sid);
        }

        _step = "profile";
        RemoveProfiles(account, user?.Sid);

        _step = "user";
        if (user is null)
            return null;
        accounts.Delete(account);
        _out.Add($"account {account} removed");
        return null;
    }

    /// <summary>
    ///     This account's and those of earlier uninstalls. One Windows still holds is done as far as it goes, not REMAINS: every
    ///     service account's is held until a restart, and the line names a command of Windows, since no aghub is left by then.
    ///     One Windows refuses to delete is REMAINS, and the rest goes on: an old profile never keeps the hub installed.
    /// </summary>
    private void RemoveProfiles(string account, string? sid)
    {
        const string powerShell = "in an administrator PowerShell: ";
        var accounts = Machine.Accounts;
        var removed = false;
        List<string> held = [];
        foreach (var found in accounts.OrphanProfiles(account).Prepend(sid).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var removal = accounts.DeleteProfile(found);
                removed |= removal == ProfileRemoval.Removed;
                if (removal == ProfileRemoval.HiveLoaded)
                    held.Add(found);
            }
            catch (Exception e) when (PortFailure.Is(e))
            {
                _remains.Add($"profile of {account} ({StepFailure.Message(e)}): {powerShell}{RemoveProfileCommand([found])}");
            }
        }

        if (removed)
            _out.Add($"profile of {account} removed");
        if (held.Count > 0)
            _out.Add($"profile of {account} kept: Windows holds it until the next restart; after the restart, {powerShell}{RemoveProfileCommand(held)}");
    }

    private static string RemoveProfileCommand(IReadOnlyList<string> sids)
    {
        return $"Get-CimInstance Win32_UserProfile -Filter \"{string.Join(" OR ", sids.Select(s => $"SID='{s}'"))}\" | Remove-CimInstance";
    }

    /// <summary>The hook journal directory and its journal stay.</summary>
    private void RevokeAccess(string sid)
    {
        var files = Machine.Files;
        if (files.Stat(_o.QueueDir) is not null)
        {
            _step = "queue directory access";
            Machine.AccessControl.RemoveAll(_o.QueueDir, sid);
        }

        if (_o.HookJournalDir is { } journal && files.Stat(journal) is not null)
        {
            _step = "hook journal directory access";
            Machine.AccessControl.RemoveAll(journal, sid);
        }

        _step = "log on as a service right";
        Machine.Accounts.RemoveAllRights(sid);
    }

    /// <summary>Copies outside <c>&lt;DataDir&gt;</c> outlive the database on purpose.</summary>
    private async Task RemoveDataAsync(string? backupDir, string? outside, CancellationToken ct)
    {
        if (!_dataKept && Machine.Files.Stat(_dataDir) is not null)
        {
            _step = "data";
            await RemoveDataDirAsync(ct).ConfigureAwait(false);
        }

        if (outside is not null && Machine.Files.Stat(outside) is not null)
            _out.Add($"backups in {outside} NOT removed (outside {_dataDir}): delete that directory yourself once the copies are not needed");
        else if (backupDir is null)
            _out.Add($"a backup directory outside {_dataDir}, if {_commands.InstallFlag("BackupDir")} named one, is NOT removed");
    }

    /// <summary>
    ///     This command may run from <c>&lt;DataDir&gt;</c>: its own files wait beside it for the restart. Another program's stay,
    ///     and are tried again for a moment: a scanner, or the stopped service's last process, lets go by itself.
    /// </summary>
    private async Task RemoveDataDirAsync(CancellationToken ct)
    {
        List<string> aside = [];
        var deadline = Machine.Time.GetUtcNow() + SharingRetry.Limit;
        while (true)
        {
            var removal = Machine.Files.RemoveTree(_dataDir);
            // said now: the next try finds the tree without these files
            if (removal.Unscheduled is { } why)
                _remains.Add($"{removal.Aside} ({why}): delete that directory by hand once this command has ended");
            else if (removal.Aside is { } moved)
                aside.Add(moved);
            if (removal.Left.Count == 0)
                break;
            if (!await PollAgainAsync(deadline, ct).ConfigureAwait(false))
            {
                _remains.AddRange(removal.Left);
                break;
            }
        }

        var gone = Machine.Files.Stat(_dataDir) is null ? $"data {_dataDir} removed" : null;
        var waiting = aside.Count == 0 ? null : $"the files this command runs from are in {string.Join(", ", aside.Distinct(StringComparer.OrdinalIgnoreCase))} until the next restart, when Windows deletes them";
        if ((gone ?? waiting) is not null)
            _out.Add(string.Join("; ", new[] { gone, waiting }.OfType<string>()));
    }

    /// <summary>
    ///     False when the wait is over, by its deadline or the user: the service and the account are gone by now, so a cancel
    ///     still ends with every line.
    /// </summary>
    private async Task<bool> PollAgainAsync(DateTimeOffset deadline, CancellationToken ct)
    {
        if (Machine.Time.GetUtcNow() >= deadline)
            return false;
        try
        {
            await Task.Delay(SharingRetry.Poll, Machine.Time, ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private VerbRun Verify(string? outside)
    {
        var account = _o.Account;
        if (Machine.Services.Query(Service) is not null)
            _remains.Add($"service {Service} (marked for deletion: close the Services console and other handles to it, or reboot)");
        var userLeft = Machine.Accounts.Find(account) is not null;
        var dataLeft = Machine.Files.Stat(_dataDir) is not null;
        if (_o.RemoveAccount && userLeft)
            _remains.Add($"account {account}");
        // kept on purpose, its own line says why: deleted by hand, it would lose the log or lie on the machine Path
        if (_o.RemoveData && dataLeft && !_dataKept)
            _remains.Add($"data {_dataDir}: close what holds it, then delete that directory");
        if (_remains.Count > 0)
            return new VerbRun(VerbRun.Remains, [.. _out, .. _remains.Select(r => VerbRun.RemainsPrefix + r)]);

        List<string> kept = [];
        if (!_o.RemoveAccount && userLeft)
            kept.Add($"account {account}");
        if (!_o.RemoveData && dataLeft)
            kept.Add($"data {_dataDir}");
        if (outside is not null && Machine.Files.Stat(outside) is not null)
            kept.Add($"backups {outside}");
        _out.Add($"uninstalled: service {Service}{(kept.Count > 0 ? "; kept: " + string.Join(", ", kept) : "")}");
        return new VerbRun(VerbRun.Clean, [.. _out]);
    }
}
