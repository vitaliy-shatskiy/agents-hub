using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Uninstall;

/// <summary>
///     While the install log still holds a record, the uninstall keeps the account (its SID would stay orphaned on those
///     entries) and <c>&lt;DataDir&gt;</c> (which holds the log).
/// </summary>
internal sealed record UninstallHold(bool Account, bool Data, IReadOnlyList<string> Lines)
{
    public static UninstallHold Of(InstallLog log, CommandNames commands, UninstallOptions o, string dataDir)
    {
        var left = log.Rows.Count;
        if (left == 0)
            return new UninstallHold(false, false, []);
        List<string> lines =
        [
            .. log.Rows.Where(FlipRecord.IsFlip).Select(r =>
                $"flip grant on {PathData.Format(r.Path)} kept: reinstall the hub, then {commands.FlipRevoke} with that directory; " +
                $"an entry the revoke names as changed: {commands.RestoreAccess} with that entry, then {commands.FlipRevokeShort} again"),
        ];
        if (o.RemoveAccount)
            lines.Add($"account {o.Account} kept: {log.Path} still records {left} grant(s) of it; removed now, its SID would stay on those entries with no name - fix them, then run the uninstall again");
        if (o.RemoveData)
            lines.Add($"data {dataDir} kept: it holds {log.Path}, the record of {left} grant(s) still in place - fix them, then run the uninstall again");
        return new UninstallHold(o.RemoveAccount, o.RemoveData, lines);
    }
}
