using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentsHub.Hooks;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Tests.Fakes.Upgrade;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The repair a run starts with, over the shared swap-journal fixtures: none goes on, finished removes the files and goes
///     on, cut and unreadable repair only (default-deny: what is registered is started, nothing else runs).
/// </summary>
public sealed class SwapRepairTests
{
    [Fact]
    public async Task EverySharedFixture_RepairByState()
    {
        var fixtures = Fixtures();
        Assert.Equal(23, fixtures.Count);
        List<Fixture> finished = [];
        foreach (var f in fixtures)
        {
            using var world = new UpgradeWorld();
            Arrange(world, UpgradeWorld.Journal, f.Journal, f.JournalIsDirectory);
            Arrange(world, UpgradeWorld.Journal + ".finished", f.Mark, f.MarkIsDirectory);
            Assert.True(world.Reads.SwapJournal(UpgradeWorld.BinDir) == f.State, $"{f.Name}: SwapJournal.Read judges it {f.State}");
            var from = world.Fake.Log.Calls.Count;

            var result = await world.RunAsync();

            var calls = world.CallsFrom(from);
            var why = $"{f.Name} ({f.State}):\n{string.Join('\n', result.Lines)}";
            switch (f.State)
            {
                case SwapJournalState.None:
                    Assert.True(result.Exit == 0, why);
                    Assert.DoesNotContain(result.Lines, l => l.StartsWith("repair:", StringComparison.Ordinal));
                    if (!f.MarkIsDirectory && f.Mark is not null)
                        Assert.Contains($"file delete {UpgradeWorld.Journal}.finished", calls, StringComparer.Ordinal);
                    break;
                case SwapJournalState.Finished:
                    Assert.True(result.Exit == 0, why);
                    Assert.Contains("repair: removed the journal of a swap that had finished: nothing to repair", result.Lines, StringComparer.Ordinal);
                    finished.Add(f);
                    break;
                default:
                    // repair only: nothing published, backed up, registered or restored; the journal stays for the owner
                    Assert.True(result.Exit == 1, why);
                    Assert.Equal("a run cut in the swap could not be repaired; nothing else was done", result.State);
                    Assert.Contains(result.Lines, l => l.StartsWith($"repair: the journal {UpgradeWorld.Journal} cannot be read", StringComparison.Ordinal));
                    Assert.DoesNotContain(calls, c => c.StartsWith("process run", StringComparison.Ordinal) ||
                                                      c.StartsWith("registry write", StringComparison.Ordinal) ||
                                                      c.StartsWith("service ", StringComparison.Ordinal) && !c.StartsWith("service query", StringComparison.Ordinal) ||
                                                      c.StartsWith("file move", StringComparison.Ordinal) ||
                                                      c.StartsWith("steps ", StringComparison.Ordinal));
                    Assert.NotNull(world.Fake.Files.Stat(UpgradeWorld.Journal));
                    break;
            }
        }

        Assert.NotEmpty(finished);
        foreach (var f in finished)
        {
            await AssertFinishedOpensAsync(f, PrivateRegistration);
            await AssertFinishedOpensAsync(f, StoppedService);
        }
    }

    [Fact]
    public async Task UnreadableJournal_StoppedService_StartsWhatIsRegisteredAndStops()
    {
        using var world = new UpgradeWorld();
        world.Fake.Files.AddFile(UpgradeWorld.Journal, "not json"u8.ToArray());
        var facts = world.Fake.Services.Query(HubServiceName) ?? throw new InvalidOperationException("no service");
        world.Fake.Services.Set(facts with { State = ServiceState.Stopped, ProcessId = null });

        var result = await world.RunAsync();

        Assert.Equal(1, result.Exit);
        Assert.Contains("repair: the stopped service was started on what is registered", result.Lines, StringComparer.Ordinal);
        Assert.Equal(ServiceState.Running, world.Machine.Services.Query(HubServiceName)?.State);
        Assert.Equal(world.Golden.Environment, world.Environment());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task CutJournal_RepairPutsPreviousBack_RestoresDataOnlyWhenTheNewBuildMayHaveRun(bool newRegistered, bool restores)
    {
        using var world = new UpgradeWorld();
        const string id = "a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1";
        var previous = new HubRegistration(UpgradeWorld.LiveExe, world.Golden.Environment, UpgradeWorld.LiveDir);
        var next = new HubRegistration(Path.Join(UpgradeWorld.Stage, "AgentsHub.Core.exe"), world.Plan.NewSettings, UpgradeWorld.Stage);
        FakeUpgradeSteps.LayOut(world.Fake, UpgradeWorld.Stage, UpgradeWorld.Build);
        var snapshot = Path.Join(GoldenMachine.DataDir, "preswap", id);
        world.Fake.Files.AddFile(Path.Join(snapshot, "hub.db"), [7]);
        world.Fake.Files.AddFile(Path.Join(snapshot, "seq.txt"), "10"u8.ToArray());
        var entry = SwapJournalFile.New(id, FakeMachine.Start, previous, next);
        entry["snapshot"] = snapshot;
        entry["started"] = true;
        world.Fake.Files.AddFile(UpgradeWorld.Journal, Encoding.UTF8.GetBytes(entry.ToJsonString()));
        if (newRegistered)
        {
            // killed after the private start: the new build ran on the live database
            var @private = next.Private(id);
            world.Fake.Registry.Set(RegisteredService.Key, "Environment", @private.Environment.ToArray());
            var facts = world.Fake.Services.Query(HubServiceName) ?? throw new InvalidOperationException("no service");
            world.Fake.Services.Set(facts with { ImagePath = @private.BinPath });
        }

        var result = await world.RunAsync();

        Assert.Equal(1, result.Exit);
        Assert.StartsWith("repair only: the swap an earlier run left was undone and the last verified version serves again", result.State,
            StringComparison.Ordinal);
        Assert.Equal(world.Golden.Environment, world.Environment());
        Assert.Equal(UpgradeWorld.LiveExe, world.Machine.Services.Query(HubServiceName)?.ImagePath);
        Assert.Null(world.Fake.Files.Stat(UpgradeWorld.Journal));
        var moved = world.Fake.Files.Stat(Path.Join(GoldenMachine.DataDir, "failed-swap", id, "hub.db")) is not null;
        Assert.Equal(restores, moved);
        if (!restores)
            Assert.Contains("repair: the new registration never ran: the database is as the previous build left it, not restored", result.Lines,
                StringComparer.Ordinal);
    }

    private const string HubServiceName = "AgentsHub";

    /// <summary>A finished swap whose service is registered private or not running: the run only opens it, never goes on.</summary>
    private static async Task AssertFinishedOpensAsync(Fixture f, Action<UpgradeWorld> arrange)
    {
        using var world = new UpgradeWorld();
        Arrange(world, UpgradeWorld.Journal, f.Journal, f.JournalIsDirectory);
        Arrange(world, UpgradeWorld.Journal + ".finished", f.Mark, f.MarkIsDirectory);
        arrange(world);

        var result = await world.RunAsync();

        var why = $"{f.Name} ({arrange.Method.Name}):\n{string.Join('\n', result.Lines)}";
        Assert.True(result.Exit == 1, why);
        Assert.True(result.Lines.Any(l => l.StartsWith("repair: COMMITTED, NOT OPEN", StringComparison.Ordinal) ||
                                          l.StartsWith("repair: the committed swap was not open", StringComparison.Ordinal)), why);
        Assert.DoesNotContain("repair: removed the journal of a swap that had finished: nothing to repair", result.Lines, StringComparer.Ordinal);
    }

    private static void PrivateRegistration(UpgradeWorld world)
    {
        var @private = new HubRegistration(UpgradeWorld.LiveExe, world.Golden.Environment, UpgradeWorld.LiveDir).Private("f1f1f1f1f1f1f1f1f1f1f1f1f1f1f1f1");
        world.Fake.Registry.Set(RegisteredService.Key, "Environment", @private.Environment.ToArray());
    }

    private static void StoppedService(UpgradeWorld world)
    {
        var facts = world.Fake.Services.Query(HubServiceName) ?? throw new InvalidOperationException("no service");
        world.Fake.Services.Set(facts with { State = ServiceState.Stopped, ProcessId = null });
    }

    private static void Arrange(UpgradeWorld world, string path, string? text, bool isDirectory)
    {
        if (isDirectory)
            world.Fake.Files.AddDirectory(path);
        else if (text is not null)
            world.Fake.Files.AddFile(path, Encoding.UTF8.GetBytes(text));
    }

    private static List<Fixture> Fixtures([CallerFilePath] string here = "")
    {
        var path = Path.GetFullPath(Path.Join(Path.GetDirectoryName(here), "..", "Fixtures", "swap-journal-fixtures.json"));
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return
        [
            .. doc.RootElement.GetProperty("cases").EnumerateArray().Select(c => new Fixture(
                c.GetProperty("name").GetString() ?? "",
                Text(c, "journal"),
                Text(c, "mark"),
                Flag(c, "journalIsDirectory"),
                Flag(c, "markIsDirectory"),
                Enum.Parse<SwapJournalState>(c.GetProperty("state").GetString() ?? "", ignoreCase: true))),
        ];
    }

    private static string? Text(JsonElement c, string name)
    {
        return c.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static bool Flag(JsonElement c, string name)
    {
        return c.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }

    private sealed record Fixture(string Name, string? Journal, string? Mark, bool JournalIsDirectory, bool MarkIsDirectory, SwapJournalState State);
}
