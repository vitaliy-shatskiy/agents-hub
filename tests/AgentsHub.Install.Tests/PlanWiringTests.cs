using System.Text.RegularExpressions;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Retention;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Plan;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The golden upgrade dry run on the real grant planner and bin retention instead of the plan's fakes.
/// </summary>
public sealed partial class PlanWiringTests
{
    private const string ContainerSid = "S-1-15-2-1-2-3-4-5-6-7";
    private const string System = "S-1-5-18";
    private const string Administrators = "S-1-5-32-544";
    private const int Full = 0x1F01FF;
    private const string GitExe = @"C:\Program Files\Git\cmd\git.exe";
    private const string EcoFolder = @"C:\ProgramData\PowerMode";
    private const AceInheritance Both = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;

    [Fact]
    public void DryRun_RealGrantPlannerAndRetention_EqualsGolden()
    {
        var golden = new GoldenMachine();

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(), golden.Fake.Machine, Wired(golden));

        Assert.IsType<Planned>(outcome);
        Assert.Equal(
            string.Join('\n', GoldenMachine.Golden(@"dry-run\install-service.upgrade.txt").Select(GoldenMachine.Mask)),
            string.Join('\n', outcome.Lines.Select(GoldenMachine.Redact)));
        Assert.Empty(golden.Fake.Log.Writes);
    }

    [Fact]
    public void Plan_RootWithoutOrg_BlockedOnce()
    {
        var golden = new GoldenMachine();
        golden.Fake.Registry.Set(RegisteredService.Key, "Environment",
            golden.Environment.Where(l => !l.StartsWith("Memory__Roots__0__Org=", StringComparison.Ordinal)).ToArray());

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(), golden.Fake.Machine, Wired(golden));

        Assert.IsType<Blocked>(outcome);
        Assert.Single(outcome.Lines, l => string.Equals(l,
            "blocked: memory root 0 has no Org: the hub refuses to start with Memory on", StringComparison.Ordinal));
    }

    [Fact]
    public void Plan_FirstInstallWithoutBin_OwnerBinGrantPlannedAfterPublish_NotBlocked()
    {
        // the publish makes <DataDir>\bin before the grants, so a first install never finds it
        var fake = new FakeMachine();
        var places = GrantPlaces.Read(fake.Machine, new MachineFolders(GoldenMachine.Profile, @"C:\Windows",
            @"C:\ProgramData", @"C:\Program Files", @"C:\Program Files (x86)"));
        var seams = new PlanSeams(new GrantPlannerAdapter(fake.Machine, places, ContainerSid, []), new FakeRetentionPreview(),
            new FakePlanReads());

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(new InstallOptions { EcoFlagPath = "", GitPath = "" }), fake.Machine,
            seams);

        var planned = outcome as Planned;
        Assert.True(planned is not null, string.Join('\n', outcome.Lines));
        Assert.Contains(
            $@"[4 rights] grant read and execute to the owner's user: icacls.exe ""{GoldenMachine.DataDir}\bin"" /grant ""*{GoldenMachine.OwnerSid}:(OI)(CI)RX"" /Q   # D183: aghub runs non-elevated; never on {GoldenMachine.DataDir} itself, data\, secrets\ or the backups; logged like the others",
            planned.Lines, StringComparer.Ordinal);
        Assert.DoesNotContain(planned.Lines, l => l.Contains("the owner's grant on", StringComparison.Ordinal));
        Assert.Empty(fake.Log.Writes);
    }

    /// <summary>The real seams on the golden machine, with every grant readable as the golden run found it.</summary>
    private static PlanSeams Wired(GoldenMachine golden)
    {
        var fake = golden.Fake;
        var account = GoldenMachine.AccountSid;
        var places = GrantPlaces.Read(fake.Machine, new MachineFolders(GoldenMachine.Profile, @"C:\Windows",
            @"C:\ProgramData", @"C:\Program Files", @"C:\Program Files (x86)"));
        var roots = Values(golden, RootPath()).ToList();
        foreach (var root in roots)
            Closed(fake, root, GrantSpec.Tree.EntryFor(account));
        var org = Path.Join(roots[1], "org");
        fake.Files.AddReparsePoint(org);
        fake.Links.Set(new LinkFacts(org, LinkKind.Junction, roots[0]));
        fake.Links.SetFinalPath(org, roots[0]);
        foreach (var repo in Values(golden, RepoPath()))
        {
            Closed(fake, repo, GrantSpec.Tree.EntryFor(account));
            Closed(fake, Path.Join(repo, ".git"), GrantSpec.TreeExecute.EntryFor(ContainerSid));
        }

        Closed(fake, Path.Join(GoldenMachine.Profile, @".claude\agent-usage"), GrantSpec.Files.EntryFor(account));
        Closed(fake, Path.Join(GoldenMachine.DataDir, "bin"), GrantSpec.TreeExecute.EntryFor(GoldenMachine.OwnerSid));
        fake.AccessControl.Set(EcoFolder, new SecurityFacts(Administrators, true,
        [
            GrantSpec.TreeModify.EntryFor(GoldenMachine.OwnerSid), Allow(System), Allow(Administrators),
            GrantSpec.Tree.EntryFor(account),
        ], "O:BA"));
        fake.Files.AddFile(GitExe, [1]);
        for (var dir = GitExe; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            Closed(fake, dir);
        var planner = new GrantPlannerAdapter(fake.Machine, places, ContainerSid, []);
        return new PlanSeams(planner, new RetentionPreview(new BinRetention(fake.Machine)), golden.Reads);
    }

    private static IEnumerable<string> Values(GoldenMachine golden, Regex line)
    {
        return golden.Environment.Select(l => line.Match(l)).Where(m => m.Success).Select(m => m.Groups["dir"].Value);
    }

    /// <summary>SYSTEM and Administrators Full by inheritance, plus the given entries.</summary>
    private static void Closed(FakeMachine fake, string path, params AccessEntry[] own)
    {
        if (fake.Files.Stat(path) is null)
            fake.Files.AddDirectory(path);
        fake.AccessControl.Set(path, new SecurityFacts(Administrators, false,
            [Allow(System, AceInheritance.Inherited), Allow(Administrators, AceInheritance.Inherited), .. own], "O:BA"));
    }

    private static AccessEntry Allow(string sid, AceInheritance extra = AceInheritance.None)
    {
        return new AccessEntry(sid, AceKind.Allow, Full, Both | extra);
    }

    [GeneratedRegex(@"^Memory__Roots__\d+__Path=(?<dir>.+)$", RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex RootPath();

    [GeneratedRegex(@"^Memory__Roots__\d+__RepoPath=(?<dir>.+)$", RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex RepoPath();
}
