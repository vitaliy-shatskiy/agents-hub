using AgentsHub.Hooks;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Plan;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The plan of a run without apply: the golden upgrade dry run line for line, nothing changed, a blocked preflight
///     exit 2.
/// </summary>
public sealed class PlanTests
{
    [Fact]
    public void DryRun_EqualsGolden_ChangesNothing_BlockedExits2()
    {
        var golden = new GoldenMachine();

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(), golden.Fake.Machine, golden.Seams);

        Assert.IsType<Planned>(outcome);
        Assert.Equal(0, outcome.Exit);
        Assert.Equal(
            string.Join('\n', GoldenMachine.Golden(@"dry-run\install-service.upgrade.txt").Select(GoldenMachine.Mask)),
            string.Join('\n', outcome.Lines.Select(GoldenMachine.Redact)));
        Assert.Empty(golden.Fake.Log.Writes);

        // the same machine with the service stopped and the toolchain missing: every problem a blocked line, exit 2
        var stopped = new GoldenMachine();
        var facts = stopped.Fake.Machine.Services.Query(RegisteredService.Name) ?? throw new InvalidOperationException("no service");
        stopped.Fake.Services.Set(facts with { State = ServiceState.Stopped, ProcessId = null });
        var inputs = GoldenMachine.Inputs() with
        {
            Source = new CheckoutFacts(GoldenMachine.Repo, "5e6f7a8b", 0, false, true),
        };

        var blocked = InstallPlanner.Plan(inputs, stopped.Fake.Machine, stopped.Seams);

        Assert.IsType<Blocked>(blocked);
        Assert.Equal(2, blocked.Exit);
        Assert.Equal(
            [
                "blocked: dotnet is not on PATH: the build cannot be published",
                "blocked: service AgentsHub is Stopped: the backup needs the running hub; start it (restart-service.ps1)",
                "blocked: nothing was changed",
            ],
            blocked.Lines.Where(l => l.StartsWith("blocked:", StringComparison.Ordinal)), StringComparer.Ordinal);
        Assert.DoesNotContain(blocked.Lines, l => l.StartsWith("[2 backup]", StringComparison.Ordinal));
        Assert.Empty(stopped.Fake.Log.Writes);
    }

    /// <summary>One preflight problem per row, arranged on the golden machine: the line it blocks with.</summary>
    private static readonly Dictionary<string, (Func<GoldenMachine, PlanInputs> Arrange, string Line)> Refusals = new(StringComparer.Ordinal)
    {
        ["another backup directory"] = (_ => GoldenMachine.Inputs(new InstallOptions { BackupDir = @"D:\b" }),
            @"-BackupDir D:\b is not the installed service's D:\AgentsHubBackup: an upgrade never moves it (leave the parameter out)"),
        ["a swap-private registration with no swap journal"] = (g => WithEnvironment(g, [.. g.Environment, "Hub__Swap=abc"]),
            @"the service is registered for a swap-private start (Hub__Swap) with no swap journal: agents cannot reach it - remove that line from the Environment value of HKLM\SYSTEM\CurrentControlSet\Services\AgentsHub, run restart-service.ps1, then run this again"),
        ["an unknown account"] = (_ => GoldenMachine.Inputs(new InstallOptions { Account = "nobody" }), "the account nobody does not exist"),
        ["pnpm missing"] = (_ => GoldenMachine.Inputs() with { Source = new CheckoutFacts(GoldenMachine.Repo, "5e6f7a8b", 0, true, false) },
            "pnpm is not on PATH: the site cannot be built (corepack enable, or install pnpm)"),
        ["the service disabled"] = (g => WithService(g, s => s with { StartMode = ServiceStartMode.Disabled }),
            "service AgentsHub is disabled: somebody turned it off; enable it first (sc.exe config AgentsHub start= delayed-auto)"),
        ["a version together with a switch"] = (_ => GoldenMachine.Inputs(new InstallOptions { Version = "v2", Enable = ["Graph"] }),
            "-Version does not go with -Enable or -Disable: upgrade first, turn switches on in a run of their own"),
        ["not enough free space"] = (g =>
            {
                g.Fake.Files.Free = 10;
                return GoldenMachine.Inputs();
            },
            @"not enough free space on the drive of C:\ProgramData\AgentsHub for the swap's copies of the database (4 x 192 bytes)"),
        ["no CLI beside the service"] = (g =>
            {
                g.Fake.Files.DeleteTree(@"C:\ProgramData\AgentsHub\bin\1a2b3c4d\cli");
                return GoldenMachine.Inputs();
            },
            @"no aghub.exe beside the installed service (C:\ProgramData\AgentsHub\bin\1a2b3c4d\cli): the backup cannot be asked for"),
        ["disabling a switch another one needs"] = (_ => GoldenMachine.Inputs(new InstallOptions { Disable = ["Graph"] }),
            "the hub would refuse to start: Memory needs Graph"),
        ["a memory root without Org"] = (g => WithEnvironment(g, [.. g.Environment.Where(l => !l.StartsWith("Memory__Roots__0__Org=", StringComparison.Ordinal))]),
            "memory root 0 has no Org: the hub refuses to start with Memory on"),
        ["enabling Memory with an unreadable root"] = (g =>
            {
                g.Grants.Unreadable[3] = null;
                return GoldenMachine.Inputs(new InstallOptions { Enable = ["Memory"] });
            },
            @"-Enable Memory: C:\Users\owner\.claude\projects\<project-3>\memory is not there or not readable by the hub account (no grant yet: run the upgrade with -Apply first)"),
        ["another user than the hub's owner"] = (_ => GoldenMachine.Inputs() with { OwnerSid = "S-1-5-21-9-9-9-1001" },
            $"this user (S-1-5-21-9-9-9-1001) is not the hub's owner ({GoldenMachine.OwnerSid}): run as the user whose agents call the hub"),
    };

    public static TheoryData<string> RefusalRows => [.. Refusals.Keys];

    [Theory]
    [MemberData(nameof(RefusalRows))]
    public void Preflight_EachRefusal_BlockedExit2_NothingChanged(string row)
    {
        var golden = new GoldenMachine();
        var (arrange, line) = Refusals[row];
        var inputs = arrange(golden);
        var writesBefore = golden.Fake.Log.Writes.Count;

        var outcome = InstallPlanner.Plan(inputs, golden.Fake.Machine, golden.Seams);

        Assert.IsType<Blocked>(outcome);
        Assert.Contains($"blocked: {line}", outcome.Lines, StringComparer.Ordinal);
        Assert.Equal("blocked: nothing was changed", outcome.Lines[^1]);
        Assert.Equal(writesBefore, golden.Fake.Log.Writes.Count);
    }

    private static PlanInputs WithEnvironment(GoldenMachine golden, string[] lines)
    {
        golden.Fake.Registry.Set(RegisteredService.Key, "Environment", lines);
        return GoldenMachine.Inputs();
    }

    private static PlanInputs WithService(GoldenMachine golden, Func<ServiceFacts, ServiceFacts> change)
    {
        var facts = golden.Fake.Services.Query(RegisteredService.Name) ?? throw new InvalidOperationException("no service");
        golden.Fake.Services.Set(change(facts));
        return GoldenMachine.Inputs();
    }

    [Fact]
    public void Plan_FirstInstall_StepsWithThePlaceholderAccount_ChangesNothing()
    {
        var fake = new FakeMachine();
        var grants = new FakeGrantPlanner();
        var options = new InstallOptions { EcoFlagPath = "", GitPath = "" };

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(options), fake.Machine,
            new PlanSeams(grants, new FakeRetentionPreview(), new FakePlanReads()));

        var planned = Assert.IsType<Planned>(outcome);
        Assert.Equal(InstallMode.FirstInstall, planned.Plan.Mode);
        Assert.Equal(GrantPlanRequest.PlaceholderSid, Assert.Single(grants.Requests).AccountSid);
        string[] steps =
        [
            "[1 preflight] service AgentsHub is not installed: a first install of 5e6f7a8b from C:\\repo",
            "[plan] account .\\aghub (created), its logon rights",
            "[plan] C:\\ProgramData\\AgentsHub with data\\, secrets\\, bin\\ closed to SYSTEM, Administrators and the account; backups in C:\\ProgramData\\AgentsHub\\backup; queue C:\\Users\\owner\\AppData\\Local\\AgentsHub\\queue (Modify for the account)",
            "[plan] publish into C:\\ProgramData\\AgentsHub\\bin\\5e6f7a8b; event source AgentsHub.Core; service AgentsHub (delayed automatic start); start; link bin\\current",
        ];
        Assert.Equal(steps, planned.Lines.Take(4), StringComparer.Ordinal);
        Assert.Contains(@"[plan] C:\ProgramData\AgentsHub\bin\current\cli at the end of the machine Path (-NoPath leaves Path as it is)", planned.Lines, StringComparer.Ordinal);
        Assert.Contains("[4 rights] " + GrantLines.HookJournal(@"C:\Users\owner\AppData\Local\AgentsHub\hook-journal", GrantPlanRequest.PlaceholderSid), planned.Lines, StringComparer.Ordinal);
        Assert.Equal(
            "[5 config] settings: Hub__DataPath=C:\\ProgramData\\AgentsHub\\data\\hub.db | Hub__QueueDir=C:\\Users\\owner\\AppData\\Local\\AgentsHub\\queue | HookPerf__Journal=C:\\Users\\owner\\AppData\\Local\\AgentsHub\\hook-journal\\hook-runs.jsonl | Hub__BackupDir=C:\\ProgramData\\AgentsHub\\backup | Hub__PipeName=agents-hub | Hub__OwnerSid=S-1-5-21-1000-2000-3000-1001 | Hub__SitePort=18960 | Site__PersistedOnly=true | Graph__Enabled=false | Memory__Enabled=false | Search__Enabled=false | Scheduling__Enabled=false",
            planned.Lines[^2]);
        Assert.Equal("dry run: nothing was changed. Apply: pwsh -File \"C:\\repo\\deploy\\install-service.ps1\" -Apply",
            planned.Lines[^1]);
        Assert.Empty(fake.Log.Writes);
    }

    [Fact]
    public void Plan_FirstInstallDataDirectoryWithASemicolon_Exit2NamesTheReason()
    {
        var outcome = PlanFirstInstall(new InstallOptions { EcoFlagPath = "", GitPath = "", DataDir = @"D:\a;b" });

        Assert.IsType<Blocked>(outcome);
        Assert.Equal(2, outcome.Exit);
        Assert.Equal(
            @"blocked: the semicolon in D:\a;b\bin\current\cli would make two entries of it on the machine Path; choose another -DataDir or pass -NoPath; nothing was changed",
            outcome.Lines[^1]);
    }

    [Fact]
    public void Plan_FirstInstallDataDirectoryWithASemicolonAndNoPath_Planned()
    {
        var outcome = PlanFirstInstall(new InstallOptions { EcoFlagPath = "", GitPath = "", DataDir = @"D:\a;b", NoPath = true });

        Assert.IsType<Planned>(outcome);
    }

    private static PlanOutcome PlanFirstInstall(InstallOptions options)
    {
        return InstallPlanner.Plan(GoldenMachine.Inputs(options), new FakeMachine().Machine,
            new PlanSeams(new FakeGrantPlanner(), new FakeRetentionPreview(), new FakePlanReads()));
    }

    [Fact]
    public void Plan_FirstInstallUsageReportDirectoryMissing_BlockedNamingTheTaskToRun()
    {
        var inputs = GoldenMachine.Inputs(new InstallOptions { AgentUsageSnapshot = @"C:\usage\u.json", AgentUsageTask = "MyExport" });

        var outcome = InstallPlanner.Plan(inputs, new FakeMachine().Machine,
            new PlanSeams(new FakeGrantPlanner(), new FakeRetentionPreview(), new FakePlanReads()));

        Assert.IsType<Blocked>(outcome);
        Assert.Contains(
            @"blocked: the directory of -AgentUsageSnapshot C:\usage\u.json does not exist: run the scheduled task of -AgentUsageTask once first (Start-ScheduledTask MyExport); nothing was changed",
            outcome.Lines, StringComparer.Ordinal);
    }

    [Fact]
    public void Plan_FirstInstallGrantBlocks_Exit2BeforeAnyStep()
    {
        var fake = new FakeMachine();
        var grants = new FakeGrantPlanner { Blocked = { "memory root 0 -> C:\\x: a link outside every configured root" } };

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(), fake.Machine,
            new PlanSeams(grants, new FakeRetentionPreview(), new FakePlanReads()));

        Assert.IsType<Blocked>(outcome);
        Assert.Equal(
            [
                "[1 preflight] service AgentsHub is not installed: a first install of 5e6f7a8b from C:\\repo",
                "blocked: memory root 0 -> C:\\x: a link outside every configured root",
                "blocked: nothing was changed",
            ],
            outcome.Lines);
    }

    [Fact]
    public void Plan_CutSwapJournal_RepairOnly_BlockedLinesBecomeNotes_LockStillBlocks()
    {
        var golden = new GoldenMachine();
        golden.Reads.Journal = SwapJournalState.Cut;
        var inputs = GoldenMachine.Inputs() with
        {
            Source = new CheckoutFacts(GoldenMachine.Repo, "5e6f7a8b", 0, false, true),
        };

        var repair = InstallPlanner.Plan(inputs, golden.Fake.Machine, golden.Seams);

        var planned = Assert.IsType<Planned>(repair);
        Assert.Equal(InstallMode.RepairOnly, planned.Plan.Mode);
        Assert.Contains("note (the repair does not need it; the next run checks it): dotnet is not on PATH: the build cannot be published", planned.Lines, StringComparer.Ordinal);
        Assert.StartsWith("dry run: nothing was changed. Repair: ", planned.Lines[^1], StringComparison.Ordinal);

        var options = new InstallOptions { DataDir = @"D:\elsewhere" };
        var moved = InstallPlanner.Plan(GoldenMachine.Inputs(options), golden.Fake.Machine, golden.Seams);

        Assert.Equal(2, moved.Exit);
        Assert.Contains(@"blocked: -DataDir D:\elsewhere is not the installed service's C:\ProgramData\AgentsHub: an upgrade never moves it (leave the parameter out)", moved.Lines, StringComparer.Ordinal);
    }

    [Fact]
    public void Plan_EnableUnknownSwitch_BlockedAtOnce()
    {
        var golden = new GoldenMachine();

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(new InstallOptions { Enable = ["Graph,Atlas"] }),
            golden.Fake.Machine, golden.Seams);

        Assert.Equal(["blocked: -Enable 'Atlas' is not one of Graph, Memory, Search, Scheduling; nothing was changed"],
            outcome.Lines);
        Assert.Equal(2, outcome.Exit);
    }
}
