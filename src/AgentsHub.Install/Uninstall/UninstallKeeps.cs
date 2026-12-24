using AgentsHub.Contracts;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Uninstall;

/// <summary>What an uninstall leaves because nobody asked for its removal, and how to remove it: said by the dry run and the run alike.</summary>
internal sealed class UninstallKeeps
{
    private const string Cli = "aghub";
    private const string UserDirName = "AgentsHub";

    private readonly CommandNames _commands;
    private readonly string _dataDir;
    private readonly string? _installedCli;
    private readonly InstallMachine _machine;
    private readonly GrantPlaces _places;
    private readonly UninstallOptions _o;

    /// <summary>Made before the service goes: its registration names the installed version.</summary>
    public UninstallKeeps(GrantGuard guard, CommandNames commands, UninstallOptions options, string dataDir)
    {
        _machine = guard.Machine;
        _places = guard.Places;
        _commands = commands;
        _o = options;
        _dataDir = dataDir;
        _installedCli = Path.GetDirectoryName(RegisteredService.Read(_machine).Facts?.ImagePath) is { } version
            ? Path.Join(version, "cli", Cli + ".exe")
            : null;
    }

    public IReadOnlyList<string> DryRun()
    {
        var (what, flags) = Asked();
        return [.. what is null ? [] : new[] { $"would keep {what}; to remove that too: add {flags}" }, .. UserFiles()];
    }

    /// <summary>What is still there after the run.</summary>
    public IReadOnlyList<string> Applied()
    {
        var (what, flags) = Asked();
        return [.. what is null ? [] : new[] { $"to remove {what} too: {Again()} {flags} {_commands.Apply}" }, .. UserFiles()];
    }

    private (string? What, string Flags) Asked()
    {
        List<(string What, string Flag)> kept = [];
        if (!_o.RemoveAccount && _machine.Accounts.Find(_o.Account) is not null)
            kept.Add(($"account {_o.Account}", _commands.Flag("RemoveAccount")));
        if (!_o.RemoveData && _machine.Files.Stat(_dataDir) is not null)
            kept.Add(($"data {_dataDir}", _commands.Flag("RemoveData")));
        return (kept.Count == 0 ? null : string.Join(" and ", kept.Select(k => k.What)), string.Join(' ', kept.Select(k => k.Flag)));
    }

    /// <summary>The run took <c>aghub</c> off <c>Path</c> and the registration away: the full path, and each value that is not the default.</summary>
    private string Again()
    {
        var command = _commands.Uninstall;
        if (_installedCli is { } exe && command.StartsWith(Cli + " ", StringComparison.Ordinal) && _machine.Files.Stat(exe) is not null)
            command = (exe.Contains(' ', StringComparison.Ordinal) ? $"& \"{exe}\"" : exe) + command[Cli.Length..];
        List<(string Name, string Value)> named = [];
        if (!string.Equals(_o.Account, new InstallOptions().Account, StringComparison.OrdinalIgnoreCase))
            named.Add(("Account", _o.Account));
        if (!GrantPaths.Same(_dataDir, GrantPaths.Full(_o.DefaultDataDir)))
            named.Add(("DataDir", _dataDir));
        if (!IsDefaultUserDir(_o.QueueDir, "queue"))
            named.Add(("QueueDir", GrantPaths.Full(_o.QueueDir)));
        if (_o.HookJournalDir is { } journal && !IsDefaultUserDir(journal, HookRunJournal.DirectoryName))
            named.Add(("HookJournalDir", GrantPaths.Full(journal)));
        return string.Concat([command, .. named.Select(n => $" {_commands.Flag(n.Name)} \"{n.Value}\"")]);
    }

    /// <summary>In this user's <c>AppData\Local</c>. One moved elsewhere counts as not the default: the command then names a directory it need not.</summary>
    private bool IsDefaultUserDir(string dir, string name)
    {
        return _places.ProfileRoots.Any(p => GrantPaths.Same(GrantPaths.Full(dir), Path.Join(p, "AppData", "Local", UserDirName, name)));
    }

    /// <summary>The owner's own <c>%LOCALAPPDATA%\AgentsHub</c>, else the queue directory a configuration named.</summary>
    private IEnumerable<string> UserFiles()
    {
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(_o.QueueDir));
        var dir = parent is not null && string.Equals(Path.GetFileName(parent), UserDirName, StringComparison.OrdinalIgnoreCase) ? parent : _o.QueueDir;
        if (_machine.Files.Stat(dir) is not null)
            yield return $"{dir} stays (your own queue, hook journal, caches and project list): delete it yourself if you want it gone";
    }
}
