using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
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
        try
        {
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

        if (_o.RemoveData && LayoutRefusal(environment) is { } notTheHubs)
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
            return _o.Apply ? await ApplyAsync(log, select, backupDir, outside, ct).ConfigureAwait(false) : DryRun(log, select, outside);
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            _out.Add($"FAILED step '{_step}': {StepFailure.Message(e)}");
            return new VerbRun(VerbRun.Remains, [.. _out]);
        }
    }

    private VerbRun DryRun(InstallLog log, Func<GrantRow, bool> select, string? outside)
    {
        _step = "dry run";
        if (Machine.Services.Query(Service) is not null)
            _out.Add($"would stop and delete the service {Service}");
        _out.Add($"would remove the event log source {RegisteredService.EventSource} and the junction {CurrentLinkPath}");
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
        _out.Add($@"the database is not restored or rolled back by {_commands.Self}: docs\operations.md, Restore");
        _out.Add($"dry run: nothing was changed. Apply: add {_commands.Apply}");
        return new VerbRun(VerbRun.Clean, [.. _out]);
    }

    private async Task<VerbRun> ApplyAsync(InstallLog log, Func<GrantRow, bool> select, string? backupDir, string? outside,
        CancellationToken ct)
    {
        _step = "service";
        if (Machine.Services.Query(Service) is not null)
        {
            await new HubService(Machine).StopAsync(ct).ConfigureAwait(false);
            Machine.Services.Delete(Service);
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
        {
            _out.Add($"FAILED step '{_step}': {refused}");
            return new VerbRun(VerbRun.Remains, [.. _out]);
        }

        if (_o.RemoveData)
            RemoveData(hold.Data, backupDir, outside);
        return Verify(outside);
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
        // by SID; once the user is gone (a run after the reboot), by the folder named after it
        var removal = user is null ? accounts.DeleteProfileFolder(account) : accounts.DeleteProfile(user.Sid);
        if (removal == ProfileRemoval.Removed)
            _out.Add($"profile of {account} removed");
        else if (removal == ProfileRemoval.HiveLoaded)
            _remains.Add($"profile of {account} (its registry hive is still loaded): reboot, then run {_commands.Self} again with {_commands.Flag("RemoveAccount")}");

        _step = "user";
        if (user is null)
            return null;
        accounts.Delete(account);
        _out.Add($"account {account} removed");
        return null;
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

    /// <summary>
    ///     Null when <c>&lt;DataDir&gt;</c> has the installer's layout, so a mistyped <c>--data-dir</c> never deletes a folder of
    ///     the user's.
    /// </summary>
    private string? LayoutRefusal(IReadOnlyList<string> environment)
    {
        if (Machine.Files.Stat(_dataDir) is null)
            // nothing to delete: a re-run after the data went, whose registration may be gone too
            return null;
        var dataPath = SettingLines.ValueOf(environment, "Hub__DataPath");
        var registered = dataPath is { Length: > 0 } ? HubLines.DataDirOf(GrantPaths.Full(dataPath)) : null;
        if (registered is not null && GrantPaths.Same(registered, _dataDir))
            return null;
        var files = Machine.Files;
        return files.Stat(Path.Join(_dataDir, "bin")) is { IsDirectory: true } && files.Stat(Path.Join(_dataDir, "data")) is { IsDirectory: true }
            ? null
            : $"{_dataDir} does not hold the installer's layout (the registered database's directory's parent, or bin\\ and data\\): {_commands.Flag("RemoveData")} deletes no other directory";
    }

    /// <summary>Copies outside <c>&lt;DataDir&gt;</c> outlive the database on purpose.</summary>
    private void RemoveData(bool held, string? backupDir, string? outside)
    {
        if (!held && Machine.Files.Stat(_dataDir) is not null)
        {
            _step = "data";
            Machine.Files.DeleteTree(_dataDir);
            _out.Add($"data {_dataDir} removed");
        }

        if (outside is not null && Machine.Files.Stat(outside) is not null)
            _out.Add($"backups in {outside} NOT removed (outside {_dataDir}): delete that directory yourself once the copies are not needed");
        else if (backupDir is null)
            _out.Add($"a backup directory outside {_dataDir}, if {_commands.InstallFlag("BackupDir")} named one, is NOT removed");
    }

    private VerbRun Verify(string? outside)
    {
        _step = "verify";
        var account = _o.Account;
        if (Machine.Services.Query(Service) is not null)
            _remains.Add($"service {Service} (marked for deletion: close the Services console and other handles to it, or reboot)");
        var userLeft = Machine.Accounts.Find(account) is not null;
        var dataLeft = Machine.Files.Stat(_dataDir) is not null;
        if (_o.RemoveAccount && userLeft)
            _remains.Add($"account {account}");
        if (_o.RemoveData && dataLeft)
            _remains.Add($"data {_dataDir}");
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
