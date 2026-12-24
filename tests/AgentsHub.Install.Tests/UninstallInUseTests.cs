using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Grants;
using AgentsHub.Install.Upgrade;
using static AgentsHub.Install.Tests.Fakes.Uninstall.UninstallWorld;

namespace AgentsHub.Install.Tests;

/// <summary><c>--remove-data</c> while files of the data directory are in use: by the uninstall itself, or by another program.</summary>
public sealed class UninstallInUseTests
{
    private const string Aside = DataDir + ".removed-1";
    private const string Advice = $"REMAINS: data {DataDir}: close what holds it, then delete that directory";
    private const string Held = DataDir + @"\bin\v1\cli\aghub.exe (in use by other.exe, process 77)";

    [Fact]
    public async Task RemoveData_ThisProgramRunsFromIt_DoneAndTheWaitingFilesNamed()
    {
        var w = Installed();
        w.Fake.Files.OnRemoveTree = _ => new TreeRemoval(Aside, []);

        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));

        Assert.True(run.Exit == VerbRun.Clean, string.Join(" | ", run.Lines));
        Assert.Null(w.Fake.Files.Stat(DataDir));
        Assert.Contains($"data {DataDir} removed; the files this command runs from are in {Aside} until the next restart, when Windows deletes them", run.Lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task RemoveData_AnotherProgramKeepsAFile_RemainsAfterTheWaitAndNamed()
    {
        var w = Installed();
        w.Fake.Files.OnRemoveTree = _ => new TreeRemoval(null, [Held]);
        var start = w.Fake.Time.GetUtcNow();

        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));

        Assert.Equal(VerbRun.Remains, run.Exit);
        Assert.InRange(w.Fake.Time.GetUtcNow() - start, SharingRetry.Limit, SharingRetry.Limit + TimeSpan.FromSeconds(1));
        Assert.Contains($"REMAINS: {Held}", run.Lines, StringComparer.Ordinal);
        Assert.Contains(Advice, run.Lines, StringComparer.Ordinal);
        Assert.DoesNotContain(run.Lines, l => l.StartsWith($"data {DataDir} removed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RemoveData_TheOtherProgramLetsGoWithinTheWait_Done()
    {
        var w = Installed();
        var released = w.Fake.Time.GetUtcNow() + TimeSpan.FromSeconds(1);
        // the first try moved this program's own files out already
        w.Fake.Files.OnRemoveTree = _ => w.Fake.Time.GetUtcNow() < released ? new TreeRemoval(Aside, [Held]) : null;

        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));

        Assert.True(run.Exit == VerbRun.Clean, string.Join(" | ", run.Lines));
        Assert.Null(w.Fake.Files.Stat(DataDir));
        Assert.Contains(run.Lines, l => l.StartsWith($"data {DataDir} removed", StringComparison.Ordinal) && l.Contains(Aside, StringComparison.Ordinal));
    }

    /// <summary>Deleted by hand, a directory still on the machine Path could be made again by any user.</summary>
    [Fact]
    public async Task RemoveData_KeptForTheMachinePath_NoAdviceToDeleteIt()
    {
        var w = Installed();
        w.Fake.Registry.Set(MachineEnvironment.Key, "Path", new[] { Current + @"\cli" });

        var run = await w.RunAsync(Options(removeData: true, apply: true));

        Assert.Equal(VerbRun.Remains, run.Exit);
        Assert.Contains(run.Lines, l => l.EndsWith($"{DataDir} stays until then", StringComparison.Ordinal));
        Assert.DoesNotContain(Advice, run.Lines, StringComparer.Ordinal);
    }

    /// <summary>The directory holds the only record of the grants still in place.</summary>
    [Fact]
    public async Task RemoveData_KeptForTheInstallLog_NoAdviceToDeleteIt()
    {
        var w = Installed();
        w.Fake.Log.Fail($"acl revoke {GrantWorld.Root1} {GrantWorld.Account} Allow 0x120089 ObjectInherit, ContainerInherit");

        var run = await w.RunAsync(Options(removeData: true, apply: true));

        Assert.Equal(VerbRun.Remains, run.Exit);
        Assert.Contains(run.Lines, l => l.StartsWith($"REMAINS: data {DataDir} kept: it holds ", StringComparison.Ordinal));
        Assert.DoesNotContain(Advice, run.Lines, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveData_RestartDeleteRefused_RemainsThoughTheTreeIsGone(bool firstTryLeavesAFile)
    {
        const string why = "not set to be deleted";
        var w = Installed();
        var released = w.Fake.Time.GetUtcNow() + TimeSpan.FromSeconds(1);
        w.Fake.Files.OnRemoveTree = _ =>
        {
            if (!firstTryLeavesAFile)
                return new TreeRemoval(Aside, [], why);
            return w.Fake.Time.GetUtcNow() < released ? new TreeRemoval(Aside, [Held], why) : null;
        };

        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));

        Assert.Equal(VerbRun.Remains, run.Exit);
        Assert.Null(w.Fake.Files.Stat(DataDir));
        Assert.Contains($"REMAINS: {Aside} ({why}): delete that directory by hand once this command has ended", run.Lines, StringComparer.Ordinal);
        Assert.DoesNotContain(run.Lines, l => l.Contains("when Windows deletes them", StringComparison.Ordinal));
        Assert.DoesNotContain(Advice, run.Lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task RemoveData_CancelledDuringTheWait_DoneAndRemainingNamed()
    {
        var w = Installed();
        using var cancel = new CancellationTokenSource();
        w.Cancelled = cancel.Token;
        w.Fake.Files.OnRemoveTree = _ =>
        {
            cancel.Cancel();
            return new TreeRemoval(Aside, [Held]);
        };

        var run = await w.RunAsync(Options(removeAccount: true, removeData: true, apply: true));

        Assert.Equal(VerbRun.Remains, run.Exit);
        Assert.Contains($"service {RegisteredService.Name} deleted", run.Lines, StringComparer.Ordinal);
        Assert.Contains($"account {AccountName} removed", run.Lines, StringComparer.Ordinal);
        Assert.Contains(run.Lines, l => l.Contains(Aside, StringComparison.Ordinal));
        Assert.Contains($"REMAINS: {Held}", run.Lines, StringComparer.Ordinal);
        Assert.Contains(Advice, run.Lines, StringComparer.Ordinal);
        Assert.Single(w.Writes("file delete-tree"));
    }

    [Fact]
    public async Task Uninstall_CancelledWhileTheServiceStops_SaysSo()
    {
        var w = Installed();
        w.Fake.Log.Fail($"service stop {RegisteredService.Name}", _ => new OperationCanceledException());

        var run = await w.RunAsync(Options(apply: true));

        Assert.Equal(VerbRun.Remains, run.Exit);
        Assert.Equal($"FAILED step 'service': cancelled: the service {RegisteredService.Name} may be stopped, nothing is removed yet; run this script again", run.Lines[^1]);
        Assert.NotNull(w.Fake.Services.Query(RegisteredService.Name));
    }
}
