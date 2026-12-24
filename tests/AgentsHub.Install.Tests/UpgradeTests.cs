using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Tests.Fakes.Upgrade;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The applied upgrade: the upgrade and swap steps in order; a swap that fails before its commit restores the stopped
///     snapshot and the previous registration and keeps the migrated set; one that fails after it restores nothing and the
///     next run only opens.
/// </summary>
public sealed class UpgradeTests
{
    private const string Key = RegisteredService.Key;

    private static readonly string FailedSwap = Path.Join(GoldenMachine.DataDir, "failed-swap");

    [Fact]
    public async Task Apply_UpgradeAndSwapStepsInOrder_RegistryWriteOrder()
    {
        using var world = new UpgradeWorld();
        var from = world.Fake.Log.Calls.Count;
        var n = world.Plan.NewSettings.Count;

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        var calls = world.CallsFrom(from);
        string[] order =
        [
            // repair check, backup, publish, preflight on a copy, grants, swap, site
            $"journal state {UpgradeWorld.BinDir}",
            $@"process run {UpgradeWorld.LiveDir}\cli\aghub.exe backup --now --json",
            $"steps publish {UpgradeWorld.Stage}",
            $@"process run {UpgradeWorld.Stage}\AgentsHub.Core.exe preflight --data {GoldenMachine.DataDir}\preflight\<id>\hub.db --enable Graph,Memory,Search,Scheduling",
            "steps grants",
            // journal, old process read, stop, exit waited, snapshot, journal again, private registration, start,
            // verify over the swap pipe, current, the commit mark, the open
            $"file write-atomic {UpgradeWorld.Journal}",
            "process find 3000",
            "service stop AgentsHub",
            "process wait-exit 3000",
            $@"file copy {UpgradeWorld.Database} {GoldenMachine.DataDir}\preswap\<id>\hub.db",
            $@"db snapshot {GoldenMachine.DataDir}\preswap\<id>",
            $"file write-atomic {UpgradeWorld.Journal}",
            $"registry write {Key} Environment ({n + 1} lines)",
            $@"service image AgentsHub {UpgradeWorld.Stage}\AgentsHub.Core.exe",
            "service start AgentsHub",
            $"pipe probe {UpgradeWorld.Pipe}.swap-<id>",
            $@"process run {UpgradeWorld.Stage}\cli\aghub.exe --version",
            $@"process run {UpgradeWorld.Stage}\cli\aghub.exe projects",
            $@"process run {UpgradeWorld.Stage}\cli\aghub.exe backup --now --json",
            $"pipe exists {UpgradeWorld.Pipe}",
            $@"link create-junction {UpgradeWorld.BinDir}\current.new-<id> {UpgradeWorld.Stage}",
            $@"link replace {UpgradeWorld.BinDir}\current.new-<id> {UpgradeWorld.BinDir}\current",
            $"file write-atomic {UpgradeWorld.Journal}.finished",
            // process read, stop, exit waited, published registration, start, agents' pipe, journal removed
            "process find 4000",
            "service stop AgentsHub",
            "process wait-exit 4000",
            $@"service image AgentsHub {UpgradeWorld.Stage}\AgentsHub.Core.exe",
            $"registry write {Key} Environment ({n} lines)",
            "service start AgentsHub",
            $"pipe probe {UpgradeWorld.Pipe}",
            $"file delete {UpgradeWorld.Journal}",
            $"file delete {UpgradeWorld.Journal}.finished",
            $@"steps site {UpgradeWorld.Stage}\AgentsHub.Core.exe",
        ];
        AssertInOrder(order, calls);

        // the private registration writes the Environment (with Hub__Swap) first, the published one the image first
        var privateEnv = IndexOf(calls, $"registry write {Key} Environment ({n + 1} lines)");
        var privateImage = IndexOf(calls, $@"service image AgentsHub {UpgradeWorld.Stage}\AgentsHub.Core.exe");
        var publicImage = IndexOf(calls, $@"service image AgentsHub {UpgradeWorld.Stage}\AgentsHub.Core.exe", privateImage + 1);
        var publicEnv = IndexOf(calls, $"registry write {Key} Environment ({n} lines)");
        Assert.True(privateEnv < privateImage, "the private Environment is written before its image");
        Assert.True(publicImage < publicEnv, "the published image is written before its Environment");

        Assert.Equal(world.Plan.NewSettings, world.Environment());
        Assert.Equal(Path.Join(UpgradeWorld.Stage, "AgentsHub.Core.exe"), world.Machine.Services.Query(HubService.Name)?.ImagePath);
        Assert.Null(world.Fake.Files.Stat(UpgradeWorld.Journal));
    }

    [Fact]
    public async Task FailBeforeCommit_Restores_AfterCommit_NextRunOpens()
    {
        // before the commit: a read of the new build fails over the swap pipe
        using var before = new UpgradeWorld();
        before.FailingVerbs.Add("projects");
        before.Data.Accepted = new AcceptedRows(3, 11, 13);
        var from = before.Fake.Log.Calls.Count;

        var rolledBack = await before.RunAsync();

        Assert.Equal(1, rolledBack.Exit);
        Assert.StartsWith("the service runs the previous version", rolledBack.State, StringComparison.Ordinal);
        var calls = before.CallsFrom(from);
        var lines = rolledBack.Lines.Select(UpgradeWorld.WithoutIds).ToList();
        Assert.Contains("swap: FAILED in the swap at verify: aghub projects exited 1: projects failed", lines, StringComparer.Ordinal);
        Assert.Contains($@"swap: ALARM: those writes are only in {FailedSwap}\<id>\hub.db; nothing replays them - docs/operations.md, Restore",
            lines, StringComparer.Ordinal);
        // stop, exit waited, data restored (the live set moved aside, the snapshot into place, the journal marked),
        // the previous registration (image first), current pointed back, started, the agents' pipe, the journal removed
        AssertInOrder(
        [
            "service stop AgentsHub",
            "process wait-exit 4000",
            $@"file move {UpgradeWorld.Database} {FailedSwap}\<id>\hub.db",
            $"file move {UpgradeWorld.Database}.restoring {UpgradeWorld.Database}",
            $"file write-atomic {UpgradeWorld.Journal}",
            $"service image AgentsHub {UpgradeWorld.LiveExe}",
            $"registry write {Key} Environment ({before.Golden.Environment.Count} lines)",
            $@"link replace {UpgradeWorld.BinDir}\current.new-<id> {UpgradeWorld.BinDir}\current",
            "service start AgentsHub",
            $"pipe probe {UpgradeWorld.Pipe}",
            $"file delete {UpgradeWorld.Journal}",
        ], calls.SkipWhile(c => !c.StartsWith("process run", StringComparison.Ordinal) || !c.EndsWith(" projects", StringComparison.Ordinal)).ToList());
        Assert.Equal(before.Golden.Environment, before.Environment());
        Assert.Equal(UpgradeWorld.LiveExe, before.Machine.Services.Query(HubService.Name)?.ImagePath);
        var failedSet = Assert.Single(before.Fake.Files.List(FailedSwap));
        Assert.NotNull(before.Fake.Files.Stat(Path.Join(failedSet, "hub.db")));
        Assert.NotNull(before.Fake.Files.Stat(UpgradeWorld.Database));
        Assert.DoesNotContain(calls, c => (c.StartsWith("file delete ", StringComparison.Ordinal) &&
                                           (c.EndsWith("hub.db", StringComparison.Ordinal) || c.EndsWith("-wal", StringComparison.Ordinal) ||
                                            c.EndsWith("-shm", StringComparison.Ordinal))) ||
                                          c.StartsWith($"file delete-tree {FailedSwap}", StringComparison.Ordinal));
        Assert.Null(before.Fake.Files.Stat(UpgradeWorld.Journal));

        // after the commit: the open's published Environment cannot be written
        using var after = new UpgradeWorld();
        var published = $"registry write {Key} Environment ({after.Plan.NewSettings.Count} lines)";
        after.Fake.Log.Fail(published);
        var first = after.Fake.Log.Calls.Count;

        var unopened = await after.RunAsync();

        Assert.Equal(1, unopened.Exit);
        Assert.Equal("the new version is committed and verified, NOT open to the agents: see the swap lines", unopened.State);
        Assert.DoesNotContain(after.CallsFrom(first), c => c.StartsWith("file move ", StringComparison.Ordinal));
        Assert.NotNull(after.Fake.Files.Stat(UpgradeWorld.Journal));
        Assert.NotNull(after.Fake.Files.Stat(UpgradeWorld.Journal + ".finished"));

        after.Fake.Log.Heal(published);
        var second = after.Fake.Log.Calls.Count;

        var opened = await after.RunAsync();

        Assert.Equal(1, opened.Exit);
        Assert.StartsWith("repair only: the committed version an earlier run left closed is now open to the agents", opened.State,
            StringComparison.Ordinal);
        var secondCalls = after.CallsFrom(second);
        Assert.DoesNotContain(secondCalls, c => c.StartsWith("file move ", StringComparison.Ordinal) || c.Contains("backup --now", StringComparison.Ordinal));
        Assert.Equal(after.Plan.NewSettings, after.Environment());
        Assert.Null(after.Fake.Files.Stat(UpgradeWorld.Journal));
    }

    [Theory]
    [InlineData("outside", "is not in the service's backup directory")]
    [InlineData("old", "was written before this backup call")]
    [InlineData("unverified", "the backup reply names no verified copy")]
    public async Task NoVerifiedBackup_NothingPublishedGrantedStoppedOrReplaced(string reply, string reason)
    {
        using var world = new UpgradeWorld();
        var copy = string.Equals(reply, "outside", StringComparison.Ordinal) ? @"C:\elsewhere\hub.db" : Path.Join(UpgradeWorld.BackupDir, "old.db");
        world.Fake.Files.AddFile(copy, new byte[8]);
        // a copy written more than 2 s before the call is not this call's
        world.Fake.Time.Advance(TimeSpan.FromSeconds(3));
        world.BackupReply = () => System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, object>(StringComparer.Ordinal) { ["lastVerified"] = !string.Equals(reply, "unverified", StringComparison.Ordinal), ["lastPath"] = copy });
        var from = world.Fake.Log.Calls.Count;

        var result = await world.RunAsync();

        Assert.Equal(1, result.Exit);
        Assert.Contains(result.Lines, l => l.StartsWith("backup: ", StringComparison.Ordinal) && l.Contains(reason, StringComparison.Ordinal));
        Assert.Contains("no verified backup: nothing was published, granted, stopped or replaced", result.Lines, StringComparer.Ordinal);
        Assert.DoesNotContain(world.CallsFrom(from), c => c.StartsWith("steps ", StringComparison.Ordinal) ||
                                                          c.StartsWith("service stop", StringComparison.Ordinal) ||
                                                          c.StartsWith("registry write", StringComparison.Ordinal) ||
                                                          c.StartsWith("file write-atomic", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Snapshot_KeepsTwoNewestPreswap_FailedSwapUntouched()
    {
        using var world = new UpgradeWorld();
        var preswap = Path.Join(GoldenMachine.DataDir, "preswap");
        foreach (var old in new[] { "p1", "p2", "p3" })
        {
            world.Fake.Files.AddDirectory(Path.Join(preswap, old));
            world.Fake.Time.Advance(TimeSpan.FromMinutes(1));
        }

        world.Fake.Files.AddFile(Path.Join(FailedSwap, "f1", "hub.db"), new byte[8]);
        var from = world.Fake.Log.Calls.Count;

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        var kept = world.Fake.Files.List(preswap).Select(Path.GetFileName).ToList();
        Assert.Equal(3, kept.Count);
        Assert.Contains("p2", kept, StringComparer.Ordinal);
        Assert.Contains("p3", kept, StringComparer.Ordinal);
        Assert.DoesNotContain("p1", kept, StringComparer.Ordinal);
        Assert.NotNull(world.Fake.Files.Stat(Path.Join(FailedSwap, "f1", "hub.db")));
        // nothing under failed-swap\ is deleted or moved
        Assert.DoesNotContain(world.CallsFrom(from), c => (c.StartsWith("file delete", StringComparison.Ordinal) ||
                                                           c.StartsWith("file move", StringComparison.Ordinal)) &&
                                                          c.Contains(FailedSwap, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RestoreDataFails_LeftStoppedJournalKept()
    {
        using var world = new UpgradeWorld();
        world.FailingVerbs.Add("projects");
        // the snapshot cannot be staged in data\
        world.Fake.Log.Fail($"file stat {UpgradeWorld.Database}.restoring");

        var result = await world.RunAsync();

        Assert.Equal(1, result.Exit);
        Assert.StartsWith("the service is NOT verified", result.State, StringComparison.Ordinal);
        Assert.Contains(result.Lines, l => l.StartsWith("swap: the service is left STOPPED: the previous build must not run on the migrated database",
            StringComparison.Ordinal));
        Assert.Equal(Machine.ServiceState.Stopped, world.Machine.Services.Query(HubService.Name)?.State);
        Assert.NotNull(world.Fake.Files.Stat(UpgradeWorld.Journal));
        Assert.NotNull(world.Fake.Files.Stat(UpgradeWorld.Database));
    }

    [Fact]
    public async Task Restore_StopNeverSettles_Waits120sThenThreeStarts_NotRunningJournalKept()
    {
        using var world = new UpgradeWorld();
        world.FailingVerbs.Add("projects");
        // the new build's stop stays pending past every wait
        world.WhenAVerbFails = () =>
        {
            var facts = world.Fake.Services.Query(HubService.Name) ?? throw new InvalidOperationException("no service");
            world.Fake.Services.Set(facts with { State = Machine.ServiceState.StopPending });
        };
        var start = world.Fake.Time.GetUtcNow();

        var result = await world.RunAsync();

        Assert.Equal(1, result.Exit);
        Assert.Contains("swap: the service did not stop within 120 s (state StopPending)", result.Lines, StringComparer.Ordinal);
        Assert.Equal(3, result.Lines.Count(l => l.StartsWith("swap: start ", StringComparison.Ordinal) && l.Contains(" of 3: ", StringComparison.Ordinal)));
        Assert.Contains(result.Lines, l => l.StartsWith("swap: the service is NOT RUNNING (state StopPending)", StringComparison.Ordinal));
        Assert.True(world.Fake.Time.GetUtcNow() - start >= TimeSpan.FromSeconds(4 * 120), "the restore waited on the machine's clock");
        Assert.NotNull(world.Fake.Files.Stat(UpgradeWorld.Journal));
    }

    /// <summary>Each expected call appears after the one before it.</summary>
    private static void AssertInOrder(IReadOnlyList<string> expected, IReadOnlyList<string> calls)
    {
        var at = -1;
        foreach (var call in expected)
        {
            var next = IndexOf(calls, call, at + 1);
            Assert.True(next > at, $"'{call}' not found after call {at} ('{(at >= 0 ? calls[at] : "start")}')\n{string.Join('\n', calls)}");
            at = next;
        }
    }

    private static int IndexOf(IReadOnlyList<string> calls, string call, int start = 0)
    {
        for (var i = start; i < calls.Count; i++)
            if (string.Equals(calls[i], call, StringComparison.Ordinal))
                return i;
        return -1;
    }
}
