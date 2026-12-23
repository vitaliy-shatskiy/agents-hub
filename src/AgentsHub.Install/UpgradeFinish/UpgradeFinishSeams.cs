using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.UpgradeFinish;

/// <summary>What the applied upgrade takes besides the plan and the port.</summary>
/// <param name="Places">The directories no grant goes on: the guard of the owner's grant made again after the reclose.</param>
/// <param name="CloseDataDir">Closes <c>&lt;DataDir&gt;</c> as a first install does; its reset wipes every entry below. Null when done.</param>
public sealed record UpgradeFinishSeams(UpgradeSeams Upgrade, GrantPlaces Places, Func<string?> CloseDataDir)
{
    /// <summary>The data directory's close is the first install's own.</summary>
    public static UpgradeFinishSeams Of(UpgradeSeams upgrade, GrantPlaces places, InstallMachine machine, ResolvedOptions options)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(options);
        return new UpgradeFinishSeams(upgrade, places, () => DirectoryClose.RecloseData(machine, options));
    }
}
