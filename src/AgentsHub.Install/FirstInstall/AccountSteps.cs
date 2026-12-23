using AgentsHub.Install.Plan;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     The hub account and its LSA rights: it runs one service and may not log on at the console, through Remote
///     Desktop or from the network. A leftover account gets a new password, since nobody holds the old one.
/// </summary>
internal static class AccountSteps
{
    public static readonly string[] Rights =
        ["SeServiceLogonRight", "SeDenyInteractiveLogonRight", "SeDenyRemoteInteractiveLogonRight", "SeDenyNetworkLogonRight"];

    public static FirstInstallStep Account { get; } = new("account",
        run => [new JournalObject(ObjectKinds.Account, run.Options.Account, run.Machine.Accounts.Find(run.Options.Account) is not null)],
        (run, _) => Task.FromResult(MakeAccount(run)));

    public static FirstInstallStep AccountRights { get; } = new("account rights",
        run => [new JournalObject(ObjectKinds.Rights, run.AccountSid, true, run.AccountSid, run.Machine.Accounts.Rights(run.AccountSid))],
        (run, _) => Task.FromResult(GrantRights(run)));

    private static string? MakeAccount(FirstInstallRun run)
    {
        var accounts = run.Machine.Accounts;
        var name = run.Options.Account;
        var existing = accounts.Find(name);
        run.Password = AccountPassword.Create();
        if (existing is null)
        {
            run.Password.Pass(p => accounts.Create(name, FirstInstallDryRun.AccountDescription, p));
            run.Lines.Add($"account {name} created");
        }
        else
        {
            run.Password.Pass(p => accounts.ResetPassword(name, p));
            run.Lines.Add($"account {name} existed without the service: password reset");
        }

        if (accounts.Find(name) is not { } made)
            return $"account {name} is not found after it was made";
        run.AccountSid = made.Sid;
        return null;
    }

    private static string? GrantRights(FirstInstallRun run)
    {
        foreach (var right in Rights)
            run.Machine.Accounts.AddRight(run.AccountSid, right);
        return null;
    }
}
