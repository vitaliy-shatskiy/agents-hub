using AgentsHub.Install.Machine;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Plan;

/// <summary>What a grant plan is made for.</summary>
/// <param name="AccountSid">The hub account's SID; <see cref="PlaceholderSid" /> when the account is not made yet.</param>
public sealed record GrantPlanRequest(
    ResolvedOptions Options,
    IReadOnlyList<MemoryRootSetting> Roots,
    string AccountSid,
    CommandNames Commands,
    InstallMachine Machine)
{
    /// <summary>Printed by a first-install plan for the account it has not made yet.</summary>
    public const string PlaceholderSid = "<the account's SID>";

    public bool AccountExists => !string.Equals(AccountSid, PlaceholderSid, StringComparison.Ordinal);
}
