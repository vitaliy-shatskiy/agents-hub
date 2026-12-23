using System.Globalization;
using System.Text;
using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Retention;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Tests.Fakes.Publish;

namespace AgentsHub.Install.Tests.Fakes.FirstInstall;

/// <summary>
///     A machine with no hub service, ready for an applied first install. <c>found</c> adds what an earlier install or a
///     keeping uninstall left: the hub account without rights, the data directory with its database, the queue with the
///     account's own entry. The plan comes from the real planners, as the verb makes it.
/// </summary>
internal sealed class FirstInstallWorld
{
    public const string Profile = @"C:\Users\owner";
    public const string DataDir = @"C:\ProgramData\AgentsHub";
    public const string Journal = DataDir + @"\install\first-install.json";
    public const string QueueDir = Profile + @"\AppData\Local\AgentsHub\queue";
    public const string HookJournalDir = Profile + @"\AppData\Local\AgentsHub\hook-journal";
    public const string BackupDir = @"D:\AgentsHubBackup";
    public const string Root = Profile + @"\.claude\projects\p0\memory";
    public const string Config = @"C:\cfg\hub.json";
    public const string Version = "5e6f7a8b";
    public const string Database = DataDir + @"\data\hub.db";
    public const string OwnerSid = FakeAccounts.MachineDomain + "-1001";
    public const string FoundSid = FakeAccounts.MachineDomain + "-1050";
    public const string Container = "S-1-15-2-1-2-3-4-5-6-7";
    public const string Users = "S-1-5-32-545";
    public const int Full = 0x1F01FF;

    public const string NewSid = FakeAccounts.MachineDomain + "-1100";

    /// <summary>Must equal the planner's own description.</summary>
    private const string HubAccountDescription = "Agents Hub service account";

    private const string LocalSystem = "S-1-5-18";
    private const string Administrators = "S-1-5-32-544";
    private const AceInheritance Both = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;

    /// <summary>Everything the run may touch lies below one of them.</summary>
    public static readonly string[] Roots = [@"C:\ProgramData", @"D:\", Profile];

    /// <summary>Directories and the journal whose access lists a run reads or writes.</summary>
    private static readonly string[] Made =
    [
        DataDir, DataDir + @"\install", DataDir + @"\data", DataDir + @"\secrets", DataDir + @"\bin", BackupDir,
        Profile + @"\AppData\Local\AgentsHub", QueueDir, HookJournalDir, DataDir + @"\bin\" + Version, Journal,
    ];

    public FirstInstallWorld(bool found = false)
    {
        Found = found;
        _ = new FakeBuild(Fake);
        // the fake gives a new directory no access list, so what Windows would inherit is arranged ahead
        foreach (var made in Made)
            Fake.AccessControl.Set(made, Inheriting());
        Dir(@"C:\ProgramData");
        Fake.Files.AddDirectory(@"D:\");
        Dir(Profile, OwnerSid);
        Dir(Profile + @"\AppData\Local", OwnerSid);
        Dir(Root, OwnerSid);
        Fake.Files.AddFile(Config, Encoding.UTF8.GetBytes(
            $$"""{ "Memory": { "Roots": [ { "Path": "{{Root.Replace(@"\", @"\\", StringComparison.Ordinal)}}", "Org": "Personal" } ] } }"""));
        if (found)
            ArrangeFound();
        Fake.Pipes.Serve("agents-hub", new PipeServerFacts(AccountSid, 4000));
        Site = new FakeSiteProbe(Fake.Log);
        CliPath = new FakeCliPathCheck(Fake.Log);
    }

    public bool Found { get; }

    public FakeMachine Fake { get; } = new();

    public InstallMachine Machine => Fake.Machine;

    public FakeSiteProbe Site { get; }

    public FakeCliPathCheck CliPath { get; }

    public string AccountSid => Found ? FoundSid : NewSid;

    public GrantPlaces Places { get; } = new(
        [Profile, @"C:\Users\Public", @"C:\Windows", @"C:\ProgramData", @"C:\Program Files", @"C:\Program Files (x86)"],
        [@"C:\Users", Profile]);

    /// <summary>SYSTEM and Administrators Full, inherited.</summary>
    public static SecurityFacts Inheriting()
    {
        return new SecurityFacts(Administrators, false,
            [Allow(LocalSystem, Full, Both | AceInheritance.Inherited), Allow(Administrators, Full, Both | AceInheritance.Inherited)], "O:BA");
    }

    public static AccessEntry Allow(string sid, int mask, AceInheritance inheritance = Both)
    {
        return new AccessEntry(sid, AceKind.Allow, mask, inheritance);
    }

    /// <summary>On this fresh machine, with no bin\ yet.</summary>
    public InstallPlan Plan()
    {
        var options = new InstallOptions { Apply = true, ConfigFile = Config, BackupDir = BackupDir, Version = Version, Repo = FakeBuild.Repo };
        var inputs = new PlanInputs(options, new InstallDefaults(DataDir, QueueDir, HookJournalDir),
            new CheckoutFacts(FakeBuild.Repo, Version, 0, true, true), OwnerSid, GoldenMachine.PowerShellCommands);
        var seams = new PlanSeams(new GrantPlannerAdapter(Machine, Places, Container, [Users]),
            new RetentionPreview(new BinRetention(Machine)), new FakePlanReads());
        var outcome = InstallPlanner.Plan(inputs, Machine, seams);
        return outcome is Planned planned
            ? planned.Plan
            : throw new InvalidOperationException($"the world's plan did not hold:\n{string.Join('\n', outcome.Lines)}");
    }

    public FirstInstallRequest Request(InstallPlan plan)
    {
        return new FirstInstallRequest(plan, Journal, new PublishTools(FakeBuild.Dotnet, FakeBuild.Pnpm), FakeBuild.VsInstaller,
            FakeBuild.SearchPath, Places, Container, [Users], Site, CliPath, GoldenMachine.PowerShellCommands, () => "0123456789abcdef0123456789abcdef");
    }

    public Task<FirstInstallOutcome> RunAsync(InstallPlan plan, CancellationToken ct)
    {
        return new FirstInstaller(Machine).RunAsync(Request(plan), ct);
    }

    /// <summary>Everything a run may change, read through the port.</summary>
    public IReadOnlyList<string> Snapshot()
    {
        List<string> lines = [];
        foreach (var root in Roots)
            Walk(root, lines);
        var account = Machine.Accounts.Find("aghub");
        lines.Add(account is null ? "account aghub: none" : $"account aghub: {account.Sid} {account.Description}");
        lines.Add($"rights {AccountSid}: {string.Join(",", Machine.Accounts.Rights(AccountSid))}");
        lines.Add($"service: {Machine.Services.Query(RegisteredService.Name)}");
        lines.Add($"event source: {Machine.EventLog.SourceExists(RegisteredService.EventSource)}");
        lines.Add($"current: {Machine.Links.Read(Path.Join(DataDir, "bin", "current"))}");
        return lines;
    }

    /// <summary>
    ///     What Windows does when an entry inherits again, which the fake leaves to the test: every unprotected entry takes its
    ///     own entries plus what its parent passes down.
    /// </summary>
    public void Propagate(string path)
    {
        if (Fake.AccessControl.Read(path) is not { Protected: false } facts || Fake.Files.Stat(path) is not { } entry)
            return;
        var parent = Path.GetDirectoryName(path) is { } dir ? Fake.AccessControl.Read(dir)?.Dacl ?? [] : [];
        var passes = entry.IsDirectory ? AceInheritance.ContainerInherit : AceInheritance.ObjectInherit;
        var own = (facts.Dacl ?? []).Where(e => !e.Inheritance.HasFlag(AceInheritance.Inherited));
        var passed = parent.Where(e => e.Inheritance.HasFlag(passes))
            .Select(e => e with { Inheritance = (entry.IsDirectory ? e.Inheritance & Both : AceInheritance.None) | AceInheritance.Inherited });
        Fake.AccessControl.Set(path, facts with { Dacl = [.. own, .. passed] });
        if (entry is { IsDirectory: true, IsReparsePoint: false })
            foreach (var child in Fake.Files.List(path))
                Propagate(child);
    }

    private void Walk(string path, List<string> lines)
    {
        var facts = Machine.Files.Stat(path);
        if (facts is null)
            return;
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"entry {path} {(facts.IsDirectory ? "dir" : facts.Length)}"));
        if (Machine.AccessControl.Read(path) is { } acl)
            lines.Add($"acl {path} {acl.Owner} {acl.Protected} {string.Join("; ", (acl.Dacl ?? []).Select(FakeAccessControl.Describe))}");
        if (facts.IsDirectory)
            foreach (var child in Machine.Files.List(path))
                Walk(child, lines);
    }

    private void ArrangeFound()
    {
        Fake.Accounts.Add(new LocalAccount("aghub", FoundSid, HubAccountDescription, true, false));
        Dir(DataDir);
        Dir(Path.Join(DataDir, "data"));
        Fake.Files.AddFile(Database, new byte[64]);
        // owned by the account and protected: closing the directory resets the owner and the protection
        Fake.AccessControl.Set(Database, new SecurityFacts(FoundSid, true, [Allow(FoundSid, Full, AceInheritance.None), Allow(Administrators, Full, AceInheritance.None)], "O:BA"));
        Dir(QueueDir, OwnerSid, [Allow(OwnerSid, GrantSpec.ModifyMask), Allow(FoundSid, GrantSpec.ReadExecuteMask)]);
    }

    private void Dir(string path, string owner = Administrators, AccessEntry[]? dacl = null)
    {
        Fake.Files.AddDirectory(path);
        Fake.AccessControl.Set(path, new SecurityFacts(owner, false, dacl ?? [.. Inheriting().Dacl ?? []], "O:BA"));
    }
}
