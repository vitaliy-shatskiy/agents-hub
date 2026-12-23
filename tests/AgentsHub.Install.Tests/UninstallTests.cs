using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Grants;
using AgentsHub.Install.Tests.Fakes.Plan;
using static AgentsHub.Install.Tests.Fakes.Uninstall.UninstallWorld;

namespace AgentsHub.Install.Tests;

/// <summary>The uninstall on the fake machine, and the dry runs over the golden live install log.</summary>
public sealed class UninstallTests
{
    private const string Service = RegisteredService.Name;

    private static readonly Dictionary<string, Func<Task>> Rows = new(StringComparer.Ordinal)
    {
        ["a dry run names what it would remove and changes nothing"] = DryRunChangesNothingAsync,
        ["the dry run with keep-flip-grants over the live log equals the golden"] = KeepFlipDryRunEqualsGoldenAsync,
        ["still flipped: the golden refusal, nothing stopped"] = StillFlippedRefusesBeforeAnythingAsync,
        ["the hub cannot say: refused too"] = HubUnsureRefusesAsync,
        ["keep-flip-grants: flips and the reads they need stay, account and data held"] = KeepFlipGrantsHoldsAsync,
        ["a record left keeps the account and the data"] = RecordLeftHoldsAccountAndDataAsync,
        ["apply: stop, delete, source, link, exactly the logged grants"] = ApplyRemovesWhatWasInstalledAsync,
        ["a re-run after the apply changes nothing"] = ApplyRerunChangesNothingAsync,
        ["remove-account: queue, hook journal, rights, profile, user in that order"] = RemoveAccountInOrderAsync,
        ["a profile Windows holds until a restart: done, the Windows command named, the user goes"] = HeldProfileNamesTheWindowsCommandAsync,
        ["the profiles earlier uninstalls left go by their folder"] = EarlierProfilesGoByFolderAsync,
        ["a missing hook journal directory is skipped"] = MissingHookJournalSkippedAsync,
        ["remove-data deletes DataDir; backups outside stay, named"] = RemoveDataKeepsOutsideBackupsAsync,
        ["a remove-data re-run, the registration gone too, is harmless"] = RemoveDataRerunHarmlessAsync,
        ["without remove-data nothing of the data or the versions goes"] = DataKeptWithoutTheOptionAsync,
        ["a service still listed after its delete remains"] = MarkedForDeletionRemainsAsync,
        ["a flip row whose directory is gone is kept and named, the read row goes"] = GoneFlipRowKeptAsync,
        ["remove-data on a directory without the installer's layout: refused, nothing deleted"] = RemoveDataRefusesForeignDirectoryAsync,
        ["remove-data with the database registered outside a data folder: refused, nothing deleted"] = RemoveDataRefusesDatabaseOutsideDataAsync,
        ["default deny: an unreadable install log blocks, nothing changed"] = UnreadableLogBlocksAsync,
        ["default deny: an unreadable registration blocks, nothing changed"] = UnreadableRegistrationBlocksAsync,
    };

    public static TheoryData<string> RowNames => new(Rows.Keys);

    [Theory]
    [MemberData(nameof(RowNames))]
    public async Task EveryUninstallCase_Holds(string row)
    {
        Assert.True(Rows.TryGetValue(row, out var check), row);
        await check();
    }

    /// <summary>The run's exit, its lines named when it differs.</summary>
    private static void Exit(int expected, VerbRun run)
    {
        Assert.True(run.Exit == expected, $"exit {run.Exit}: {string.Join(" | ", run.Lines)}");
    }

    private static async Task DryRunChangesNothingAsync()
    {
        var w = Installed();
        var run = await w.RunAsync(Options(removeAccount: true, removeData: true));
        Exit(VerbRun.Clean, run);
        Assert.Empty(w.RunWrites);
        Assert.Empty(w.Asked); // no flip grant recorded: the hub is not asked
        Assert.Subset(run.Lines.ToHashSet(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal)
        {
            $"would stop and delete the service {Service}",
            $"would remove the event log source {RegisteredService.EventSource} and the junction {Current}",
            $"would remove the hub account's read grant ((OI)(CI)R) from {GrantWorld.Root1}",
            $"would remove the account {AccountName}, its rights, its profile and its access to {Queue}",
            $"would remove the account's read grant on the hook journal directory {HookJournal}; the directory and its journal stay",
            $"would delete {DataDir}; the backups in {OutsideBackup} stay",
        });
        Assert.Equal("dry run: nothing was changed. Apply: add -Apply", run.Lines[^1]);
    }

    private static async Task KeepFlipDryRunEqualsGoldenAsync()
    {
        var w = LiveLog(out _);
        var run = await w.RunAsync(Options(keepFlipGrants: true));
        Exit(VerbRun.Clean, run);
        Assert.Equal(GoldenMachine.Golden(@"dry-run\uninstall-service.keep-flip-grants.txt"), run.Lines.Select(GoldenMachine.Redact), StringComparer.Ordinal);
        Assert.Empty(w.RunWrites);
        Assert.Empty(w.Asked);
    }

    private static async Task StillFlippedRefusesBeforeAnythingAsync()
    {
        var w = LiveLog(out _);
        var golden = GoldenMachine.Golden(@"dry-run\uninstall-service.txt");
        var dry = await w.RunAsync(Options(), 3);
        Exit(VerbRun.Remains, dry);
        // the blocked lines are sorted by the real directory names the redaction replaced: compared as a set
        Assert.Equal(golden.Take(golden.Count - 1).Order(StringComparer.Ordinal),
            dry.Lines.Take(dry.Lines.Count - 1).Select(GoldenMachine.Redact).Order(StringComparer.Ordinal));
        Assert.Equal(golden[^1], dry.Lines[^1]);

        var apply = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true), 3);
        Exit(VerbRun.Remains, apply);
        Assert.Equal(dry.Lines, apply.Lines);
        Assert.Empty(w.RunWrites);
        Assert.Equal(ServiceState.Running, w.Fake.Services.Query(Service)?.State);
    }

    private static async Task HubUnsureRefusesAsync()
    {
        var w = LiveLog(out _);
        var run = await w.RunAsync(Options(apply: true), 2);
        Exit(VerbRun.Remains, run);
        Assert.Equal(16, run.Lines.Count(l => l.StartsWith("blocked: the hub could not say whether", StringComparison.Ordinal)));
        Assert.Empty(w.RunWrites);
    }

    private static async Task KeepFlipGrantsHoldsAsync()
    {
        var w = LiveLog(out var rows);
        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, keepFlipGrants: true, apply: true));
        Exit(VerbRun.Remains, run);
        Assert.Empty(w.Asked);
        // the 16 flips and the 16 read grants on a flipped directory or above stay with their records; 8 reads go
        Assert.Equal(32, w.Grants.LogRows().Count);
        Assert.Equal(8, w.Writes("acl revoke").Count);
        Assert.Equal(40, rows.Count);
        Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: account {AccountName} kept", StringComparison.Ordinal));
        Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: data {DataDir} kept", StringComparison.Ordinal));
        Assert.Equal(16, run.Lines.Count(l => l.StartsWith("REMAINS: flip grant on [", StringComparison.Ordinal)));
        Assert.Empty(w.Writes("account", "acl remove-all", "file delete-tree"));
        Assert.Equal(["service stop AgentsHub", "service delete AgentsHub", "eventlog delete AgentsHub.Core", $"link delete {Current}"],
            w.Writes("service", "eventlog", "link"));
    }

    private static async Task RecordLeftHoldsAccountAndDataAsync()
    {
        var w = Installed();
        w.Fake.Log.Fail($"acl revoke {GrantWorld.Root1} {GrantWorld.Account} Allow 0x120089 ObjectInherit, ContainerInherit");
        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));
        Exit(VerbRun.Remains, run);
        Assert.Contains(run.Lines, l => l.StartsWith($"REMAINS: grant on {GrantWorld.Root1} (injected failure", StringComparison.Ordinal));
        Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: account {AccountName} kept: {GrantWorld.LogPath} still records 1 grant(s)", StringComparison.Ordinal));
        Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: data {DataDir} kept: it holds {GrantWorld.LogPath}", StringComparison.Ordinal));
        Assert.NotNull(w.Fake.Accounts.Find(AccountName));
        Assert.NotNull(w.Fake.Files.Stat(GrantWorld.LogPath));
        Assert.Empty(w.Writes("account", "file delete-tree"));
    }

    private static async Task ApplyRemovesWhatWasInstalledAsync()
    {
        var w = Installed(InsideBackup);
        var run = await w.RunAsync(Options(apply: true));
        Exit(VerbRun.Clean, run);
        Assert.Equal(["service stop AgentsHub", "service delete AgentsHub", "eventlog delete AgentsHub.Core", $"link delete {Current}"],
            w.Writes("service", "eventlog", "link"));
        var revokes = w.Writes("acl revoke");
        Assert.Equal(3, revokes.Count);
        Assert.True(w.RunWrites.ToList().IndexOf(revokes[0]) > w.RunWrites.ToList().IndexOf($"link delete {Current}"));
        Assert.Null(w.Fake.Files.Stat(GrantWorld.LogPath));
        Assert.NotNull(w.Fake.Files.Stat(Database));
        Assert.NotNull(w.Fake.Files.Stat(Image));
        Assert.NotNull(w.Fake.Accounts.Find(AccountName));
        Assert.Empty(w.Writes("account", "acl remove-all", "file delete-tree"));
        Assert.Equal($"uninstalled: service {Service}; kept: account {AccountName}, data {DataDir}", run.Lines[^1]);
    }

    private static async Task ApplyRerunChangesNothingAsync()
    {
        var w = Installed(InsideBackup);
        var run = await w.RunAsync(Options(apply: true));
        var again = await w.RunAsync(Options(apply: true));
        Exit(VerbRun.Clean, again);
        Assert.Empty(w.RunWrites);
        Assert.Equal(run.Lines[^1], again.Lines[^1]);
    }

    private static async Task RemoveAccountInOrderAsync()
    {
        var w = Installed();
        var run = await w.RunAsync(Options(removeAccount: true, apply: true));
        Exit(VerbRun.Clean, run);
        var sid = GrantWorld.Account;
        Assert.Equal(
        [
            $"acl remove-all {Queue} {sid}", $"acl remove-all {HookJournal} {sid}", $"account remove-rights {sid}", $"account delete-profile {sid}",
            $"account delete {AccountName}",
        ], w.Writes("acl remove-all", "account"));
        Assert.True(w.RunWrites.ToList().IndexOf($"acl remove-all {Queue} {sid}") > w.RunWrites.ToList().FindLastIndex(c => c.StartsWith("acl revoke", StringComparison.Ordinal)));
        Assert.Null(w.Fake.Accounts.Find(AccountName));
        Assert.False(w.Fake.Accounts.HasProfile(sid));
        Assert.NotNull(w.Fake.Files.Stat(Path.Join(HookJournal, HookJournalGrant.FileName)));
        Assert.Equal($"uninstalled: service {Service}; kept: data {DataDir}, backups {OutsideBackup}", run.Lines[^1]);
    }

    [Fact]
    public async Task Uninstall_PathHoldsEntry_OnlyThatEntryRemoved()
    {
        var w = Installed();
        SetPath(w, $@"%SystemRoot%;{Cli.ToUpperInvariant()}\;C:\a;");

        var dry = await w.RunAsync(Options());
        Exit(VerbRun.Clean, dry);
        Assert.Contains($"would remove {Cli} from the machine Path", dry.Lines, StringComparer.Ordinal);
        Assert.Empty(w.RunWrites);

        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));

        Exit(VerbRun.Clean, run);
        Assert.Equal(new RegistryText(RegistryTextKind.Expandable, @"%SystemRoot%;C:\a;"), w.Fake.Registry.ReadText(MachineEnvironment.Key, "Path"));
        Assert.Contains($"{Cli} removed from the machine Path", run.Lines, StringComparer.Ordinal);
        var writes = w.RunWrites.ToList();
        var path = writes.FindIndex(c => c.StartsWith($"registry write {MachineEnvironment.Key} Path", StringComparison.Ordinal));
        Assert.True(path >= 0 && path < writes.IndexOf($"service delete {Service}") && path < writes.IndexOf($"link delete {Current}") && path < writes.IndexOf($"file delete-tree {DataDir}"));
    }

    [Theory]
    [InlineData("write")]
    [InlineData("read")]
    [InlineData("kind")]
    public async Task Uninstall_PathCannotBeCleaned_RemainsAndDataStays(string failure)
    {
        var w = Installed();
        SetPath(w, $@"C:\a;{Cli}");
        if (string.Equals(failure, "kind", StringComparison.Ordinal))
            w.Fake.Registry.Set(MachineEnvironment.Key, "Path", new[] { Cli });
        else
            w.Fake.Log.Fail(string.Equals(failure, "read", StringComparison.Ordinal)
                ? $"registry read {MachineEnvironment.Key} Path"
                : $@"registry write {MachineEnvironment.Key} Path Expandable C:\a");

        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));

        Exit(VerbRun.Remains, run);
        Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: {Cli} on the machine Path (", StringComparison.Ordinal));
        Assert.NotNull(w.Fake.Files.Stat(DataDir));
        Assert.Empty(w.Writes("file delete-tree"));
        Assert.Null(w.Fake.Accounts.Find(AccountName));
    }

    /// <summary>A run cut here is found again: the registration still names the data directory.</summary>
    [Fact]
    public async Task Uninstall_ServiceNotDeleted_EntryIsOffAndTheRunSaysSo()
    {
        var w = Installed();
        SetPath(w, $@"C:\a;{Cli}");
        w.Fake.Log.Fail($"service delete {Service}");

        var run = await w.RunAsync(Options(apply: true));

        Exit(VerbRun.Remains, run);
        Assert.Equal(new RegistryText(RegistryTextKind.Expandable, @"C:\a"), w.Fake.Registry.ReadText(MachineEnvironment.Key, "Path"));
        Assert.Contains($@"REMAINS: service {Service}, registered but no longer on the machine Path: run this script again with {Cli}\aghub.exe", run.Lines, StringComparer.Ordinal);
        Assert.StartsWith("FAILED step 'service'", run.Lines[^1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DataDir, "run this script again;")]
    [InlineData(@"E:\other", $"run this script again with -DataDir \"{DataDir}\";")]
    public async Task Uninstall_PathCannotBeCleaned_TheNextRunIsToldADirectoryThatIsNotTheDefault(string defaultDir, string says)
    {
        var w = Installed();
        w.Fake.Registry.Set(MachineEnvironment.Key, "Path", new[] { Cli });

        var run = await w.RunAsync(Options(apply: true) with { DefaultDataDir = defaultDir });

        Assert.Contains(says, Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: {Cli} on the machine Path (", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("failed")]
    public async Task Uninstall_PathCannotBeCleanedAndTheAccountStepEndsTheRun_PathStillNamed(string kind)
    {
        var w = Installed();
        w.Fake.Registry.Set(MachineEnvironment.Key, "Path", new[] { Cli });
        if (string.Equals(kind, "refused", StringComparison.Ordinal))
            w.Fake.Accounts.Add(new LocalAccount(AccountName, GrantWorld.Account, "somebody", true, false));
        else
            w.Fake.Log.Fail($"account delete {AccountName}");

        var run = await w.RunAsync(Options(removeAccount: true, apply: true));

        Exit(VerbRun.Remains, run);
        Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: {Cli} on the machine Path (", StringComparison.Ordinal));
        Assert.StartsWith("FAILED step '", run.Lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Uninstall_PathWithoutEntry_NotNamedNotWritten()
    {
        var w = Installed();
        SetPath(w, @"C:\a");

        var dry = await w.RunAsync(Options());
        var run = await w.RunAsync(Options(apply: true));

        Assert.DoesNotContain(dry.Lines.Concat(run.Lines), l => l.Contains("machine Path", StringComparison.Ordinal));
        Assert.Empty(w.Writes("registry"));
    }

    private const string Cli = Current + @"\cli";

    private static void SetPath(Fakes.Uninstall.UninstallWorld w, string text)
    {
        w.Fake.Registry.Set(MachineEnvironment.Key, "Path", new RegistryText(RegistryTextKind.Expandable, text));
    }

    /// <summary>An account the installer did not make is not removed, nothing of it touched.</summary>
    [Theory]
    [InlineData("description")]
    [InlineData("administrator")]
    [InlineData("current user")]
    public async Task RemoveAccount_NotTheInstallersAccount_NotRemoved(string kind)
    {
        var (account, why) = kind switch
        {
            "description" => (new LocalAccount(AccountName, GrantWorld.Account, "somebody", true, false), "is not a hub account"),
            "administrator" => (new LocalAccount(AccountName, GrantWorld.Account, HubAccountDescription, true, true),
                "is a member of Administrators: not removed"),
            _ => (new LocalAccount(AccountName, GrantWorld.Owner, HubAccountDescription, true, false), "is the current user"),
        };
        var w = Installed();
        w.Fake.Accounts.Add(account);
        var run = await w.RunAsync(Options(removeAccount: true, apply: true));
        Exit(VerbRun.Remains, run);
        Assert.StartsWith($"FAILED step 'account': account {AccountName} {why}", run.Lines[^1], StringComparison.Ordinal);
        Assert.Empty(w.Writes("account", "acl remove-all"));
    }

    private static async Task HeldProfileNamesTheWindowsCommandAsync()
    {
        var w = Installed();
        w.Fake.Accounts.AddProfile(GrantWorld.Account, true);
        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));
        Exit(VerbRun.Clean, run);
        // no command of the hub: with the data gone there is none after the restart
        Assert.Contains($"profile of {AccountName} kept: Windows holds it until the next restart; after the restart, in an administrator PowerShell: " +
                        $"Get-CimInstance Win32_UserProfile -Filter \"SID='{GrantWorld.Account}'\" | Remove-CimInstance", run.Lines, StringComparer.Ordinal);
        Assert.Contains($"account delete {AccountName}", w.RunWrites, StringComparer.Ordinal);
    }

    private static async Task EarlierProfilesGoByFolderAsync()
    {
        const string earlier = "S-1-5-21-1-2-3-900", someone = "S-1-5-21-1-2-3-901";
        var w = Installed();
        w.Fake.Accounts.AddProfile(GrantWorld.Account, true);
        w.Fake.Accounts.AddProfile(earlier, true);
        w.Fake.Accounts.AddProfile(someone, false, "someone");
        var run = await w.RunAsync(Options(removeAccount: true, apply: true));
        Assert.Contains(run.Lines, l => l.Contains($"-Filter \"SID='{GrantWorld.Account}' OR SID='{earlier}'\"", StringComparison.Ordinal));
        // after the restart, when the user is gone too
        w.Fake.Accounts.AddProfile(GrantWorld.Account, false);
        w.Fake.Accounts.AddProfile(earlier, false);
        var again = await w.RunAsync(Options(removeAccount: true, apply: true));
        Exit(VerbRun.Clean, again);
        Assert.Equal([$"account delete-profile {GrantWorld.Account}", $"account delete-profile {earlier}"], w.RunWrites);
        Assert.Contains($"profile of {AccountName} removed", again.Lines, StringComparer.Ordinal);
        Assert.True(w.Fake.Accounts.HasProfile(someone));
    }

    [Fact]
    public async Task RemoveAccount_WindowsRefusesAnEarlierProfile_NamedAndTheRestGoes()
    {
        const string earlier = "S-1-5-21-1-2-3-900";
        var w = Installed();
        w.Fake.Accounts.AddProfile(earlier, false);
        w.Fake.Log.Fail($"account delete-profile {earlier}");

        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));

        Exit(VerbRun.Remains, run);
        Assert.Contains($"REMAINS: profile of {AccountName} (injected failure: account delete-profile {earlier}): in an administrator PowerShell: " +
                        $"Get-CimInstance Win32_UserProfile -Filter \"SID='{earlier}'\" | Remove-CimInstance", run.Lines, StringComparer.Ordinal);
        Assert.False(w.Fake.Accounts.HasProfile(GrantWorld.Account));
        Assert.Null(w.Fake.Accounts.Find(AccountName));
        Assert.Null(w.Fake.Files.Stat(DataDir));
        Assert.DoesNotContain(run.Lines, l => l.StartsWith("FAILED", StringComparison.Ordinal));
    }

    private static async Task MissingHookJournalSkippedAsync()
    {
        var w = Installed();
        w.Fake.Files.DeleteTree(HookJournal);
        var run = await w.RunAsync(Options(removeAccount: true, apply: true));
        Exit(VerbRun.Clean, run);
        Assert.Equal([$"acl remove-all {Queue} {GrantWorld.Account}"], w.Writes("acl remove-all"));
    }

    private static async Task RemoveDataKeepsOutsideBackupsAsync()
    {
        var w = Installed();
        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));
        Exit(VerbRun.Clean, run);
        Assert.Equal([$"file delete-tree {DataDir}"], w.Writes("file delete-tree"));
        Assert.Null(w.Fake.Files.Stat(DataDir));
        Assert.NotNull(w.Fake.Files.Stat(Path.Join(OutsideBackup, "hub-20261015-000000Z.db")));
        Assert.Contains($"backups in {OutsideBackup} NOT removed (outside {DataDir}): delete that directory yourself once the copies are not needed", run.Lines, StringComparer.Ordinal);
        Assert.Equal($"uninstalled: service {Service}; kept: backups {OutsideBackup}", run.Lines[^1]);
    }

    private static async Task RemoveDataRerunHarmlessAsync()
    {
        var w = Installed();
        await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));
        // on a real machine the service's key went with it: the re-run reads no registered database path
        w.Fake.Registry.Set(RegisteredService.Key, "Environment", Array.Empty<string>());
        var again = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));
        Exit(VerbRun.Clean, again);
        Assert.Empty(w.RunWrites);
        Assert.Equal($"uninstalled: service {Service}", again.Lines[^1]);
    }

    private static async Task DataKeptWithoutTheOptionAsync()
    {
        var w = Installed(InsideBackup);
        var run = await w.RunAsync(Options(removeAccount: true, apply: true));
        Exit(VerbRun.Clean, run);
        Assert.Empty(w.Writes("file delete-tree"));
        Assert.NotNull(w.Fake.Files.Stat(Path.Join(InsideBackup, "hub-20261015-000000Z.db")));
        Assert.Equal($"uninstalled: service {Service}; kept: data {DataDir}", run.Lines[^1]);
    }

    private static async Task MarkedForDeletionRemainsAsync()
    {
        var w = Installed();
        w.KeepListedAfterDelete();
        var run = await w.RunAsync(Options(apply: true));
        Exit(VerbRun.Remains, run);
        Assert.Equal($"REMAINS: service {Service} (marked for deletion: close the Services console and other handles to it, or reboot)", run.Lines[^1]);
    }

    private static async Task RemoveDataRefusesForeignDirectoryAsync()
    {
        var w = Installed();
        // a mistyped --data-dir naming a user's folder that happens to hold an install log
        const string documents = GrantWorld.Profile + @"\Documents";
        const string letter = documents + @"\letter.docx";
        w.Fake.Files.AddFile(letter, [1]);
        w.Fake.Files.AddFile(Path.Join(documents, InstallLog.FileName), System.Text.Encoding.UTF8.GetBytes(GrantWorld.LogJson()));
        var run = await w.RunAsync(Options(removeData: true, apply: true) with { DataDir = documents });
        Exit(VerbRun.Blocked, run);
        Assert.Empty(w.RunWrites);
        Assert.NotNull(w.Fake.Files.Stat(letter));
        Assert.Single(run.Lines, l => l.StartsWith($"blocked: {documents} does not hold the installer's layout", StringComparison.Ordinal));
    }

    private static async Task RemoveDataRefusesDatabaseOutsideDataAsync()
    {
        var w = Installed();
        // the registration's database lies straight in C:\Hub: its parent's parent is the drive, never the hub's directory
        const string database = @"C:\Hub\hub.db";
        w.Fake.Registry.Set(RegisteredService.Key, "Environment", new[] { $"Hub__DataPath={database}", "Hub__PipeName=agents-hub" });
        w.Fake.Files.AddFile(database, [1]);
        var run = await w.RunAsync(Options(removeData: true, apply: true) with { DataDir = @"C:\" });
        Exit(VerbRun.Blocked, run);
        Assert.Empty(w.RunWrites);
        Assert.NotNull(w.Fake.Files.Stat(database));
        Assert.Single(run.Lines, l => l.StartsWith(@"blocked: C:\ does not hold the installer's layout", StringComparison.Ordinal));
    }

    private static async Task GoneFlipRowKeptAsync()
    {
        var w = Installed();
        // a moved directory keeps its Modify entry: its record is the only trace of where the hub account can still write
        const string moved = GrantWorld.Profile + @"\.claude\projects\p9\memory";
        w.Grants.WriteLog(GrantWorld.LogJson(GrantWorld.Row(GrantWorld.Root0, GrantWorld.Account, "directory", "read", "(OI)(CI)R"),
            GrantWorld.Row(moved, GrantWorld.Account, "directory", "modify", "(OI)(CI)M")));
        var run = await w.RunAsync(Options(apply: true));
        Exit(VerbRun.Remains, run);
        Assert.Equal([moved], w.Grants.LogRows().Select(r => (string)r!["path"]!), StringComparer.Ordinal);
        Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: grant on {moved} (a flip grant whose directory is gone", StringComparison.Ordinal));
    }

    private static async Task UnreadableLogBlocksAsync()
    {
        var w = Installed();
        w.Grants.WriteLog("not an install log");
        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));
        Exit(VerbRun.Blocked, run);
        Assert.StartsWith($"blocked: the service's registration or the install log in {DataDir} cannot be read", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.Empty(w.RunWrites);
    }

    private static async Task UnreadableRegistrationBlocksAsync()
    {
        var w = Installed();
        w.Fake.Log.Fail($"registry read {RegisteredService.Key} Environment");
        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));
        Exit(VerbRun.Blocked, run);
        Assert.EndsWith("; nothing was changed", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.Empty(w.RunWrites);
    }
}
