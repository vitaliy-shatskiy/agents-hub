using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Tests.Fakes.Grants;
using static AgentsHub.Install.Tests.Fakes.Grants.GrantWorld;

namespace AgentsHub.Install.Tests;

/// <summary>The grants and the install log on the fake machine; removal is <see cref="GrantRemovalTests" />'s.</summary>
public sealed class GrantTests
{
    private static readonly Dictionary<string, Action> Rows = WithRefusals(new Dictionary<string, Action>(StringComparer.Ordinal)
    {
        ["refused: a configured path's parent"] = ConfiguredParentRefused,
        ["passes: a cloud-files placeholder is no link"] = CloudFilesPasses,
        ["read (OI)(CI)R on each root, nothing else"] = RootsGrantedReadOnly,
        ["missing root: no grant, no access call"] = MissingRootUntouched,
        ["readable already: present, not logged"] = PresentNotLogged,
        ["own inherited entry does not count"] = OwnInheritedNotCounted,
        ["Org Personal in any case is a personal root"] = PersonalOrgAnyCase,
        ["links: covered, outside blocks, unresolvable noted"] = LinksInsideRoots,
        ["link search capped blocks"] = LinkSearchCapped,
        ["logged pending, granted, read back, then applied"] = ApplyOrder,
        ["no read-back, never applied"] = NoReadBackStaysPending,
        ["guard again: a junction planted after the plan"] = JunctionPlantedAfterPlan,
        ["deny entry named, left alone"] = DenyEntryLeftAlone,
        ["no plan carries a write right"] = NoWriteRight,
        ["agent usage (OI)(NP)R, stale directory removed"] = AgentUsageGranted,
        ["agent usage refusals"] = AgentUsageRefusals,
        ["agent usage directory missing blocks"] = AgentUsageMissingBlocks,
        ["eco folder created, closed, granted"] = EcoCreated,
        ["eco folder refusals"] = EcoRefusals,
        ["eco folder closed already: present"] = EcoPresent,
        ["owner bin RX on bin alone, short own entry refused"] = OwnerBin,
        ["reclose resets first, then grants again"] = OwnerBinReclose,
        ["hook journal refusal and RX grant"] = HookJournal,
        ["the grant line printed and logged, a path with a space and non-ASCII letters quoted whole"] = GrantLineQuoted,
        ["the replacing grant and the removal drop the account's allow entries, keep its deny"] = HookJournalKeepsDeny,
        ["root without Org, refused root and outside link block"] = RootBlocks,
        ["git path refusals"] = GitPathRefusals,
        ["two grants per repository, purpose logged, .git file refused"] = RepositoryGrants,
        ["stale filter takes a repository row, never a memory root's"] = RepositoryStaleFilter,
    });

    public static TheoryData<string> RowNames => new(Rows.Keys);

    [Theory]
    [MemberData(nameof(RowNames))]
    public void EveryGrantCase_Holds(string row)
    {
        Assert.True(Rows.TryGetValue(row, out var check), row);
        check();
    }

    [Fact]
    public void FreshInstall_NoUsageOrEcoSection_NoGrantNoSetting()
    {
        var w = new GrantWorld();
        var options = Options();

        var plan = GrantPlanner.Plan(options, w.Guard);
        var run = GrantPlanner.Apply(plan, options, w.Guard);

        Assert.Null(run.Failure);
        Assert.Null(plan.AgentUsage);
        Assert.Null(plan.Eco);
        Assert.Contains(plan.Lines, l => l.Text.StartsWith("agent usage: no snapshot configured", StringComparison.Ordinal));
        Assert.Contains(plan.Lines, l => l.Text.StartsWith("eco flag: not configured", StringComparison.Ordinal));
        // only the memory roots and the owner's bin: nothing for either section, no folder made, no setting written
        Assert.Equal([Root0, Root1, DataDir + @"\bin"], w.LogRows().Select(r => (string)r!["path"]!), StringComparer.Ordinal);
        Assert.DoesNotContain(w.Fake.Log.Writes, c => c.StartsWith("file create-directory", StringComparison.Ordinal) ||
                                                     c.StartsWith("registry", StringComparison.Ordinal) ||
                                                     c.Contains("PowerMode", StringComparison.OrdinalIgnoreCase) ||
                                                     c.Contains("agent-usage", StringComparison.OrdinalIgnoreCase));
        // the service's settings carry no line for either section, not even an empty one
        var hub = HubLines.Build(new HubLineValues(options.DataDir, options.QueueDir!, "", options.BackupDir!, options.OwnerSid!,
            options.EcoFlagPath ?? "", options.AgentUsageSnapshot ?? "", options.AgentUsageTask ?? "", ""));
        Assert.DoesNotContain(hub, l => l.StartsWith("AgentUsage__", StringComparison.Ordinal) ||
                                        l.StartsWith("Site__EcoFlagPath=", StringComparison.Ordinal) ||
                                        l.StartsWith("Embedding__PowerFlagPath=", StringComparison.Ordinal));
    }

    private static Dictionary<string, Action> WithRefusals(Dictionary<string, Action> rows)
    {
        foreach (var c in GuardRefusalCase.All)
            rows.Add(c.Name, () => Refused(c.Arrange, c.Path, c.Expected));
        return rows;
    }

    private static void Refused(Action<GrantWorld> arrange, string path, string expected)
    {
        var w = new GrantWorld();
        arrange(w);
        var refusal = w.Guard.Refusal(path);
        Assert.True(refusal?.Contains(expected, StringComparison.Ordinal) == true, $"{path}: refusal '{refusal}', expected '{expected}'");
    }

    private static void ConfiguredParentRefused()
    {
        var w = new GrantWorld();
        var refusal = w.Guard.Refusal(Profile + @"\.claude\projects", [Root0], false, w.Places.Protected);
        Assert.Contains($"is or contains the configured path {Root0}", refusal, StringComparison.Ordinal);
    }

    private static void CloudFilesPasses()
    {
        var w = new GrantWorld();
        w.ReparsePoint(@"C:\data\cloud", LinkKind.CloudFiles, @"\\?\C:\data\cloud");
        Assert.Null(w.Guard.Refusal(@"C:\data\cloud"));
    }

    private static void RootsGrantedReadOnly()
    {
        var w = new GrantWorld();
        var run = Applied(w, Options());
        Assert.Null(run.Failure);
        Assert.Contains(Allow(Account, GrantSpec.ReadMask), w.Dacl(Root0));
        Assert.Contains(Allow(Account, GrantSpec.ReadMask), w.Dacl(Root1));
        Assert.Equal([$"acl grant {Root0} {Account} Allow 0x120089 ObjectInherit, ContainerInherit", $"acl grant {Root1} {Account} Allow 0x120089 ObjectInherit, ContainerInherit"],
            w.Fake.Log.Writes.Where(c => c.StartsWith("acl grant", StringComparison.Ordinal) && c.Contains(Account, StringComparison.Ordinal)), StringComparer.Ordinal);
    }

    private static void MissingRootUntouched()
    {
        var w = new GrantWorld();
        const string missing = Profile + @"\.claude\projects\p9\memory";
        var plan = GrantPlanner.Plan(Options([new MemoryRoot(0, missing, "personal", null)]), w.Guard);
        Assert.Equal(GrantAction.Skip, plan.MemoryRoots[0].Action);
        Assert.Equal("does not exist (as a directory)", plan.MemoryRoots[0].Reason);
        Assert.DoesNotContain(w.Fake.Log.Calls, c => c.StartsWith("acl", StringComparison.Ordinal) && c.Contains(missing, StringComparison.Ordinal));
    }

    private static void PersonalOrgAnyCase()
    {
        var w = new GrantWorld();
        var plan = GrantPlanner.Plan(Options([new MemoryRoot(0, Root0, "Personal", null)]), w.Guard);
        Assert.EndsWith("# memory root 0 (personal): the import reads it", plan.RootLines[0].Text, StringComparison.Ordinal);
        Assert.Contains(plan.Lines, l => l.Text.StartsWith($"memory root 0: {Root0} | personal |", StringComparison.Ordinal));
    }

    private static void PresentNotLogged()
    {
        var w = new GrantWorld();
        w.Dir(Root0, dacl: [Allow(Account, GrantSpec.ReadMask)]);
        Applied(w, Options());
        Assert.DoesNotContain(w.LogRows(), r => Is(r, "path", Root0));
        Assert.DoesNotContain(w.Fake.Log.Writes, c => c.StartsWith($"acl grant {Root0}", StringComparison.Ordinal));
    }

    private static void OwnInheritedNotCounted()
    {
        var w = new GrantWorld();
        w.Dir(Root0, dacl: [Allow(Account, GrantSpec.ReadMask, Both | AceInheritance.Inherited)]);
        Assert.Equal(GrantAction.Grant, GrantPlanner.Plan(Options(), w.Guard).MemoryRoots[0].Action);
    }

    private static void LinksInsideRoots()
    {
        var w = new GrantWorld();
        w.Junction(Root0 + @"\org", Root1);
        w.Dir(@"C:\data\outside");
        w.Junction(Root0 + @"\out", @"C:\data\outside");
        w.Fake.Files.AddReparsePoint(Root0 + @"\lost");
        w.Fake.Links.Set(new LinkFacts(Root0 + @"\lost", LinkKind.Junction, null));
        w.Fake.Links.SetFinalPath(Root0 + @"\lost", null);
        var plan = GrantPlanner.Plan(Options(), w.Guard);
        Assert.Contains(plan.MemoryRoots, e => Same(e.Path, Root1) && e.Action == GrantAction.Covered);
        Assert.Contains(plan.Blocked, b => b.Contains(@"C:\data\outside: outside every configured memory root", StringComparison.Ordinal));
        Assert.Contains(plan.MemoryRoots, e => Same(e.Path, Root0 + @"\lost") && e is { Action: GrantAction.Skip, Blocks: false });
    }

    private static void LinkSearchCapped()
    {
        var w = new GrantWorld();
        w.Dir(Root0 + @"\a\b\c");
        var roots = MemoryRootGrants.Plan(w.Guard, [new MemoryRoot(0, Root0, "personal", null)], Account, [Account], 2);
        Assert.Contains(roots, e => e is { Blocks: true, Reason: "more than 2 directories: the links below them were not searched" });
    }

    private static void ApplyOrder()
    {
        var w = new GrantWorld();
        Applied(w, Options([new MemoryRoot(0, Root0, "personal", null)]));
        var calls = w.Fake.Log.Calls.ToList();
        var pending = calls.IndexOf($"file write-atomic {LogPath}");
        var grant = calls.IndexOf($"acl grant {Root0} {Account} Allow 0x120089 ObjectInherit, ContainerInherit");
        var readBack = calls.FindIndex(grant, c => Same(c, $"acl read {Root0}"));
        var applied = calls.FindIndex(readBack, c => Same(c, $"file write-atomic {LogPath}"));
        Assert.True(pending >= 0 && pending < grant && grant < readBack && readBack < applied, string.Join('\n', calls));
        Assert.Equal("applied", (string)w.LogRows()[0]!["state"]!);
    }

    private static void NoReadBackStaysPending()
    {
        var w = new GrantWorld();
        var options = Options([new MemoryRoot(0, Root0, "personal", null)]);
        var plan = GrantPlanner.Plan(options, w.Guard);
        w.Fake.Log.Fail($"acl read {Root0}");
        Assert.Throws<System.ComponentModel.Win32Exception>(() => GrantPlanner.Apply(plan, options, w.Guard));
        Assert.Equal("pending", (string)w.LogRows()[0]!["state"]!);
    }

    private static void JunctionPlantedAfterPlan()
    {
        var w = new GrantWorld();
        var options = Options();
        var plan = GrantPlanner.Plan(options, w.Guard);
        w.Junction(Profile + @"\.claude\projects\p0", @"D:\elsewhere");
        var run = GrantPlanner.Apply(plan, options, w.Guard);
        Assert.StartsWith("refused when applying, nothing was granted on: " + Root0, run.Failure, StringComparison.Ordinal);
        Assert.Contains(run.Lines, l => l.StartsWith($"NOT GRANTED, refused when applying: {Root0}", StringComparison.Ordinal));
        Assert.DoesNotContain(w.Fake.Log.Writes, c => c.StartsWith($"acl grant {Root0}", StringComparison.Ordinal));
        Assert.DoesNotContain(w.LogRows(), r => Is(r, "path", Root0));
        Assert.Contains(w.LogRows(), r => Is(r, "path", Root1));
    }

    private static void DenyEntryLeftAlone()
    {
        var w = new GrantWorld();
        var deny = new AccessEntry(Account, AceKind.Deny, GrantSpec.ReadMask, Both);
        w.Dir(Root0, dacl: [deny, .. Closed()]);
        var plan = GrantPlanner.Plan(Options([new MemoryRoot(0, Root0, "personal", null)]), w.Guard);
        Assert.Contains("applies to the hub account", plan.MemoryRoots[0].Deny[0], StringComparison.Ordinal);
        var run = GrantPlanner.Apply(plan, Options([new MemoryRoot(0, Root0, "personal", null)]), w.Guard);
        Assert.Contains(run.Lines, l => l.EndsWith("STILL NOT READABLE: a deny entry applies to the hub account (left alone)", StringComparison.Ordinal));
        Assert.Equal(deny, w.Dacl(Root0)[0]);
    }

    private static void NoWriteRight()
    {
        var w = TrustedGit();
        w.Dir(Repo);
        w.Dir(Repo + @"\.git");
        w.Dir(Path.GetDirectoryName(Snapshot)!);
        w.File(Snapshot);
        var plan = GrantPlanner.Plan(Options([new MemoryRoot(0, Root0, "personal", Repo)], Git, Snapshot, EcoFlag), w.Guard);
        Assert.Equal(2, plan.Repositories.Count);
        Assert.NotNull(plan.AgentUsage);
        Assert.NotNull(plan.Eco);
        Assert.True(plan.AgentUsage.Spec.IsRead);
        Assert.All(plan.MemoryRoots.Concat(plan.Repositories).Append(plan.OwnerBin!), g => Assert.True(g.Spec.IsRead));
        var modify = plan.MemoryRoots[0] with { Spec = GrantSpec.TreeModify, Action = GrantAction.Grant };
        var run = GrantApplier.Apply(w.Guard, InstallLog.Read(w.Fake.Machine.Files, LogPath), [modify], [Account]);
        Assert.NotNull(run.Failure);
        Assert.Empty(w.Fake.Log.Writes);
    }

    private static void AgentUsageGranted()
    {
        var w = new GrantWorld();
        w.Dir(Path.GetDirectoryName(Snapshot)!);
        w.File(Snapshot);
        w.Dir(@"C:\old-usage");
        w.WriteLog(LogJson(Row(@"C:\old-usage", Account, "files", "read", "(OI)(NP)R")));
        w.Dir(@"C:\old-usage", dacl: [Allow(Account, GrantSpec.ReadMask, AceInheritance.ObjectInherit | AceInheritance.NoPropagateInherit)]);
        var run = Applied(w, Options(snapshot: Snapshot));
        var dir = Path.GetDirectoryName(Snapshot)!;
        Assert.Null(run.Failure);
        Assert.Contains(Allow(Account, GrantSpec.ReadMask, AceInheritance.ObjectInherit | AceInheritance.NoPropagateInherit), w.Dacl(dir));
        Assert.Contains(w.LogRows(), r => Is(r, "path", dir) && Is(r, "kind", "files") && Is(r, "spec", "(OI)(NP)R"));
        Assert.DoesNotContain(w.LogRows(), r => Is(r, "path", @"C:\old-usage"));
        Assert.Contains(run.Lines, l => Same(l, @"agent usage: removed the hub account's read grant from C:\old-usage"));
    }

    private static void AgentUsageRefusals()
    {
        var w = new GrantWorld();
        w.File(Snapshot);
        w.File(Path.GetDirectoryName(Snapshot) + @"\other.txt");
        IReadOnlyList<string> hub = [DataDir];
        Assert.Contains("holds other.txt besides the snapshot", AgentUsageGrant.Refusal(w.Guard, Snapshot, "T", hub, GoldenMachine.PowerShellCommands), StringComparison.Ordinal);
        Assert.Contains("environment variable", AgentUsageGrant.Refusal(w.Guard, @"%LOCALAPPDATA%\u.json", "T", hub, GoldenMachine.PowerShellCommands), StringComparison.Ordinal);
        Assert.Equal("its directory is a drive root", AgentUsageGrant.Refusal(w.Guard, @"C:\u.json", "T", hub, GoldenMachine.PowerShellCommands));
        Assert.Contains("in or above the hub's own", AgentUsageGrant.Refusal(w.Guard, DataDir + @"\u\u.json", "T", hub, GoldenMachine.PowerShellCommands), StringComparison.Ordinal);
        Assert.Contains("not a plain name", AgentUsageGrant.Refusal(w.Guard, @"C:\data\u\u.json", @"\Folder\T", hub, GoldenMachine.PowerShellCommands), StringComparison.Ordinal);
        Assert.Contains("names a directory", AgentUsageGrant.Refusal(w.Guard, @"C:\data\u\", "T", hub, GoldenMachine.PowerShellCommands), StringComparison.Ordinal);
        Assert.Null(AgentUsageGrant.Refusal(w.Guard, @"C:\data\u\u.json", "T", hub, GoldenMachine.PowerShellCommands));
    }

    private static void AgentUsageMissingBlocks()
    {
        var w = new GrantWorld();
        var plan = GrantPlanner.Plan(Options(snapshot: Snapshot), w.Guard);
        Assert.Contains(plan.Blocked, b => b.Contains("does not exist (as a directory) - run the scheduled task of -AgentUsageTask once first", StringComparison.Ordinal));
        Assert.Equal("the plan is blocked: nothing was changed", GrantPlanner.Apply(plan, Options(snapshot: Snapshot), w.Guard).Failure);
        Assert.Empty(w.Fake.Log.Writes);
    }

    private static void EcoCreated()
    {
        var w = new GrantWorld();
        var folder = Path.GetDirectoryName(EcoFlag)!;
        w.Inherits(folder);
        var options = Options(ecoFlag: EcoFlag);
        var plan = GrantPlanner.Plan(options, w.Guard);
        Assert.Equal(EcoFolderAction.Create, plan.Eco!.Action);
        var run = GrantPlanner.Apply(plan, options, w.Guard);
        Assert.Null(run.Failure);
        var writes = w.Fake.Log.Writes.Where(c => c.Contains(folder, StringComparison.Ordinal)).ToList();
        Assert.Equal($"file create-directory {folder}", writes[0]);
        Assert.StartsWith($"acl protect {folder} {Owner} Allow 0x1301BF", writes[1], StringComparison.Ordinal);
        Assert.Equal($"acl grant {folder} {Account} Allow 0x120089 ObjectInherit, ContainerInherit", writes[2]);
        Assert.Contains(w.LogRows(), r => Is(r, "path", folder));
    }

    private static void EcoRefusals()
    {
        var w = new GrantWorld();
        w.Junction(@"C:\data\j", @"C:\other");
        w.Dir(@"C:\eco");
        w.File(@"C:\eco\notes.txt");
        w.Dir(@"C:\foreign", owner: Users);
        IReadOnlyList<string> hub = [DataDir];
        Assert.Contains("in or above the user profiles", EcoFolderGrant.Refusal(w.Guard, Profile + @"\eco\f.json", hub), StringComparison.Ordinal);
        Assert.Contains("in or above the hub's own", EcoFolderGrant.Refusal(w.Guard, DataDir + @"\eco\f.json", hub), StringComparison.Ordinal);
        Assert.Contains(@"is or contains C:\Windows", EcoFolderGrant.Refusal(w.Guard, @"C:\Windows\f.json", hub), StringComparison.Ordinal);
        Assert.Contains("drive root", EcoFolderGrant.Refusal(w.Guard, @"C:\f.json", hub), StringComparison.Ordinal);
        Assert.Contains(@"behind the link C:\data\j", EcoFolderGrant.Refusal(w.Guard, @"C:\data\j\f.json", hub), StringComparison.Ordinal);
        Assert.Contains("holds more than the flag's files", EcoFolderGrant.Plan(w.Guard, @"C:\eco\f.json", Owner, Account, hub).Reason, StringComparison.Ordinal);
        Assert.Contains($"is owned by {Users}", EcoFolderGrant.Plan(w.Guard, @"C:\foreign\f.json", Owner, Account, hub).Reason, StringComparison.Ordinal);
    }

    private static void EcoPresent()
    {
        var w = new GrantWorld();
        var folder = Path.GetDirectoryName(EcoFlag)!;
        w.Dir(folder, dacl: [Allow(Owner, GrantSpec.ModifyMask), Allow(LocalSystem, Full), Allow(Administrators, Full), Allow(Account, GrantSpec.ReadMask)], isProtected: true);
        Assert.Equal(EcoFolderAction.Present, EcoFolderGrant.Plan(w.Guard, EcoFlag, Owner, Account, [DataDir]).Action);
    }

    private static void OwnerBin()
    {
        var w = new GrantWorld();
        var closed = OwnerBinGrant.ClosedToOwner(DataDir, null, null);
        Assert.Equal(GrantAction.Grant, OwnerBinGrant.Plan(w.Guard, DataDir, Owner, closed).Action);
        Assert.Contains($@"only {DataDir}\bin gets", OwnerBinGrant.Refusal(DataDir, DataDir, closed), StringComparison.Ordinal);
        w.Dir(DataDir + @"\bin", dacl: [Allow(Owner, GrantSpec.ReadMask), .. Closed()]);
        var plan = OwnerBinGrant.Plan(w.Guard, DataDir, Owner, closed);
        Assert.True(plan.Blocks);
        Assert.Contains("short of read and execute for everything below", plan.Reason, StringComparison.Ordinal);
    }

    private static void OwnerBinReclose()
    {
        var w = new GrantWorld();
        var log = InstallLog.Read(w.Fake.Machine.Files, LogPath);
        var run = OwnerBinGrant.Reclose(w.Guard, log, () => w.Fake.Machine.AccessControl.ResetBelow(DataDir), DataDir, Owner,
            OwnerBinGrant.ClosedToOwner(DataDir, null, null));
        Assert.Null(run.Failure);
        var writes = w.Fake.Log.Writes.ToList();
        Assert.True(writes.IndexOf($"acl reset-below {DataDir}") < writes.IndexOf($@"acl grant {DataDir}\bin {Owner} Allow 0x1200A9 ObjectInherit, ContainerInherit"));
        Assert.All(run.Lines, l => Assert.StartsWith("after the reclose: ", l, StringComparison.Ordinal));
    }

    private static void HookJournal()
    {
        var w = new GrantWorld();
        const string dir = Profile + @"\AppData\Local\AgentsHub\hook-journal";
        Assert.Contains("lies in or holds the hub's directory", HookJournalGrant.Refusal(w.Guard, DataDir + @"\j", [DataDir]), StringComparison.Ordinal);
        w.Junction(@"C:\data\hj", @"C:\other");
        Assert.Contains("is a link", HookJournalGrant.Refusal(w.Guard, @"C:\data\hj", [DataDir]), StringComparison.Ordinal);
        w.Inherits(dir);
        Assert.Null(HookJournalGrant.Apply(w.Guard, dir, Account).Failure);
        Assert.Equal([$"file create-directory {dir}", $"acl grant-replacing {dir} {Account} Allow 0x1200A9 ObjectInherit, ContainerInherit"], w.Fake.Log.Writes);
    }

    private static void GrantLineQuoted()
    {
        var w = new GrantWorld();
        const string root = Profile + @"\.claude\projects\Café Åsa\memory";
        w.Dir(root);
        var options = Options([new MemoryRoot(0, root, "personal", null)]);
        var plan = GrantPlanner.Plan(options, w.Guard);
        const string line = "icacls.exe \"" + root + "\" /grant \"*" + Account + ":(OI)(CI)R\" /Q";
        Assert.StartsWith($"grant read: {line}   # ", GrantLines.MemoryRoot(plan.MemoryRoots[0])[0], StringComparison.Ordinal);
        Assert.Null(GrantPlanner.Apply(plan, options, w.Guard).Failure);
        Assert.Equal(line, (string)w.LogRows().Single(r => Is(r, "path", root))!["line"]!);
    }

    private static void HookJournalKeepsDeny()
    {
        var w = new GrantWorld();
        const string dir = Profile + @"\AppData\Local\AgentsHub\hook-journal";
        var deny = new AccessEntry(Account, AceKind.Deny, 0x2, Both);
        w.Dir(dir, dacl: [deny, Allow(Account, 0x6), .. Closed()]);
        Assert.Null(HookJournalGrant.Apply(w.Guard, dir, Account).Failure);
        Assert.Equal([deny, Allow(Account, GrantSpec.ReadExecuteMask)], w.Dacl(dir).Where(e => Same(e.Sid, Account)));
        w.Fake.Machine.AccessControl.RemoveAll(dir, Account);
        Assert.Equal([deny], w.Dacl(dir).Where(e => Same(e.Sid, Account)));
    }

    private static void RootBlocks()
    {
        var w = new GrantWorld();
        var plan = GrantPlanner.Plan(Options([new MemoryRoot(0, Root0, null, null), new MemoryRoot(1, Profile + @"\.claude", "personal", null)]), w.Guard);
        Assert.Contains("memory root 0 has no Org: the hub refuses to start with Memory on", plan.Blocked, StringComparer.Ordinal);
        Assert.Contains(plan.Blocked, b => b.StartsWith($@"memory root 1 {Profile}\.claude: is the Claude configuration folder", StringComparison.Ordinal));
    }

    private static void GitPathRefusals()
    {
        var w = TrustedGit();
        Assert.Null(GitPathCheck.Refusal(w.Guard, Git));
        Assert.Contains("is not an existing file", GitPathCheck.Refusal(w.Guard, @"C:\Program Files\Git\cmd\none.exe"), StringComparison.Ordinal);
        Assert.Contains("not a full path", GitPathCheck.Refusal(w.Guard, "git.exe"), StringComparison.Ordinal);
        w.File(@"C:\Program Files\Git\mingw64\bin\git.exe", dacl: [Allow(Users, 0x2, AceInheritance.None), Allow(Administrators, Full, AceInheritance.None)]);
        Assert.Contains($@"the git {Git} starts: C:\Program Files\Git\mingw64\bin\git.exe can be changed by {Users}", GitPathCheck.Refusal(w.Guard, Git), StringComparison.Ordinal);
        w = TrustedGit();
        w.Dir(@"C:\Program Files\Git", dacl: [Allow(Users, 0x6)]);
        Assert.Contains($@"C:\Program Files\Git can be changed by {Users}", GitPathCheck.Refusal(w.Guard, Git), StringComparison.Ordinal);
        w = TrustedGit();
        w.Fake.Links.Set(new LinkFacts(Git, LinkKind.SymbolicLink, @"C:\elsewhere\git.exe"));
        Assert.Contains("is a link: name the real git.exe", GitPathCheck.Refusal(w.Guard, Git), StringComparison.Ordinal);
    }

    private static void RepositoryGrants()
    {
        var w = new GrantWorld();
        w.Dir(Repo);
        w.Dir(Repo + @"\.git");
        IReadOnlyList<MemoryRoot> roots = [new MemoryRoot(0, Root0, "personal", Repo)];
        var plan = RepoGrants.Plan(w.Guard, roots, Git, Account, [Account], Container);
        Assert.Equal([(Repo, "(OI)(CI)R", Account), (Repo + @"\.git", "(OI)(CI)RX", Container)], plan.Select(g => (g.Path, g.Spec.Text, g.Sid)));
        Assert.Null(RepoGrants.Apply(w.Guard, InstallLog.Read(w.Fake.Machine.Files, LogPath), plan, [Account], Container).Failure);
        Assert.All(w.LogRows(), r => Assert.Equal("repository", (string)r!["purpose"]!));
        Assert.Equal(["the hub account", "git's container AgentsHub.Git"], w.LogRows().Select(r => (string)r!["holder"]!), StringComparer.Ordinal);
        w = new GrantWorld();
        w.Dir(Repo);
        w.File(Repo + @"\.git");
        Assert.Contains(RepoGrants.Plan(w.Guard, roots, Git, Account, [Account], Container),
            g => g is { Blocks: true, Reason: "is a file (a gitdir: redirect): the hub reads only a repository whose .git is its own directory" });
        Assert.Empty(RepoGrants.Plan(w.Guard, roots, null, Account, [Account], Container));
    }

    private static void RepositoryStaleFilter()
    {
        var w = new GrantWorld();
        w.WriteLog(LogJson(Row(Repo, Account, "directory", "read", "(OI)(CI)R"),
            Row(@"C:\old-repo", Account, "directory", "read", "(OI)(CI)R", ",\"purpose\":\"repository\",\"holder\":\"the hub account\"")));
        var stale = InstallLog.Read(w.Fake.Machine.Files, LogPath).Rows.Where(RepoGrants.StaleFilter([], null)).Select(r => r.Path);
        Assert.Equal([@"C:\old-repo"], stale, StringComparer.Ordinal);
    }
}
