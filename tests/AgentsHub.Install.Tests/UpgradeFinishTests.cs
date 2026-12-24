using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Tests.Fakes.Upgrade;
using AgentsHub.Install.Tests.Fakes.UpgradeFinish;
using AgentsHub.Install.Upgrade;
using AgentsHub.Install.UpgradeFinish;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The applied upgrade around the swap: the verb probe of a switches-only run, the reclose and the owner's grant inside
///     the stopped window, and after a verified upgrade only, the bin cleanup and the embedding check.
/// </summary>
public sealed class UpgradeFinishTests
{
    private const string Key = RegisteredService.Key;

    private static readonly string Old = Path.Join(UpgradeWorld.BinDir, "0f1e2d3c");

    [Fact]
    public async Task SwitchesOnly_ProbesVerbFirst_ThenSameSwap()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions { Disable = ["Scheduling"] });
        Assert.Equal(InstallMode.SwitchesOnly, world.Plan.Mode);
        var n = world.Plan.NewSettings.Count;
        var from = world.Fake.Log.Calls.Count;

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        var calls = world.Upgrade.CallsFrom(from);
        AssertInOrder(
        [
            // the probe first, before the repair check and the backup: a build without the verb hangs the preflight
            $"process run {UpgradeWorld.LiveExe} preflight",
            $"journal state {UpgradeWorld.BinDir}",
            $@"process run {UpgradeWorld.LiveDir}\cli\aghub.exe backup --now --json",
            // the installed image is the stage: its preflight, then the same swap onto it with the new settings
            $@"process run {UpgradeWorld.LiveExe} preflight --data {GoldenMachine.DataDir}\preflight\<id>\hub.db --enable Graph,Memory,Search",
            "steps grants",
            $"file write-atomic {UpgradeWorld.Journal}",
            "service stop AgentsHub",
            $"registry write {Key} Environment ({n + 1} lines)",
            $"service image AgentsHub {UpgradeWorld.LiveExe}",
            "service start AgentsHub",
            $@"process run {UpgradeWorld.LiveDir}\cli\aghub.exe --version",
            $"file write-atomic {UpgradeWorld.Journal}.finished",
            $"registry write {Key} Environment ({n} lines)",
            $"file delete {UpgradeWorld.Journal}",
        ], calls);
        Assert.DoesNotContain(calls, c => c.StartsWith("steps publish", StringComparison.Ordinal));
        var probe = Assert.Single(world.Fake.Processes.Requests, r => r.Arguments is ["preflight"]);
        Assert.Equal(PreflightVerbProbe.Timeout, probe.Timeout);
        Assert.Equal(world.Plan.NewSettings, world.Upgrade.Environment());
        Assert.Equal(UpgradeWorld.LiveExe, world.Machine.Services.Query(HubService.Name)?.ImagePath);
        // no build, so no bin cleanup and no embedding check
        Assert.NotNull(world.Fake.Files.Stat(Old));
        Assert.Null(world.FoundAt);
    }

    [Fact]
    public async Task SwitchesOnly_InstalledBuildWithoutTheVerb_BlockedNothingChanged()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions { Disable = ["Scheduling"] });
        world.VerbProbeReply = new ProcessResult(-1, "", "", true);
        var from = world.Fake.Log.Writes.Count;

        var result = await world.RunAsync();

        Assert.Equal(2, result.Exit);
        Assert.Contains(
            $"blocked: the installed build cannot preflight the migration ({UpgradeWorld.LiveExe} has no preflight verb: 'preflight' did not answer within 15 s): upgrade first ({GoldenMachine.PowerShellCommands.Install} -Apply), then turn switches on",
            result.Lines, StringComparer.Ordinal);
        Assert.Equal(
        [
            $@"file create-directory {GoldenMachine.DataDir}\preflight",
            $@"file create-directory {GoldenMachine.DataDir}\preflight\<id>",
            $"process run {UpgradeWorld.LiveExe} preflight",
            $@"file delete-tree {GoldenMachine.DataDir}\preflight\<id>",
        ], world.Fake.Log.Writes.Skip(from).Select(UpgradeWorld.WithoutIds), StringComparer.Ordinal);
    }

    [Fact]
    public async Task SwitchesOnly_ProbeDirectoryDeleteFails_VerdictKeptAndNamed()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions { Disable = ["Scheduling"] });
        var answer = world.Fake.Processes.Respond;
        world.Fake.Processes.Respond = request =>
        {
            if (request.Arguments is ["preflight"])
                world.Fake.Log.Fail($"file delete-tree {request.WorkingDirectory}");
            return answer(request);
        };

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        Assert.Contains("preflight: the installed build answers the preflight verb", result.Lines, StringComparer.Ordinal);
        Assert.Single(result.Lines, l => l.StartsWith($@"warning: the probe's directory {GoldenMachine.DataDir}\preflight\", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RecloseDataDir_ResetsThenGrantsOnce()
    {
        var bin = UpgradeFinishWorld.Bin;
        var grant = $"acl grant {bin} {UpgradeFinishWorld.Owner} Allow 0x1200A9 ObjectInherit, ContainerInherit";
        using var world = new UpgradeFinishWorld(new InstallOptions { RecloseDataDir = true });
        var n = world.Plan.NewSettings.Count;
        var from = world.Fake.Log.Calls.Count;

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        var calls = world.Upgrade.CallsFrom(from);
        // inside the stopped window, once the private registration names the stage: the reset first, the grant after it
        AssertInOrder(
        [
            "service stop AgentsHub",
            $"registry write {Key} Environment ({n + 1} lines)",
            $@"service image AgentsHub {UpgradeWorld.Stage}\AgentsHub.Core.exe",
        ], calls);
        AssertBeforeStageStart(calls, c => c, [$"acl reset-below {GoldenMachine.DataDir}", grant]);
        Assert.Single(calls, c => c.StartsWith("acl reset-below ", StringComparison.Ordinal));
        Assert.Equal(1, world.LoggedRows(bin));
        Assert.Contains(result.Lines, l => l.StartsWith("rights: after the reclose: grant read and execute to the owner's user: ", StringComparison.Ordinal));
        Assert.Contains($"rights: after the reclose: granted and read back: {bin}", result.Lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task RecloseDataDir_GrantRefused_RolledBackWithoutTheGrant()
    {
        var bin = UpgradeFinishWorld.Bin;
        var grant = $"acl grant {bin} {UpgradeFinishWorld.Owner} Allow 0x1200A9 ObjectInherit, ContainerInherit";
        // a grant the guard refuses (the bin's final path unreadable) stops the run inside the window: rolled back, no grant
        using var refused = new UpgradeFinishWorld(new InstallOptions { RecloseDataDir = true });
        refused.Fake.Links.SetFinalPath(bin, null);
        var writes = refused.Fake.Log.Writes.Count;

        var stopped = await refused.RunAsync();

        Assert.Equal(1, stopped.Exit);
        Assert.StartsWith("the service runs the previous version", stopped.State, StringComparison.Ordinal);
        Assert.Contains($"swap: FAILED in the swap at start: refused when applying, nothing was granted on: {bin}: its final path cannot be resolved (the directory cannot be opened): a grant on it could land anywhere",
            stopped.Lines, StringComparer.Ordinal);
        Assert.DoesNotContain(grant, refused.Fake.Log.Writes.Skip(writes), StringComparer.Ordinal);
        Assert.Equal(UpgradeWorld.LiveExe, refused.Machine.Services.Query(HubService.Name)?.ImagePath);
        AssertNoAfterCommitWork(refused, stopped);
    }

    [Fact]
    public async Task RecloseDataDir_VerbSeams_RunTheFirstInstallCloseInTheStoppedWindow()
    {
        var dataDir = GoldenMachine.DataDir;
        using var world = new UpgradeFinishWorld(new InstallOptions { RecloseDataDir = true }) { RealClose = true };
        var from = world.Fake.Log.Calls.Count;

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        // the call verbs and paths only: the entries are the first install's, asserted by its own tests
        var calls = world.Upgrade.CallsFrom(from);
        AssertBeforeStageStart(calls, c => string.Join(' ', c.Split(' ').Take(3)),
        [
            $"acl protect {dataDir}",
            $"acl set-owner-tree {dataDir}",
            $"acl reset-below {dataDir}",
            $@"acl grant-replacing {dataDir}\data",
            $@"acl grant-replacing {dataDir}\secrets",
            $"acl grant {UpgradeFinishWorld.Bin}",
        ]);
        Assert.Single(calls, c => c.StartsWith("acl reset-below ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RecloseDataDir_CloseRefused_StopsBeforeTheGrant()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions { RecloseDataDir = true });
        world.Close = () => $@"{GoldenMachine.DataDir} is a link";
        var writes = world.Fake.Log.Writes.Count;

        var result = await world.RunAsync();

        Assert.Equal(1, result.Exit);
        Assert.Contains(result.Lines, l => l.Contains($@"{GoldenMachine.DataDir} is a link", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Fake.Log.Writes.Skip(writes), w => w.StartsWith($"acl grant {UpgradeFinishWorld.Bin} ", StringComparison.Ordinal));
        Assert.Equal(UpgradeWorld.LiveExe, world.Machine.Services.Query(HubService.Name)?.ImagePath);
        AssertNoAfterCommitWork(world, result);
    }

    [Fact]
    public async Task EmbeddingCheck_WarnsNeverFails()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions());

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        Assert.Single(world.Fake.Processes.Requests, r => r.Arguments is ["find", "hub", "--limit", "1"] &&
                                                          string.Equals(r.FileName, Path.Join(UpgradeWorld.Stage, "cli", "aghub.exe"), StringComparison.Ordinal));
        Assert.Contains(
            $"warning: embedding: no worker started within 30 s of aghub find (no vector index yet, Embedding off, or the model failed to load: Application event log, source {RegisteredService.EventSource}); the 5-minute refresh tries again",
            result.Lines, StringComparer.Ordinal);
        // the wait is 30 s on the machine's clock, not longer
        var waited = world.Fake.Time.GetUtcNow() - (world.FoundAt ?? throw new InvalidOperationException("aghub find did not run"));
        Assert.InRange(waited, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(31));
    }

    [Fact]
    public async Task EmbeddingCheck_SearchOff_SkippedWithoutAWaitOrALine()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions(), "Search");

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        Assert.Contains("Search__Enabled=false", world.Plan.NewSettings, StringComparer.OrdinalIgnoreCase);
        Assert.Null(world.FoundAt);
        Assert.DoesNotContain(result.Lines, l => l.Contains("embedding", StringComparison.Ordinal));
        // the bin cleanup of a verified upgrade still ran
        Assert.Null(world.Fake.Files.Stat(Old));
    }

    [Fact]
    public async Task EmbeddingCheck_WorkerStartsAfterFind_NamesIt()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions());
        world.WhenFound = () => world.Fake.Processes.Add(new ProcessFacts(5000, world.Fake.Time.GetUtcNow(), UpgradeFinishWorld.Worker));

        var result = await world.RunAsync();

        Assert.Equal(0, result.Exit);
        Assert.Contains($"embedding: worker 5000 runs from {UpgradeWorld.Stage}", result.Lines, StringComparer.Ordinal);
        Assert.DoesNotContain(result.Lines, l => l.StartsWith("warning: embedding", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmbeddingCheck_FindHangs_EndsAtTheWaitAsAWarning()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions());
        var answer = world.Fake.Processes.Respond;
        world.Fake.Processes.Respond = request =>
        {
            if (request.Arguments is not ["find", ..])
                return answer(request);
            // a find that never answers: the port kills it at the run's timeout; without one it would wait forever
            Assert.Equal(EmbeddingCheck.Wait, request.Timeout);
            world.Fake.Time.Advance(EmbeddingCheck.Wait);
            return new ProcessResult(-1, "", "", true);
        };

        var result = await world.RunAsync();

        Assert.Equal(0, result.Exit);
        Assert.Contains("warning: embedding check not done: aghub find hub --limit 1 did not answer within 30 s", result.Lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task EmbeddingCheck_FindFails_Warns()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions());
        world.FindReply = new ProcessResult(1, "", "no index", false);

        var result = await world.RunAsync();

        Assert.Equal(0, result.Exit);
        Assert.Contains("warning: embedding check not done: aghub find hub --limit 1 exited 1: no index", result.Lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task AfterCommit_RetentionKeepsCurrentAndRollback()
    {
        using var world = new UpgradeFinishWorld(new InstallOptions());

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        Assert.NotNull(world.Fake.Files.Stat(UpgradeWorld.Stage));
        Assert.NotNull(world.Fake.Files.Stat(UpgradeWorld.LiveDir));
        Assert.Null(world.Fake.Files.Stat(Old));
    }

    /// <summary>A failed upgrade runs no embedding check and keeps the old version directory.</summary>
    private static void AssertNoAfterCommitWork(UpgradeFinishWorld world, UpgradeResult result)
    {
        Assert.Null(world.FoundAt);
        Assert.DoesNotContain(world.Fake.Processes.Requests, r => r.Arguments is ["find", ..]);
        Assert.DoesNotContain(result.Lines, l => l.Contains("embedding", StringComparison.Ordinal));
        Assert.NotNull(world.Fake.Files.Stat(Old));
    }

    /// <summary>Between the stage's image write and its first start: the new build never runs unclosed.</summary>
    private static void AssertBeforeStageStart(IReadOnlyList<string> calls, Func<string, string> project, IReadOnlyList<string> expected)
    {
        var image = calls.ToList().IndexOf($@"service image AgentsHub {UpgradeWorld.Stage}\AgentsHub.Core.exe");
        Assert.True(image >= 0, "the stage's image is never written");
        var start = calls.ToList().FindIndex(image, c => string.Equals(c, "service start AgentsHub", StringComparison.Ordinal));
        Assert.True(start > image, "the stage is never started");
        var window = calls.Skip(image + 1).Take(start - image - 1).Select(project).ToList();
        AssertInOrder(expected, window);
    }

    private static void AssertInOrder(IReadOnlyList<string> expected, IReadOnlyList<string> calls)
    {
        var at = 0;
        foreach (var call in expected)
        {
            var found = calls.Skip(at).ToList().IndexOf(call);
            Assert.True(found >= 0, $"not found in order after call {at}: {call}\ncalls:\n{string.Join('\n', calls.Skip(at))}");
            at += found + 1;
        }
    }
}
