using AgentsHub.TestSupport;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public sealed class TaskAcceptanceVerbTests : IDisposable
{
    private const string Acceptance = "AC1: WHEN x THEN y. check: test z\n\nAC2: WHEN a THEN b. check: test c\n";

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-acceptance-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private string AcceptanceFile(string text)
    {
        var path = Path.Combine(_root, "acceptance.md");
        File.WriteAllText(path, text);
        return path;
    }

    private static FakeHub HubAt(Func<long> current)
    {
        return new FakeHub
        {
            Replies =
            {
                ["Show"] = _ =>
                {
                    var task = FakeHub.Info("DM-1", revision: current());
                    task.Acceptance = "AC1: old\nAC2: older";
                    return new ShowReply { Items = { new ShowItem { Task = task } } };
                },
                ["Update"] = m => ((UpdateRequest)m).ExpectedRevision == current()
                    ? new UpdateReply { Task = FakeHub.Info("DM-1", revision: current() + 1) }
                    : throw new RpcException(new Status(StatusCode.Aborted, "task 1 was changed by another write"))
            }
        };
    }

    private static UpdateRequest Sent(FakeHub hub)
    {
        return Assert.IsType<UpdateRequest>(Assert.Single(hub.Calls, c => string.Equals(c.Rpc, "Update", StringComparison.Ordinal)).Request);
    }

    [Fact]
    public async Task Update_AcceptanceFile_SendsTheFileText_CrlfAsLf()
    {
        var hub = new FakeHub();
        var file = AcceptanceFile("AC1: WHEN x THEN y.\r\nAC2: WHEN a THEN b.\r\n");

        var (exit, output, error) = await hub.RunAsync("update", "DM-1", "--rev", "1", "--acceptance-file", file);

        Assert.Equal((0, "updated: DM-1 rev 2\n", ""), (exit, output, error));
        var r = hub.One<UpdateRequest>("Update");
        Assert.Equal((1L, "AC1: WHEN x THEN y.\nAC2: WHEN a THEN b."), (r.ExpectedRevision, r.Acceptance));
    }

    [Fact]
    public async Task Update_AcceptanceWithoutRev_ReadsTheRevision_WritesAtIt()
    {
        var hub = HubAt(() => 5);

        var (exit, output, error) = await hub.RunAsync("update", "DM-1", "--acceptance", "AC1: x");

        Assert.Equal((0, "updated: DM-1 rev 6\n", "replacing acceptance at rev 5: AC1: old\n"), (exit, output, error));
        Assert.Equal(["Show", "Update"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
        var r = Sent(hub);
        Assert.Equal((5L, "AC1: x"), (r.ExpectedRevision, r.Acceptance));
    }

    [Fact]
    public async Task Update_AcceptanceWithoutRev_TaskWithoutAcceptance_NamesNone()
    {
        var hub = HubAt(() => 3);
        hub.Replies["Show"] = _ => new ShowReply { Items = { new ShowItem { Task = FakeHub.Info("DM-1", revision: 3) } } };

        var (exit, _, error) = await hub.RunAsync("update", "DM-1", "--acceptance", "AC1: x");

        Assert.Equal((0, "replacing acceptance at rev 3: (none)\n"), (exit, error));
    }

    [Fact]
    public async Task Update_AcceptanceWithRev_NamesNothing()
    {
        var hub = new FakeHub();

        var (exit, _, error) = await hub.RunAsync("update", "DM-1", "--rev", "1", "--acceptance", "AC1: x");

        Assert.Equal((0, ""), (exit, error));
    }

    [Fact]
    public async Task Update_AcceptanceWithoutRev_NoSuchTask_Refused_SendsNoUpdate()
    {
        var hub = new FakeHub { Replies = { ["Show"] = _ => new ShowReply() } };

        var (exit, output, error) = await hub.RunAsync("update", "DM-9", "--acceptance", "AC1: x");

        Assert.Equal((1, "", "error: no task DM-9\n"), (exit, output, error));
        Assert.Equal(["Show"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Update_InlineAcceptance_CrlfSentUnchanged()
    {
        var hub = new FakeHub();

        await hub.RunAsync("update", "DM-1", "--rev", "1", "--acceptance", "AC1: x\r\nAC2: y");

        Assert.Equal("AC1: x\r\nAC2: y", hub.One<UpdateRequest>("Update").Acceptance);
    }

    [Fact]
    public async Task Update_AcceptanceFileWithoutRev_ConcurrentChangeAfterTheRead_RefusedAsStale()
    {
        // another write lands between the CLI's read (rev 5) and its update: the hub is at 6 when the update arrives
        long current = 5;
        var hub = HubAt(() => current);
        var read = hub.Replies["Show"];
        hub.Replies["Show"] = m =>
        {
            var reply = read(m);
            current = 6;
            return reply;
        };
        var file = AcceptanceFile("AC1: x\n");

        var (exit, _, error) = await hub.RunAsync("update", "DM-1", "--acceptance-file", file);

        Assert.Equal((1, "replacing acceptance at rev 5: AC1: old\n"
                         + "error: DM-1 changed since rev 5 - re-read with aghub show DM-1\n"), (exit, error));
        Assert.Equal(5L, Sent(hub).ExpectedRevision);
    }

    [Theory]
    [InlineData("--title", "t")]
    [InlineData("--desc", "d")]
    [InlineData("--p", "P1")]
    public async Task Update_OtherFieldWithoutRev_Exit2_SendsNothing(string option, string value)
    {
        var hub = new FakeHub();

        var alone = await hub.RunAsync("update", "DM-1", option, value);
        var beside = await hub.RunAsync("update", "DM-1", option, value, "--acceptance", "AC1: x");

        Assert.Equal((2, 2), (alone.Exit, beside.Exit));
        Assert.Contains("--rev", beside.Error, StringComparison.Ordinal);
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task Update_AcceptanceAndAcceptanceFile_Exit2_SendsNothing()
    {
        var hub = new FakeHub();
        var file = AcceptanceFile("AC1: x");

        var (exit, _, error) = await hub.RunAsync("update", "DM-1", "--acceptance", "a", "--acceptance-file", file);

        Assert.Equal(2, exit);
        Assert.Contains("not both", error, StringComparison.Ordinal);
        Assert.Empty(hub.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Update_AcceptanceFileMissing_Exit2_SendsNothing(bool withRev)
    {
        var hub = new FakeHub();
        var missing = Path.Combine(_root, "absent.md");
        string[] rev = withRev ? ["--rev", "1"] : [];

        var (exit, _, error) = await hub.RunAsync(["update", "DM-1", .. rev, "--acceptance-file", missing]);

        Assert.Equal(2, exit);
        Assert.Contains("cannot read --acceptance-file", error, StringComparison.Ordinal);
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task Add_Acceptance_CarriedInTheRequest()
    {
        var hub = new FakeHub { Replies = { ["Add"] = _ => new AddReply { Task = FakeHub.Info("DM-9") } } };

        await hub.RunAsync("add", "--title", "t", "--p", "P1", "--acceptance", Acceptance);
        await hub.RunAsync("add", "--title", "u");

        var (first, second) = ((AddRequest)hub.Calls[0].Request, (AddRequest)hub.Calls[1].Request);
        Assert.Equal((true, Acceptance), (first.HasAcceptance, first.Acceptance));
        Assert.False(second.HasAcceptance);
    }

    [Fact]
    public async Task Add_Acceptance_HubReplyWithoutIt_WarnsOnStderr_StdoutUnchanged()
    {
        // an old hub ignores proto field 13: its reply's task carries no acceptance
        var hub = new FakeHub { Replies = { ["Add"] = _ => new AddReply { Task = FakeHub.Info("DM-9") } } };

        var dropped = await hub.RunAsync("add", "--title", "t", "--p", "P1", "--acceptance", Acceptance);
        var plain = await hub.RunAsync("add", "--title", "u");
        hub.Replies["Add"] = _ =>
        {
            var task = FakeHub.Info("DM-10");
            task.Acceptance = Acceptance;
            return new AddReply { Task = task };
        };
        var kept = await hub.RunAsync("add", "--title", "v", "--p", "P1", "--acceptance", Acceptance);

        Assert.Equal((0, "created: DM-9\n", "warning: the hub did not store the acceptance of DM-9 (an older hub); "
                                            + "set it with aghub update DM-9 --rev <rev> --acceptance \"...\"\n"),
            dropped);
        Assert.Equal((0, "created: DM-9\n", ""), plain);
        Assert.Equal((0, "created: DM-10\n", ""), kept);
    }

    [Fact]
    public async Task Close_TaskWithAcceptance_ListsEachItem_StillCloses()
    {
        var withAc = FakeHub.Info("DM-1", "done");
        withAc.Acceptance = Acceptance;
        var hub = new FakeHub
        {
            Replies = { ["SetStatus"] = _ => new SetStatusReply { Tasks = { withAc, FakeHub.Info("DM-2", "done") } } }
        };

        var (exit, output, error) = await hub.RunAsync("close", "DM-1", "DM-2", "--outcome", "shipped in abc1234");

        Assert.Equal((0, "closed[2]{id,status}:\n  DM-1,done\n  DM-2,done\n"), (exit, output));
        Assert.Equal(
            "acceptance of DM-1 - state per item what was checked or dropped (aghub note DM-1 \"AC1 checked by ...; AC2 dropped: ...\"):\n"
            + "  AC1: WHEN x THEN y. check: test z\n  AC2: WHEN a THEN b. check: test c\n", error);
    }

    [Fact]
    public async Task Close_TaskWithoutAcceptance_PrintsNothingExtra()
    {
        var hub = new FakeHub
        { Replies = { ["SetStatus"] = _ => new SetStatusReply { Tasks = { FakeHub.Info("DM-1", "done") } } } };

        var (exit, _, error) = await hub.RunAsync("close", "DM-1", "--outcome", "shipped in abc1234");

        Assert.Equal((0, ""), (exit, error));
    }
}