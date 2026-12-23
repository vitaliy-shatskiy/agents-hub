using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Restart;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Tests.Fakes.Uninstall;
using static AgentsHub.Install.Tests.Fakes.Uninstall.RestartWorld;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The restart on the golden machine: the wipe's confirm flag, verified backup and layout checks before anything stops,
///     and a wipe of exactly the database file set.
/// </summary>
public sealed class RestartTests
{
    private const string Service = RegisteredService.Name;

    /// <summary>A wipe: what is arranged, and the start of its FAILED line; null = it goes through.</summary>
    private static readonly Dictionary<string, (Action<RestartWorld> Arrange, RestartOptions Options, string? Failed)> Cases =
        new(StringComparer.Ordinal)
        {
            ["a verified copy: exactly the four files go, while stopped"] = (_ => { }, Wipe(), null),
            ["no confirm flag"] = (_ => { }, Wipe(false),
                "FAILED step 'checks': -WipeData deletes the hub database: add -IUnderstandThisDeletesTheDatabase to confirm"),
            ["a database outside <DataDir>\\data"] = (w => w.Setting("Hub__DataPath", @"D:\elsewhere\hub.db"), Wipe(),
                @"FAILED step 'database path': database directory D:\elsewhere is not the service's data directory C:\ProgramData\AgentsHub\data"),
            ["a path that is no .db file"] = (w => w.Setting("Hub__DataPath", DbDir), Wipe(), "FAILED step 'database path': Hub__DataPath"),
            ["the data directory a link"] = (w => w.Fake.Links.Set(new LinkFacts(DbDir, LinkKind.Junction, @"D:\x")), Wipe(),
                $"FAILED step 'database path': {DbDir} is a link"),
            ["one of the set a link"] = (w => w.Fake.Files.AddReparsePoint(DbDir + @"\hub.db-shm"), Wipe(),
                $@"FAILED step 'database path': {DbDir}\hub.db-shm is not a plain file"),
            ["backups off"] = (w => w.Setting("Hub__BackupDir", null), Wipe(), "FAILED step 'backup before the wipe': service AgentsHub has no Hub__BackupDir"),
            ["the copy not verified"] = (w => w.Backup = _ => Verified(Copy, false), Wipe(),
                "FAILED step 'backup before the wipe': the backup reply names no verified copy"),
            ["the copy of another hub"] = (w => w.Backup = _ => Verified(@"D:\other\hub.db"), Wipe(),
                @"FAILED step 'backup before the wipe': the copy D:\other\hub.db is not in the service's backup directory"),
            ["the backup call failed"] = (w => w.Backup = _ => new ProcessResult(2, "", "error: hub unavailable", false), Wipe(),
                "FAILED step 'backup before the wipe': aghub backup --now exited 2"),
        };

    public static TheoryData<string> CaseNames => new(Cases.Keys);

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task WipeData_ConfirmBackupLayout_DeletesOnlyTheDbSet(string wipe)
    {
        var w = new RestartWorld();
        var (arrange, options, failed) = Cases[wipe];
        arrange(w);
        var before = w.Fake.Log.Writes.Count;
        var run = await w.RunAsync(options);
        if (failed is null)
        {
            WipedExactlyTheSet(w, run, before);
            return;
        }

        Assert.Equal(VerbRun.Remains, run.Exit);
        Assert.StartsWith(failed, run.Lines[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("the service may be stopped", run.Lines[^1], StringComparison.Ordinal);
        // nothing stopped or deleted: the only write a refusal may make is the backup call itself
        Assert.All(w.Fake.Log.Writes.Skip(before), c => Assert.StartsWith("process run ", c, StringComparison.Ordinal));
        Assert.All(DatabaseSet, f => Assert.NotNull(w.Fake.Files.Stat(f)));
        Assert.Equal(ServiceState.Running, w.Fake.Services.Query(Service)?.State);
    }

    private static void WipedExactlyTheSet(RestartWorld w, VerbRun run, int before)
    {
        Assert.True(run.Exit == VerbRun.Clean, string.Join(" | ", run.Lines));
        Assert.Equal(
        [
            @"process run C:\ProgramData\AgentsHub\bin\1a2b3c4d\cli\aghub.exe backup --now --json", "service stop AgentsHub",
            .. DatabaseSet.Select(f => $"file delete {f}"), "service start AgentsHub",
        ], w.Fake.Log.Writes.Skip(before), StringComparer.Ordinal);
        Assert.All(DatabaseSet, f => Assert.Null(w.Fake.Files.Stat(f)));
        Assert.NotNull(w.Fake.Files.Stat(Bak));
        Assert.Equal(Pipe, w.Fake.Processes.Requests.Single().Environment[Hooks.HubClient.PipeVariable]);
        Assert.Contains($"backup copy: {Copy}", run.Lines, StringComparer.Ordinal);
        Assert.Equal($"restarted: service {Service} {GoldenMachine.LiveVersion}, pipe {Pipe}, on an empty database", run.Lines[^2]);
    }

    [Fact]
    public async Task WipeData_NoBackup_SkipsTheCopyAndWipes()
    {
        var w = new RestartWorld();
        var run = await w.RunAsync(Wipe(noBackup: true));
        Assert.Equal(VerbRun.Clean, run.Exit);
        Assert.Contains("backup: skipped (-NoBackup)", run.Lines, StringComparer.Ordinal);
        Assert.Empty(w.Fake.Processes.Requests);
        Assert.All(DatabaseSet, f => Assert.Null(w.Fake.Files.Stat(f)));
    }

    [Fact]
    public async Task WipeData_CliOutsideBin_RefusedExit2NothingChanged()
    {
        var w = new RestartWorld();
        w.Fake.Files.AddFile(@"C:\Users\owner\aghub.exe", [1]);
        var before = w.Fake.Log.Writes.Count;
        var run = await w.RunAsync(Wipe(aghub: @"C:\Users\owner\aghub.exe"));
        Assert.Equal(VerbRun.Blocked, run.Exit);
        Assert.StartsWith(@"REFUSED to run aghub elevated: C:\Users\owner\aghub.exe is not under the service's binaries", run.Lines[^1], StringComparison.Ordinal);
        Assert.Equal(before, w.Fake.Log.Writes.Count);
    }

    [Fact]
    public async Task Restart_WipeOptionsWithoutWipe_RefusedBeforeAnything()
    {
        var w = new RestartWorld();
        var run = await w.RunAsync(new RestartOptions(false, false, true, null));
        Assert.Equal(VerbRun.Remains, run.Exit);
        Assert.Equal("FAILED step 'checks': -IUnderstandThisDeletesTheDatabase, -NoBackup and -Aghub belong to -WipeData; nothing was changed", run.Lines[^1]);
        Assert.Equal(ServiceState.Running, w.Fake.Services.Query(Service)?.State);
    }

    [Fact]
    public async Task Restart_Plain_StopsStartsAndChecksThePipeOwner()
    {
        var w = new RestartWorld();
        var before = w.Fake.Log.Writes.Count;
        var run = await w.RunAsync(new RestartOptions(false, false, false, null));
        Assert.Equal(VerbRun.Clean, run.Exit);
        Assert.Equal(["service stop AgentsHub", "service start AgentsHub"], w.Fake.Log.Writes.Skip(before), StringComparer.Ordinal);
        Assert.All(DatabaseSet, f => Assert.NotNull(w.Fake.Files.Stat(f)));
        Assert.Equal($"restarted: service {Service} {GoldenMachine.LiveVersion}, pipe {Pipe}", run.Lines[^2]);
    }

    [Fact]
    public async Task Restart_PipeOwnedByAnother_FailsNamingTheStoppedService()
    {
        var w = new RestartWorld();
        w.Fake.Pipes.Serve(Pipe, new PipeServerFacts(GoldenMachine.OwnerSid, 9000));
        var run = await w.RunAsync(new RestartOptions(false, false, false, null));
        Assert.Equal(VerbRun.Remains, run.Exit);
        Assert.StartsWith($"FAILED step 'pipe owner': pipe {Pipe} is owned by {GoldenMachine.OwnerSid}", run.Lines[^1], StringComparison.Ordinal);
        Assert.EndsWith("; the service may be stopped: run restart-service.ps1 again", run.Lines[^1], StringComparison.Ordinal);
    }
}
