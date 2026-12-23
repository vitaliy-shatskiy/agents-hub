using System.Text.Json.Nodes;
using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Grants;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Tests.Fakes.Upgrade;
using AgentsHub.Install.Uninstall;
using AgentsHub.Install.Upgrade;
using AgentsHub.TestSupport;

namespace AgentsHub.Install.Tests.Fakes.Uninstall;

/// <summary>A machine as an install leaves it, for the uninstall.</summary>
internal sealed class UninstallWorld
{
    public const string AccountName = "aghub";
    public const string HubAccountDescription = "Agents Hub service account";
    public const string DataDir = GrantWorld.DataDir;
    public const string Bin = DataDir + @"\bin";
    public const string Current = Bin + @"\current";
    public const string Database = DataDir + @"\data\hub.db";
    public const string OutsideBackup = @"D:\AgentsHubBackup";
    public const string InsideBackup = DataDir + @"\backup";
    public const string Queue = GrantWorld.Profile + @"\AppData\Local\AgentsHub\queue";
    public const string HookJournal = GrantWorld.Profile + @"\AppData\Local\AgentsHub\hook-journal";
    public const string Image = Bin + @"\v1\AgentsHub.Core.exe";

    private UninstallWorld(GrantWorld grants, string backupDir)
    {
        Grants = grants;
        var fake = Fake;
        fake.Services.Set(new ServiceFacts(RegisteredService.Name, ServiceState.Running, ServiceStartMode.Automatic, true, Image,
            @".\" + AccountName, 3000));
        fake.Registry.Set(RegisteredService.Key, "Environment",
            new[] { $"Hub__DataPath={Database}", $"Hub__BackupDir={backupDir}", "Hub__PipeName=agents-hub" });
        fake.EventLog.Add(RegisteredService.EventSource, "Application");
        fake.Accounts.Add(new LocalAccount(AccountName, GrantWorld.Account, HubAccountDescription, true, false));
        fake.Accounts.AddProfile(GrantWorld.Account, false);
        fake.Files.AddFile(Image, [1]);
        fake.Files.AddFile(Database, [1]);
        // the fake files keep no entry for the junction, only the fake links do
        fake.Links.Set(new LinkFacts(Current, LinkKind.Junction, Bin + @"\v1"));
        fake.Files.AddFile(Path.Join(backupDir, "hub-20261015-000000Z.db"), [1]);
        grants.Dir(Queue);
        grants.Dir(HookJournal);
        fake.Files.AddFile(Path.Join(HookJournal, HookJournalGrant.FileName), [1]);
    }

    private int _before;

    public GrantWorld Grants { get; }

    public FakeMachine Fake => Grants.Fake;

    public List<string> Asked { get; } = [];

    /// <summary>The owner's Ctrl+C, for a test that presses it.</summary>
    public CancellationToken Cancelled { get; set; }

    /// <summary>The PowerShell command words the golden files froze.</summary>
    public static CommandNames Commands => GoldenMachine.PowerShellCommands;

    /// <summary>The planner's read grants on two memory roots and the owner's bin\.</summary>
    public static UninstallWorld Installed(string backupDir = OutsideBackup)
    {
        var grants = new GrantWorld();
        GrantWorld.Applied(grants, GrantWorld.Options());
        return new UninstallWorld(grants, backupDir);
    }

    /// <summary>
    ///     The golden install log with its placeholders put back to <see cref="GoldenMachine" />'s values;
    ///     <see cref="GoldenMachine.Redact" /> turns a line back for the compare.
    /// </summary>
    public static UninstallWorld LiveLog(out IReadOnlyList<JsonNode?> rows)
    {
        var grants = new GrantWorld();
        var json = File.ReadAllText(GrantWorld.Golden("live", "install-log.json"))
            .Replace("<profile>", GoldenMachine.Profile.Replace(@"\", @"\\", StringComparison.Ordinal), StringComparison.Ordinal)
            .Replace("<account-sid>", GoldenMachine.AccountSid, StringComparison.Ordinal)
            .Replace("<owner-sid>", GoldenMachine.OwnerSid, StringComparison.Ordinal);
        rows = [.. JsonNode.Parse(json)!["grants"]!.AsArray().Select(r => r?.DeepClone())]; // the golden log has grants
        // one list per path: a flipped root holds its read row's entry and its Modify row's
        foreach (var path in rows.GroupBy(r => (string)r!["path"]!, StringComparer.OrdinalIgnoreCase))
            grants.Dir(path.Key, dacl: [.. path.Select(r => GrantSpec.Find((string)r!["spec"]!)!.EntryFor((string)r["sid"]!))]); // every golden spec is in the table
        grants.WriteLog(json);
        return new UninstallWorld(grants, OutsideBackup);
    }

    /// <summary>
    ///     A handle left open on the service keeps it listed after its delete. The fake removes a deleted service at once, so
    ///     it is listed again when the next grant revoke runs; that revoke fails and its row stays.
    /// </summary>
    public void KeepListedAfterDelete()
    {
        var service = Fake.Services.Query(RegisteredService.Name)! with { State = ServiceState.Stopped, ProcessId = null }; // arranged above
        Fake.Log.Fail($"acl revoke {Bin} {GrantWorld.Owner} Allow 0x1200A9 ObjectInherit, ContainerInherit", c =>
        {
            Fake.Services.Set(service);
            return new System.ComponentModel.Win32Exception(5, "access denied: " + c);
        });
    }

    public static UninstallOptions Options(bool removeAccount = false, bool removeData = false, bool keepFlipGrants = false, bool apply = false)
    {
        return new UninstallOptions(AccountName, DataDir, DataDir, Queue, HookJournal, removeAccount, removeData, keepFlipGrants, apply);
    }

    /// <summary>The hub's answer to <c>aghub memory flipped</c>: this exit for every directory.</summary>
    public FlipAsk Ask(int exit)
    {
        return (directory, _) =>
        {
            Asked.Add(directory);
            return Task.FromResult(new ProcessResult(exit, "", exit == 0 ? "" : "said no", false));
        };
    }

    public Task<VerbRun> RunAsync(UninstallOptions options, int flipExit = 0, CommandNames? commands = null)
    {
        _before = Fake.Log.Writes.Count;
        return FakeClockDrive.DriveAsync(() => HubUninstall.RunAsync(Grants.Guard, commands ?? Commands, Ask(flipExit), options, Cancelled),
            Fake.Time, SharingRetry.Poll, HubSimulator.MaxTicks);
    }

    public IReadOnlyList<string> RunWrites => [.. Fake.Log.Writes.Skip(_before)];

    public IReadOnlyList<string> Writes(params string[] prefixes)
    {
        return [.. RunWrites.Where(w => prefixes.Any(p => w.StartsWith(p, StringComparison.Ordinal)))];
    }
}
