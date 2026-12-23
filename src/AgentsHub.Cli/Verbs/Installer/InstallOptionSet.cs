using System.CommandLine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>
///     The options of <c>aghub install</c>. A path not given stays null (registered value or default); one given empty
///     removes its section.
/// </summary>
public sealed class InstallOptionSet
{
    private readonly Option<string> _account = InstallVerbs.Text("--account", "The hub account (default aghub)");
    private readonly Option<bool> _allowSchemaChange = InstallVerbs.Flag("--allow-schema-change", "Let the new build's migration change the schema, not only add to it");
    private readonly Option<string> _agentUsageSnapshot = InstallVerbs.Text("--agent-usage-snapshot", "The agent usage snapshot the hub account reads ('' removes it)");
    private readonly Option<string> _agentUsageTask = InstallVerbs.Text("--agent-usage-task", "The scheduled task that writes the snapshot");
    private readonly Option<bool> _apply = InstallVerbs.Flag("--apply", "Change the machine; without it a dry run prints every step and changes nothing");
    private readonly Option<string> _backupDir = InstallVerbs.Text("--backup-dir", "Where the hub keeps its verified copies (outside the data directory)");
    private readonly Option<string> _configFile = InstallVerbs.Text("--config-file", "A JSON file of settings (memory roots and the rest) that replaces the configured lines");
    private readonly Option<string> _dataDir = InstallVerbs.Text("--data-dir", @"The data directory (default %ProgramData%\AgentsHub, or the registered one)");

    private readonly Option<string[]> _disable = new("--disable")
    {
        Description = "Turn feature switches off (Graph, Memory, Search, Scheduling; a comma list)", AllowMultipleArgumentsPerToken = true,
    };

    private readonly Option<string> _ecoFlagPath = InstallVerbs.Text("--eco-flag-path", "The eco flag file the site reads ('' removes it)");

    private readonly Option<string[]> _enable = new("--enable")
    {
        Description = "Turn feature switches on (Graph, Memory, Search, Scheduling; a comma list): no build, the installed image restarts",
        AllowMultipleArgumentsPerToken = true,
    };

    private readonly Option<string> _gitPath = InstallVerbs.Text("--git-path", "The git.exe the hub runs in its container ('' removes it)");
    private readonly Option<string> _hookJournalDir = InstallVerbs.Text("--hook-journal-dir", "The hook journal directory the hub account reads");
    private readonly Option<bool> _noPath = InstallVerbs.Flag("--no-path", "Leave the machine Path as it is (a first install adds the directory of aghub; an upgrade never does)");
    private readonly Option<string> _queueDir = InstallVerbs.Text("--queue-dir", "The offline queue directory the hub account reads");
    private readonly Option<bool> _recloseDataDir = InstallVerbs.Flag("--reclose-data-dir", "Close the data directory again inside the swap's stopped window");
    private readonly Option<string> _repo = InstallVerbs.Text("--repo", "The checkout to build (default: the package this aghub lies in, else the checkout above it, else the one above the current directory)");
    private readonly Option<int?> _retain = new("--retain") { Description = "Versions kept besides current (default 2 on a first install, 1 after an upgrade)" };
    private readonly Option<string> _version = InstallVerbs.Text("--version", "The version directory name (default: the package's version, or the checkout's short HEAD)");

    public void AddTo(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        foreach (var option in (Option[])
                 [
                     _apply, _account, _dataDir, _queueDir, _hookJournalDir, _backupDir, _version, _repo, _configFile, _enable, _disable,
                     _recloseDataDir, _allowSchemaChange, _ecoFlagPath, _agentUsageSnapshot, _agentUsageTask, _gitPath, _retain, _noPath,
                 ])
            command.Options.Add(option);
    }

    public InstallOptions Read(ParseResult parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        return new InstallOptions
        {
            Account = parse.GetValue(_account) ?? "aghub", DataDir = parse.GetValue(_dataDir), QueueDir = parse.GetValue(_queueDir),
            HookJournalDir = parse.GetValue(_hookJournalDir), BackupDir = parse.GetValue(_backupDir), Version = parse.GetValue(_version),
            Repo = parse.GetValue(_repo), ConfigFile = parse.GetValue(_configFile), Enable = parse.GetValue(_enable) ?? [],
            Disable = parse.GetValue(_disable) ?? [], RecloseDataDir = parse.GetValue(_recloseDataDir),
            AllowSchemaChange = parse.GetValue(_allowSchemaChange), EcoFlagPath = parse.GetValue(_ecoFlagPath),
            AgentUsageSnapshot = parse.GetValue(_agentUsageSnapshot), AgentUsageTask = parse.GetValue(_agentUsageTask),
            GitPath = parse.GetValue(_gitPath), Retain = parse.GetValue(_retain), NoPath = parse.GetValue(_noPath), Apply = parse.GetValue(_apply),
        };
    }
}
