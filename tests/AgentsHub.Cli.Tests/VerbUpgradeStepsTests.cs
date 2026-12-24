using AgentsHub.Cli.Verbs.Installer;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Package;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Package;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Cli.Tests;

public sealed class VerbUpgradeStepsTests
{
    private const string DataDir = @"C:\ProgramData\AgentsHub";
    private const string Dir = DataDir + @"\bin\v2";
    private const string Cli = Dir + @"\cli\aghub.exe";

    private static readonly string[] Next = ["Hub__PipeName=agents-hub-2", "Graph__Enabled=true", "Memory__Enabled=true"];

    private readonly FakeMachine _fake = new();

    public VerbUpgradeStepsTests()
    {
        _fake.Files.AddFile(Cli, [1]);
    }

    [Fact]
    public async Task Git_PathAndMemoryOn_RunsMemoryGitOnThePipeWithoutALimit_OkLine()
    {
        _fake.Processes.Respond = _ => new ProcessResult(0, "git 2.47 reads 3 repositories\n", "", false);

        var result = await Steps(@"C:\Program Files\Git\cmd\git.exe").GitAsync(new HubRegistration(Dir + @"\AgentsHub.Core.exe", Next, Dir),
            TestContext.Current.CancellationToken);

        Assert.Equal(["git: OK - git 2.47 reads 3 repositories"], result!.Lines);
        Assert.Null(result.Failure);
        var run = Assert.Single(_fake.Processes.Requests);
        Assert.Equal(Cli, run.FileName);
        Assert.Equal(["memory", "git"], run.Arguments);
        Assert.Equal("agents-hub-2", run.Environment[Hooks.HubClient.PipeVariable]);
        Assert.Null(run.Timeout);
    }

    [Fact]
    public async Task Git_CheckFails_FailedLineNothingRolledBack()
    {
        _fake.Processes.Respond = _ => new ProcessResult(1, "", "git: C:\\repo is not readable\n", false);

        var result = await Steps(@"C:\git\git.exe").GitAsync(new HubRegistration(Dir + @"\AgentsHub.Core.exe", Next, Dir),
            TestContext.Current.CancellationToken);

        var line = Assert.Single(result!.Lines);
        Assert.StartsWith("git: FAILED git: C:\\repo is not readable (aghub memory git exited 1) - the check runs after the commit", line,
            StringComparison.Ordinal);
        Assert.Contains("nothing is rolled back", line, StringComparison.Ordinal);
        Assert.Equal("git does not read the configured repositories", result.Failure);
    }

    [Fact]
    public async Task Git_CliDoesNotStart_FailedLineNothingRolledBack()
    {
        _fake.Processes.Respond = _ => throw new System.ComponentModel.Win32Exception(5, "access denied");

        var result = await Steps(@"C:\git\git.exe").GitAsync(new HubRegistration(Dir + @"\AgentsHub.Core.exe", Next, Dir),
            TestContext.Current.CancellationToken);

        Assert.StartsWith("git: FAILED access denied - the check runs after the commit", Assert.Single(result!.Lines), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(@"C:\git\git.exe", false)]
    public async Task Git_NoGitPathOrMemoryOff_NoCheck(string gitPath, bool memory)
    {
        string[] next = ["Hub__PipeName=agents-hub", $"Memory__Enabled={(memory ? "true" : "false")}"];

        var result = await Steps(gitPath).GitAsync(new HubRegistration(Dir + @"\AgentsHub.Core.exe", next, Dir), TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.Empty(_fake.Processes.Requests);
    }

    [Fact]
    public async Task Git_NewBuildOutsideBin_NotRunElevated_FailedLine()
    {
        const string outside = @"D:\builds\v2";
        _fake.Files.AddFile(outside + @"\cli\aghub.exe", [1]);

        var result = await Steps(@"C:\git\git.exe").GitAsync(new HubRegistration(outside + @"\AgentsHub.Core.exe", Next, outside),
            TestContext.Current.CancellationToken);

        Assert.StartsWith(@"git: FAILED the CLI may not run elevated: D:\builds\v2\cli\aghub.exe is not under the service's binaries",
            Assert.Single(result!.Lines), StringComparison.Ordinal);
        Assert.Empty(_fake.Processes.Requests);
    }

    /// <summary>From a newer package, and from the installed version itself (a settings run): registered as a build is.</summary>
    [Theory]
    [InlineData(FakePackage.Root, Dir)]
    [InlineData(Dir, Dir + ".20261221120000")]
    public async Task Publish_FromPackage_StageRegisteredAsFromCheckout(string root, string stage)
    {
        _fake.Files.DeleteTree(Dir);
        FakePackage.Extract(_fake, root);

        var step = await Steps("", FakePackage.Read(_fake, root)).PublishAsync(TestContext.Current.CancellationToken);

        Assert.Null(step.Failure);
        Assert.Equal([$"published {stage}"], step.Lines);
        Assert.Equal((stage + @"\AgentsHub.Core.exe", stage), (step.Next!.BinPath, step.Next.Dir));
        Assert.Equal(Next, step.Next.Environment);
        Assert.NotNull(_fake.Files.Stat(stage + @"\package.json"));
        Assert.Empty(_fake.Processes.Requests);
    }

    private VerbUpgradeSteps Steps(string gitPath, PackageSource? package = null)
    {
        var host = new CliHost(TextWriter.Null, TextWriter.Null, _ => null, DataDir,
            () => throw new InvalidOperationException("the git check never calls the hub itself"));
        var context = new InstallContext(_fake.Machine, host, new GrantPlaces([], []), "S-1-15-2-1");
        var options = new ResolvedOptions
        {
            Given = new InstallOptions(), Account = @".\aghub", DataDir = DataDir, QueueDir = @"C:\Users\owner\AppData\Local\AgentsHub\queue",
            HookJournalDir = "", BackupDir = DataDir + @"\backup", Version = "v2", Repo = @"C:\src\AgentsHub", EcoFlagPath = "",
            AgentUsageSnapshot = "", AgentUsageTask = "", GitPath = gitPath, Enable = [], Disable = [], OwnerSid = "S-1-5-21-1-2-3-1001", Package = package,
        };
        var plan = new InstallPlan(options, InstallMode.Upgrade, [], Next, Install.Plan.GrantPlan.None, 0);
        return new VerbUpgradeSteps(context, plan, new PublishToolsLookup(null, "not needed"), new HttpSiteProbe(_fake.Time),
            new CliPathCheck(_fake.Machine));
    }
}
