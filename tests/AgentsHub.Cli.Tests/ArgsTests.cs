using System.Globalization;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public partial class ArgsTests
{
    [Theory]
    [InlineData("Ready", "ready")]
    [InlineData("List", "list")]
    [InlineData("Show", "show DM-1 --explain")]
    [InlineData("Add", "add --title t")]
    [InlineData("Update", "update DM-1 --rev 2 --title t")]
    [InlineData("Note", "note DM-1 --text t")]
    [InlineData("Claim", "claim DM-1")]
    [InlineData("Release", "release DM-1 --force")]
    [InlineData("SetStatus", "close DM-1 --outcome o --write")]
    [InlineData("SetStatus", "close DM-1 --outcome o")]
    [InlineData("Label", "label DM-1 needs-owner --remove")]
    [InlineData("Link", "link DM-1 blocks DM-2")]
    [InlineData("Unlink", "link --remove 17")]
    [InlineData("Find", "find pipe --all-projects --tasks-only")]
    [InlineData("FindAll", "find pipe --all-projects")]
    [InlineData("Capsule", "capsule")]
    [InlineData("RepairBlocked", "repair-blocked")]
    [InlineData("ProjectAdd", @"project add --key AG --name Hub --path C:\work\hub --work")]
    [InlineData("RepoAdd", @"repo add --project AG --path C:\work\hub2")]
    [InlineData("Projects", "projects")]
    public async Task EachVerb_SendsOneCallOfItsRpc(string rpc, string commandLine)
    {
        var hub = new FakeHub();
        var (exit, _, error) = await hub.RunAsync(commandLine.Split(' '));
        Assert.True(exit == 0, error);
        Assert.Equal(rpc, Assert.Single(hub.Calls).Rpc);
    }

    [Fact]
    public async Task Envelope_ComesFromTheEnvironment_AndTheCwdOption()
    {
        var hub = new FakeHub
        { Env = { ["CLAUDE_CONFIG_DIR"] = @"D:\profiles\.claude-second\", ["AI_AGENT"] = "codex" } };
        await hub.RunAsync("ready", "--cwd", @"C:\work\other");
        var e = hub.One<ReadyRequest>("Ready").Envelope;
        Assert.Equal(("s1", ".claude-second", "codex", @"C:\work\other", ""),
            (e.Session, e.Account, e.Agent, e.Cwd, e.IdempotencyKey));
    }

    [Fact]
    public void Envelope_Defaults_AccountDefault_AgentOwner()
    {
        var e = CallerEnvelope.FromEnvironment(_ => null, FakeHub.Repo);
        Assert.Equal(("", "default", "owner", FakeHub.Repo), (e.Session, e.Account, e.Agent, e.Cwd));
    }

    [Fact]
    public async Task EachWrite_GetsItsOwnVersion7Key_AReadNone()
    {
        var hub = new FakeHub();
        await hub.RunAsync("add", "--title", "a");
        await hub.RunAsync("add", "--title", "b");
        await hub.RunAsync("ready");
        var keys = hub.Calls.Select(c =>
                ((Envelope)c.Request.Descriptor.FindFieldByName("envelope").Accessor.GetValue(c.Request))
                .IdempotencyKey)
            .ToList();
        Assert.Equal(7, Guid.Parse(keys[0]).Version);
        Assert.NotEqual(keys[0], keys[1], StringComparer.Ordinal);
        Assert.Equal("", keys[2]);
    }

    [Fact]
    public async Task BareNumber_IsSentAsTyped_WithTheCwd()
    {
        var hub = new FakeHub();
        await hub.RunAsync("show", "656");
        var r = hub.One<ShowRequest>("Show");
        Assert.Equal(("656", FakeHub.Repo), (string.Join(' ', r.Refs), r.Envelope.Cwd));
    }

    [Fact]
    public async Task AddAlias_MapsToTheNativeRequest_PlusTheContextNote()
    {
        var alias = new FakeHub();
        var native = new FakeHub();
        await alias.RunAsync("add", "--item", "Fix the pipe ACL. It is open to all.", "--context", "seen in review",
            "--size", "S", "--write");
        await native.RunAsync("add", "--title", "Fix the pipe ACL.", "--desc", "Fix the pipe ACL. It is open to all.",
            "--size", "S");
        var a = alias.One<AddRequest>("Add");
        var n = native.One<AddRequest>("Add");
        Assert.Equal(["context: seen in review"], a.Notes);
        a.Notes.Clear();
        a.Envelope = n.Envelope = null;
        Assert.Equal(n, a);
    }

    [Fact]
    public async Task ItemFile_IsTheItem()
    {
        var file = Path.Combine(Path.GetTempPath(), $"aghub-item-{Guid.NewGuid():N}.md");
        await File.WriteAllTextAsync(file, "**#12 Bold lead.** body text\nsecond line",
            TestContext.Current.CancellationToken);
        try
        {
            var hub = new FakeHub();
            await hub.RunAsync("add", "--item-file", file, "--context", "c", "--size", "M", "--write");
            var r = hub.One<AddRequest>("Add");
            Assert.Equal(("Bold lead.", "**#12 Bold lead.** body text\nsecond line", "M"),
                (r.Title, r.Description, r.Size));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task CloseAlias_IsOneSetStatus_WithEveryRef_TheReason_AndTheWhereNote()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["SetStatus"] = _ => new SetStatusReply
                    { Tasks = { FakeHub.Info("DM-656", "done"), FakeHub.Info("DM-2", "done") } }
            }
        };
        var (exit, output, error) = await hub.RunAsync("close", "656", "DM-2", "--outcome", "shipped in abc1234",
            "--where", "src/x.cs",
            "--write", "--stage", "--docs", @"D:\docs");
        var r = hub.One<SetStatusRequest>("SetStatus");
        Assert.Equal(0, exit);
        Assert.Equal(("656 DM-2", "done", "shipped in abc1234", "where: src/x.cs"),
            (string.Join(' ', r.Refs), r.Status, r.Reason, r.Note));
        Assert.False(r.HasExpectedRevision);
        Assert.Equal("closed[2]{id,status}:\n  DM-656,done\n  DM-2,done\n", output);
        Assert.Equal("", error);
    }

    /// <summary>
    ///     Runs <paramref name="run" /> with today's local date, read once; again when midnight passed during the run, so the
    ///     CLI's
    ///     own clock read and this one name the same day.
    /// </summary>
    private static async Task<T> OnOneDayAsync<T>(Func<DateTimeOffset, Task<T>> run)
    {
        while (true)
        {
            var today = TimeProvider.System.GetLocalNow();
            var result = await run(today);
            if (TimeProvider.System.GetLocalNow().Date == today.Date)
                return result;
        }
    }

    private static string Day(DateTimeOffset at)
    {
        return at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    [Theory]
    [InlineData(-1, "--write")]
    [InlineData(1, "--write")]
    [InlineData(-1, "--stage")]
    public async Task CloseDate_NotToday_IsRefused_TheCloseTimeIsAlwaysNow(int days, string flag)
    {
        var (hub, today, date, (exit, output, error)) = await OnOneDayAsync(async now =>
        {
            var hub = new FakeHub();
            var date = Day(now.AddDays(days));
            return (hub, Day(now), date, await hub.RunAsync("close", "DM-1", "--outcome", "o", "--date", date, flag));
        });
        Assert.Equal((2, ""), (exit, output));
        Assert.Empty(hub.Calls);
        Assert.Equal($"error: --date {date} is not today ({today}): the close time is always now; drop --date\n",
            error);
    }

    [Fact]
    public async Task CloseDate_Today_IsAccepted_AndSendsNothingExtra()
    {
        var (hub, (exit, _, error)) = await OnOneDayAsync(async now =>
        {
            var hub = new FakeHub();
            return (hub,
                await hub.RunAsync("close", "DM-1", "--outcome", "shipped in abc1234", "--date", Day(now), "--write"));
        });
        Assert.Equal((0, ""), (exit, error));
        var request = hub.One<SetStatusRequest>("SetStatus");
        Assert.Equal(("done", "shipped in abc1234", false), (request.Status, request.Reason, request.HasNote));
    }

    [Fact]
    public async Task StaleRevision_NamesTheHubsDisplayId_NotTheTypedRef()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["Update"] = _ =>
                    throw new RpcException(new Status(StatusCode.Aborted, "task 7 was changed by another write")),
                ["Show"] = _ => new ShowReply { Items = { new ShowItem { Task = FakeHub.Info("DM-12") } } }
            }
        };
        var (exit, _, error) = await hub.RunAsync("update", "dm-12", "--rev", "2", "--title", "t");
        Assert.Equal((1, "error: DM-12 changed since rev 2 - re-read with aghub show DM-12\n"), (exit, error));
    }

    [Theory]
    [InlineData("--json hook prompt", "prompt")]
    [InlineData("--cwd C:\\x --json hook end --verbose", "end --verbose")]
    [InlineData("hook session-start", "session-start")]
    [InlineData("hook", "")]
    public void HookArgs_AfterGlobalOptions_AreTheHookRun(string commandLine, string expected)
    {
        Assert.Equal(expected, string.Join(' ', Aghub.HookArgs(commandLine.Split(' '))!));
    }

    [Theory]
    [InlineData("--json hook --help")]
    [InlineData("hook prompt -h")]
    [InlineData("--cwd hook prompt")]
    [InlineData("ready --json")]
    [InlineData("show hook")]
    public void HookArgs_HelpOrAnotherVerb_GoesToTheParser(string commandLine)
    {
        Assert.Null(Aghub.HookArgs(commandLine.Split(' ')));
    }

    [Fact]
    public async Task Noted_EchoesTheHubsDisplayId_NotTheTypedRef()
    {
        var hub = new FakeHub { Replies = { ["Note"] = _ => new NoteReply { NoteId = 3, DisplayId = "DM-12" } } };
        var (exit, output, _) = await hub.RunAsync("note", "12", "--text", "t");
        Assert.Equal((0, "noted: DM-12\n"), (exit, output));
    }

    [Fact]
    public async Task Linked_EchoesTheHubsDisplayIds_NotTheTypedRefs()
    {
        var hub = new FakeHub
        { Replies = { ["Link"] = _ => new LinkReply { LinkId = 7, From = "DM-1", To = "DM-2" } } };
        var (exit, output, _) = await hub.RunAsync("link", "1", "blocks", "#2");
        Assert.Equal((0, "linked: DM-1 blocks DM-2 (link 7)\n"), (exit, output));
    }

    [Fact]
    public async Task Help_ListsTheHookVerbs()
    {
        var hub = new FakeHub();
        var (exit, output, _) = await hub.RunAsync("--help");
        Assert.Equal(0, exit);
        Assert.Matches(@"\n\s+hook\s", output);
        var (_, hook, _) = await hub.RunAsync("hook", "--help");
        Assert.All(["session-start", "prompt", "end"], verb => Assert.Matches($@"\n\s+{verb}\s", hook));
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task CloseDrop_SendsDropped_WithoutAWhereNote()
    {
        var hub = new FakeHub();
        await hub.RunAsync("close", "DM-1", "--outcome", "superseded", "--drop", "--write");
        var r = hub.One<SetStatusRequest>("SetStatus");
        Assert.Equal(("dropped", false), (r.Status, r.HasNote));
    }

    [Fact]
    public async Task ListDefault_IsOpen_AllIsNoFilter()
    {
        var open = new FakeHub();
        var all = new FakeHub();
        await open.RunAsync("list");
        await all.RunAsync("list", "--status", "all", "--label", "x", "--grep", "pipe", "--limit", "5", "--after", "9");
        Assert.Equal(["open"], open.One<ListRequest>("List").Statuses);
        var r = all.One<ListRequest>("List");
        Assert.Equal((0, "x", "pipe", 5, 9L), (r.Statuses.Count, r.Label, r.Grep, r.Limit, r.AfterNumber));
    }

    [Fact]
    public async Task ListDecision_IsTheNeedsOwnerLabel_OverLiveStatuses()
    {
        var hub = new FakeHub();
        await hub.RunAsync("list", "--status", "decision");
        var r = hub.One<ListRequest>("List");
        Assert.Equal(("open in_progress waiting deferred watch", "needs-owner"),
            (string.Join(' ', r.Statuses), r.Label));
    }

    [Fact]
    public async Task Update_SendsTheRevisionAndEveryGivenField()
    {
        var hub = new FakeHub();
        var (exit, output, _) = await hub.RunAsync("update", "DM-1", "--rev", "1", "--p", "P1", "--size", "L",
            "--hours", "1.5", "--defer", "2026-11-01",
            "--due", "2026-12-24", "--design", "d", "--acceptance", "a");
        var r = hub.One<UpdateRequest>("Update");
        Assert.Equal((0, "updated: DM-1 rev 2\n"), (exit, output));
        Assert.Equal((1L, "P1", "L", "1.5", "d", "a"),
            (r.ExpectedRevision, r.Priority, r.Size, r.Hours, r.Design, r.Acceptance));
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), r.DeferUntil);
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), r.DueAt);
        Assert.False(r.HasTitle);
    }

    [Theory]
    [InlineData("add --title t --size XL")]
    [InlineData("add --title t --p P5")]
    [InlineData("update DM-1 --title t")]
    [InlineData("update DM-1 --rev 1 --defer 01.11.2026")]
    [InlineData("update DM-1 --rev 1 --hours 1,5")]
    [InlineData("list --status closed")]
    [InlineData("add --title t --item x --write")]
    [InlineData("add --size S")]
    [InlineData("close DM-1 --write")]
    [InlineData("link DM-1 blocks")]
    [InlineData("frobnicate")]
    public async Task BadArguments_Exit2_SendNothing(string commandLine)
    {
        var hub = new FakeHub();
        var (exit, output, error) = await hub.RunAsync(commandLine.Split(' '));
        Assert.Equal(2, exit);
        Assert.Empty(hub.Calls);
        Assert.Equal("", output);
        Assert.StartsWith("error: ", error);
    }

    [Theory]
    [InlineData("add --item x --context c --size S")]
    [InlineData("add --title t --context c")]
    [InlineData("note DM-1 --text t --stage")]
    [InlineData("close DM-1 --outcome o --stage")]
    [InlineData("close DM-1 --outcome o --docs D:\\docs")]
    public async Task AliasWithoutWrite_IsDryRun_SendsNothing(string commandLine)
    {
        var hub = new FakeHub();
        var (exit, output, _) = await hub.RunAsync(commandLine.Split(' '));
        Assert.Equal(0, exit);
        Assert.Empty(hub.Calls);
        Assert.StartsWith("DRY RUN, nothing written: ", output);
        Assert.EndsWith(" - add --write\n", output);
    }

    [Theory]
    [InlineData("close DM-1 --outcome \"shipped in abc1234\"")]
    [InlineData("close DM-1 --outcome \"shipped in abc1234\" --write")]
    public async Task Close_WritesAtOnce_WriteFlagAccepted(string commandLine)
    {
        var hub = new FakeHub
        { Replies = { ["SetStatus"] = _ => new SetStatusReply { Tasks = { FakeHub.Info("DM-1", "done") } } } };
        var (exit, output, error) = await hub.RunAsync(FactVerbTests.Split(commandLine));
        Assert.Equal((0, "closed[1]{id,status}:\n  DM-1,done\n", ""), (exit, output, error));
        Assert.Equal("shipped in abc1234", hub.One<SetStatusRequest>("SetStatus").Reason);
    }

    [Theory]
    [InlineData("close DM-1 --outcome o --dry-run")]
    [InlineData("close DM-1 --outcome o --dry-run --write")]
    public async Task CloseDryRun_SendsNothing_FirstLineSaysDryRun(string commandLine)
    {
        var hub = new FakeHub();
        var (exit, output, _) = await hub.RunAsync(commandLine.Split(' '));
        Assert.Equal(0, exit);
        Assert.Empty(hub.Calls);
        Assert.StartsWith("DRY RUN, nothing written: SetStatus ", output);
        Assert.EndsWith(" - drop --dry-run to close\n", output);
    }

    [Fact]
    public async Task PositionalText_IsTheNote_TheTitle_TheOutcome()
    {
        var note = new FakeHub();
        var add = new FakeHub();
        var close = new FakeHub();

        Assert.Equal(0, (await note.RunAsync("note", "DM-1", "fixed in abc1234")).Exit);
        Assert.Equal(0, (await add.RunAsync("add", "A title", "--p", "P1")).Exit);
        Assert.Equal(0, (await close.RunAsync("close", "DM-1", "#2", "dm-3", "7", "shipped in abc1234")).Exit);

        Assert.Equal(("DM-1", "fixed in abc1234"),
            (note.One<NoteRequest>("Note").Ref, note.One<NoteRequest>("Note").Text));
        Assert.Equal(("A title", "P1"), (add.One<AddRequest>("Add").Title, add.One<AddRequest>("Add").Priority));
        var closed = close.One<SetStatusRequest>("SetStatus");
        Assert.Equal(("DM-1 #2 dm-3 7", "shipped in abc1234"), (string.Join(' ', closed.Refs), closed.Reason));
    }

    [Theory]
    [InlineData("note DM-1 \"a\" --text b", "give the note once")]
    [InlineData("note DM-1 \"\"", "the note is empty")]
    [InlineData("note DM-1 \"  \"", "the note is empty")]
    [InlineData("add \"a\" --title b", "give exactly one of")]
    [InlineData("add \"\"", "the title is empty")]
    [InlineData("close DM-1 \"a\" --outcome b", "give the outcome once")]
    [InlineData("close DM-1 \"\"", "the outcome is empty")]
    [InlineData("close DM-1 DM-2", "the outcome is required")]
    [InlineData("close DM-1", "the outcome is required")]
    public async Task PositionalText_TwiceOrEmpty_Exit2_SendsNothing(string commandLine, string message)
    {
        var hub = new FakeHub();
        var (exit, output, error) = await hub.RunAsync(FactVerbTests.Split(commandLine));
        Assert.Equal((2, ""), (exit, output));
        Assert.Empty(hub.Calls);
        Assert.Contains(message, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AfterTheSeparator_ADashedWordIsText()
    {
        var note = new FakeHub();
        var add = new FakeHub();

        var noted = await note.RunAsync("note", "DM-1", "--", "--write was missing on the close");
        var added = await add.RunAsync("add", "--p", "P1", "--", "--force is overused");

        Assert.Equal((0, "--write was missing on the close"), (noted.Exit, note.One<NoteRequest>("Note").Text));
        Assert.Equal((0, "--force is overused"), (added.Exit, add.One<AddRequest>("Add").Title));
    }

}