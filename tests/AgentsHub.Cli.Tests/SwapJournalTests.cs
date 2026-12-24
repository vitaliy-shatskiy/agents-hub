using System.Text;
using System.Text.Json;
using AgentsHub.TestSupport;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

/// <summary>The cut-swap line of the session-start hook: the journal judged as the installer judges it (the same fixture list), one line with the repair command, only for a cut swap.</summary>
public sealed class SwapJournalTests : IDisposable
{
    private const string Cut = "{\"id\":\"a1\",\"started\":true}";
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-swap-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private static IReadOnlyList<Fixture> Fixtures()
    {
        using var doc =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures",
                "swap-journal-fixtures.json")));

        static string? Text(JsonElement e, string name)
        {
            return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        static bool Flag(JsonElement e, string name)
        {
            return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        }

        return
        [
            .. doc.RootElement.GetProperty("cases").EnumerateArray()
                .Select(c => new Fixture(Text(c, "name")!, Text(c, "journal"), Text(c, "mark"),
                    Flag(c, "journalIsDirectory"), Flag(c, "markIsDirectory"), Text(c, "state")!))
        ];
    }

    private string Bin()
    {
        var bin = Path.Combine(_root, Guid.NewGuid().ToString("N"), "bin");
        Directory.CreateDirectory(bin);
        return bin;
    }

    private static void Put(string path, string? text, bool directory)
    {
        if (directory)
            Directory.CreateDirectory(path);
        else if (text is not null)
            File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    private string BinWith(string? journal, string? mark = null)
    {
        var bin = Bin();
        Put(Path.Combine(bin, SwapJournal.FileName), journal, false);
        Put(Path.Combine(bin, SwapJournal.FileName + ".finished"), mark, false);
        return bin;
    }

    [Fact]
    public void Read_SharedFixtures_JudgesEachAsTheInstallerDoes()
    {
        var fixtures = Fixtures();
        Assert.True(fixtures.Count >= 20, $"the fixture list was read: {fixtures.Count} cases");
        var wrong = new List<string>();
        foreach (var f in fixtures)
        {
            var bin = Bin();
            Put(Path.Combine(bin, SwapJournal.FileName), f.Journal, f.JournalIsDirectory);
            Put(Path.Combine(bin, SwapJournal.FileName + ".finished"), f.Mark, f.MarkIsDirectory);
            var state = SwapJournal.Read(bin);
            if (state != Enum.Parse<SwapJournalState>(f.State, true))
                wrong.Add($"{f.Name}: expected {f.State}, got {state}");
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void Read_JournalHeldOpen_IsUnreadable()
    {
        var bin = BinWith(Cut);
        using (File.Open(Path.Combine(bin, SwapJournal.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(SwapJournalState.Unreadable, SwapJournal.Read(bin));
        }
    }

    [Fact]
    public void Read_MarkHeldOpen_IsUnreadable()
    {
        var bin = BinWith("{\"id\":\"a1\"}", "a1");
        using (File.Open(Path.Combine(bin, SwapJournal.FileName + ".finished"), FileMode.Open, FileAccess.Read,
                   FileShare.None))
        {
            Assert.Equal(SwapJournalState.Unreadable, SwapJournal.Read(bin));
        }
    }

    [Theory]
    [InlineData(@"C:\ProgramData\AgentsHub\bin\current\cli\", @"C:\ProgramData\AgentsHub\bin")]
    [InlineData(@"C:\ProgramData\AgentsHub\bin\v7\cli", @"C:\ProgramData\AgentsHub\bin")]
    [InlineData(@"C:\cli\", null)]
    public void BinDirOf_TheCliBesideTheService_IsTwoLevelsUp(string baseDirectory, string? bin)
    {
        Assert.Equal(bin, SwapJournal.BinDirOf(baseDirectory));
    }

    [Fact]
    public void RepairLine_CutSwap_NamesTheJournalAndTheElevatedRepair()
    {
        var bin = BinWith(Cut);
        var dataDir = Path.GetDirectoryName(bin)!;

        var line = SwapJournal.RepairLine(bin, name => string.Equals(name, "ProgramData", StringComparison.Ordinal) ? Path.GetDirectoryName(dataDir) : null);

        Assert.Equal(
            $"hub: an upgrade was cut inside its swap ({Path.Combine(bin, SwapJournal.FileName)}): the hub may be down or on an unverified build - repair it in an elevated terminal at the Agents Hub checkout: aghub install --data-dir \"{dataDir}\" --apply",
            line);
    }

    [Fact]
    public void RepairLine_DefaultDataDir_LeavesTheParameterOut()
    {
        var programData = Path.Combine(_root, "pd");
        var bin = Path.Combine(programData, "AgentsHub", "bin");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, SwapJournal.FileName), Cut);

        var line = SwapJournal.RepairLine(bin, name => string.Equals(name, "ProgramData", StringComparison.Ordinal) ? programData : null);

        Assert.EndsWith(": aghub install --apply", line);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("{\"id\":\"a1\"}", "a1")]
    [InlineData("not json", null)]
    public void RepairLine_AnyOtherState_IsNull(string? journal, string? mark)
    {
        Assert.Null(SwapJournal.RepairLine(BinWith(journal, mark), _ => null));
    }

    [Fact]
    public void RepairLine_NoBinDirectory_IsNull()
    {
        Assert.Null(SwapJournal.RepairLine(null, _ => null));
    }

    private FakeHub Hub(bool up)
    {
        var hub = new FakeHub();
        hub.Env["LOCALAPPDATA"] = Path.Combine(_root, "local");
        if (up)
            hub.Replies["SessionStart"] = _ => new CapsuleReply
            { Text = "capsule:\n  project: DM\n", ProjectKey = "DM" };
        else
            hub.Replies["SessionStart"] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "no pipe"));
        return hub;
    }

    private static async Task<(string Out, string Error)> StartAsync(FakeHub hub, string bin)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new CliHost(output, error, name => hub.Env.GetValueOrDefault(name), hub.CurrentDirectory, () => hub,
            HubBinDir: bin);
        var stdin = JsonSerializer.Serialize(new
        {
            session_id = "s-swap", cwd = FakeHub.Repo, hook_event_name = "SessionStart", source = "startup", model = "m"
        });
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdin));
        await HookCommand.RunAsync(["session-start"], input, host, TestContext.Current.CancellationToken);
        return (output.ToString(), error.ToString());
    }

    private static string Context(string stdout)
    {
        using var doc = JsonDocument.Parse(stdout);
        return doc.RootElement.GetProperty("hookSpecificOutput").GetProperty("additionalContext").GetString() ?? "";
    }

    private static string Line(string bin)
    {
        return SwapJournal.RepairLine(bin, _ => null)!;
    }

    [Fact]
    public async Task SessionStart_CutSwap_HubDown_PrintsTheLineAlone()
    {
        var bin = BinWith(Cut);

        var run = await StartAsync(Hub(false), bin);

        Assert.Equal(Line(bin) + "\n", Context(run.Out));
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task SessionStart_CutSwap_HubDownWithACachedCapsule_PrintsTheLineFirst()
    {
        var hub = Hub(false);
        CapsuleCache.For(name => hub.Env.GetValueOrDefault(name))!.Write(null, "capsule:\n  project: DM\n");
        var bin = BinWith(Cut);

        var context = Context((await StartAsync(hub, bin)).Out);

        Assert.StartsWith(Line(bin) + "\nstale: hub unavailable, capsule of ", context);
        Assert.EndsWith("\ncapsule:\n  project: DM\n", context);
    }

    [Fact]
    public async Task SessionStart_CutSwap_HubUp_PrintsTheLineBeforeTheCapsule()
    {
        var bin = BinWith(Cut);

        var run = await StartAsync(Hub(true), bin);

        Assert.Equal(Line(bin) + "\ncapsule:\n  project: DM\n", Context(run.Out));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("{\"id\":\"a1\"}", "a1")]
    [InlineData("not json", null)]
    public async Task SessionStart_NoCutSwap_HubUp_PrintsTheCapsuleAsItIs(string? journal, string? mark)
    {
        var run = await StartAsync(Hub(true), BinWith(journal, mark));

        Assert.Equal("capsule:\n  project: DM\n", Context(run.Out));
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task SessionStart_FinishedSwap_HubDown_PrintsTheReopenLine()
    {
        var bin = BinWith("{\"id\":\"a1\"}", "a1");

        var run = await StartAsync(Hub(false), bin);

        Assert.Equal(
            $"hub: the hub is down and the last upgrade may not have reopened it ({Path.Combine(bin, SwapJournal.FileName)}): its swap was committed - repair it in an elevated terminal at the Agents Hub checkout: aghub install --data-dir \"{Path.GetDirectoryName(bin)}\" --apply\n",
            Context(run.Out));
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task SessionStart_HubDown_GarbageJournal_PrintsNothing()
    {
        var run = await StartAsync(Hub(false), BinWith("not json"));

        Assert.Equal("", run.Out);
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task SessionStart_HubDown_JournalHeldOpen_PrintsNothing()
    {
        var bin = BinWith("{\"id\":\"a1\"}", "a1");
        using var hold = File.Open(Path.Combine(bin, SwapJournal.FileName), FileMode.Open, FileAccess.Read,
            FileShare.None);

        var run = await StartAsync(Hub(false), bin);

        Assert.Equal("", run.Out);
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task SessionStart_HubDownWithACleanJournal_PrintsNoRepairLine()
    {
        var run = await StartAsync(Hub(false), BinWith(null));

        Assert.Equal("", run.Out);
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task SessionStart_JournalHeldOpen_PrintsTheCapsuleAndNoError()
    {
        var bin = BinWith(Cut);
        using var hold = File.Open(Path.Combine(bin, SwapJournal.FileName), FileMode.Open, FileAccess.Read,
            FileShare.None);

        var run = await StartAsync(Hub(true), bin);

        Assert.Equal("capsule:\n  project: DM\n", Context(run.Out));
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task SessionStart_CutSwap_FullCapsule_StaysWithinTheCapAndAcksNothing()
    {
        var hub = Hub(true);
        var capsule = string.Concat(Enumerable.Repeat(new string('c', 99) + "\n",
            (CapsuleLimits.Cap - CapsuleLimits.StaleReserve) / 100));
        hub.Replies["SessionStart"] = _ => new CapsuleReply { Text = capsule, ProjectKey = "DM", LastSeq = 9 };
        var bin = BinWith(Cut);

        var context = Context((await StartAsync(hub, bin)).Out);

        Assert.StartsWith(Line(bin) + "\n", context);
        Assert.True(context.Length <= CapsuleLimits.Cap, $"{context.Length} characters");
        Assert.DoesNotContain(hub.Calls, c => string.Equals(c.Rpc, "AckCapsule", StringComparison.Ordinal));
    }

    private sealed record Fixture(
        string Name,
        string? Journal,
        string? Mark,
        bool JournalIsDirectory,
        bool MarkIsDirectory,
        string State);
}