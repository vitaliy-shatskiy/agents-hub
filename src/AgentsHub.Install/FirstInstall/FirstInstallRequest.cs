using AgentsHub.Install.Grants;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Publish;

namespace AgentsHub.Install.FirstInstall;

/// <summary>What an applied first install takes besides the machine.</summary>
/// <param name="JournalPath"><c>%ProgramData%\AgentsHub\install\first-install.json</c>, inside the default data directory: the undo empties a data directory the run made around it and deletes the journal and its directories last.</param>
/// <param name="Tools">Null only when the plan's source is a package.</param>
/// <param name="SearchPath">This process's PATH, for the hook exe's publish.</param>
/// <param name="GitContainerSid">git's AppContainer SID (<see cref="RepoGrants.ContainerName" />).</param>
/// <param name="AccountGroups">The local groups a new hub account is a member of, whose entries count as its own read.</param>
/// <param name="Commands">How the grant step's lines name the options.</param>
/// <param name="NewId">The id of a <c>current.new-</c> link (32 hex digits; a new GUID unless a test gives one).</param>
public sealed record FirstInstallRequest(
    InstallPlan Plan,
    string JournalPath,
    PublishTools? Tools,
    string VsInstallerDir,
    string? SearchPath,
    GrantPlaces Places,
    string GitContainerSid,
    IReadOnlyList<string> AccountGroups,
    ISiteProbe Site,
    ICliPathCheck CliPath,
    CommandNames Commands,
    Func<string>? NewId = null);
