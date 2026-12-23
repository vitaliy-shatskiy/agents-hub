using System.Text.Json;
using AgentsHub.Cli.Import;
using Google.Protobuf;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public partial class ArgsTests
{
    [Theory]
    [InlineData("close DM-1 DM3", "did you mean DM-3?")]
    [InlineData("close DM-1 dm-", "did you mean DM-<number>?")]
    [InlineData("close dm-1 dm12", "did you mean DM-12?")]
    public async Task Close_MistypedLastId_Exit2_DidYouMean(string commandLine, string hint)
    {
        await RefusedWithHintAsync(commandLine, hint);
    }

    [Theory]
    [InlineData("close DM-1 abc1234", "abc1234")]
    [InlineData("close DM-1 Fixed", "Fixed")]
    public async Task Close_OneWordOutcome_NotAnId_IsTheOutcome(string commandLine, string reason)
    {
        var hub = new FakeHub();
        Assert.Equal(0, (await hub.RunAsync(commandLine.Split(' '))).Exit);
        Assert.Equal(reason, hub.One<SetStatusRequest>("SetStatus").Reason);
    }

    /// <summary>The order close refuses in: a date that is not today, then the last word judged as an id, then the outcome file; with an outcome option the file read decides. Exit 2, nothing sent.</summary>
    [Theory]
    [InlineData("close DM-1 DM3 --date {yesterday}", "is not today")]
    [InlineData("close DM-1 --outcome-file {missing} --date {yesterday}", "is not today")]
    [InlineData("close DM-1 DM3 --outcome-file {missing}", "cannot read --outcome-file")]
    [InlineData("close DM-1 DM3 --outcome-file {missing} --outcome o", "give --outcome or --outcome-file, not both")]
    public async Task Close_RefusalOrder_DateThenIdThenOutcomeFile(string commandLine, string message)
    {
        var yesterday = Day(TimeProvider.System.GetLocalNow().AddDays(-1));
        var missing = Path.Combine(Path.GetTempPath(), $"aghub-no-such-{Guid.NewGuid():N}.md");
        var hub = new FakeHub();

        var (exit, output, error) = await hub.RunAsync(commandLine.Replace("{yesterday}", yesterday, StringComparison.Ordinal)
            .Replace("{missing}", missing, StringComparison.Ordinal).Split(' '));

        Assert.Equal((2, ""), (exit, output));
        Assert.Empty(hub.Calls);
        Assert.Contains(message, error, StringComparison.Ordinal);
        Assert.DoesNotContain("did you mean", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nte DM-1 --text t", "did you mean 'note'?")]
    [InlineData("add --title t --labels x", "did you mean '--label'?")]
    [InlineData("list --stauts open", "did you mean '--status'?")]
    [InlineData("show DM-1 --jsn", "did you mean '--json'?")]
    [InlineData("repo list", "repo takes: add")]
    [InlineData("close DM-1 --outcom x", "did you mean '--outcome'?")]
    [InlineData("note DM-1 --txt hello", "did you mean '--text'?")]
    public async Task UnknownVerbOrOption_DidYouMean_Exit2(string commandLine, string hint)
    {
        await RefusedWithHintAsync(commandLine, hint);
    }

    private static async Task RefusedWithHintAsync(string commandLine, string hint)
    {
        var hub = new FakeHub();
        var (exit, output, error) = await hub.RunAsync(commandLine.Split(' '));
        Assert.Equal((2, ""), (exit, output));
        Assert.Empty(hub.Calls);
        Assert.Contains(hint, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownVerb_OneHint_NotOnePerWord()
    {
        var (_, _, error) = await new FakeHub().RunAsync("nte", "DM-1", "--text", "t");
        Assert.Equal(["'nte': did you mean 'note'?"],
            error.Split('\n').Where(l =>
                l.Contains("did you mean", StringComparison.Ordinal) ||
                l.Contains(" takes: ", StringComparison.Ordinal)), StringComparer.Ordinal);
    }

    [Fact]
    public async Task MeasuredMisuses_AreAliases()
    {
        var retire = new FakeHub();
        var add = new FakeHub();

        Assert.Equal(0, (await retire.RunAsync("fact", "retire", "F-7", "--why", "gone")).Exit);
        Assert.Equal(0, (await add.RunAsync("add", "--title", "t", "--body", "the body")).Exit);

        Assert.Equal("gone", retire.One<FactRetireRequest>("FactRetire").Reason);
        Assert.Equal("the body", add.One<AddRequest>("Add").Description);
    }

    [Theory]
    [InlineData("Fixed", true)]
    [InlineData("done, works now ok", true)]
    [InlineData("fixed in abc1234", false)]
    [InlineData("PR !4329 merged", false)]
    [InlineData("PR 12 merged", false)]
    [InlineData("see #12", false)]
    [InlineData("src/x.cs", false)]
    [InlineData(@"in C:\x\y", false)]
    [InlineData("https://x.y/z", false)]
    [InlineData("README.md updated", false)]
    [InlineData("This outcome is longer than twenty characters", false)]
    public async Task ShortOutcome_WithoutEvidence_WarnsOnce_StillCloses(string outcome, bool warns)
    {
        var hub = new FakeHub
        { Replies = { ["SetStatus"] = _ => new SetStatusReply { Tasks = { FakeHub.Info("DM-1", "done") } } } };
        var (exit, output, error) = await hub.RunAsync("close", "DM-1", "--outcome", outcome);
        Assert.Equal((0, "closed[1]{id,status}:\n  DM-1,done\n"), (exit, output));
        Assert.Equal(outcome, hub.One<SetStatusRequest>("SetStatus").Reason);
        if (warns)
            Assert.Matches("^warning: [^\n]+\n$", error);
        else
            Assert.Equal("", error);
    }

    [Theory]
    [InlineData(new[] { "656" }, "add one: aghub note DM-656 \"<commit or path>\" --cwd C:\\other\n")]
    [InlineData(new[] { "656", "2" },
        "add one per task: aghub note <id> \"<commit or path>\" --cwd C:\\other, for DM-656, DM-2\n")]
    public async Task ShortOutcomeWarning_NamesTheClosedIds_WithTheCwd(string[] refs, string tail)
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["SetStatus"] = r => new SetStatusReply
                    { Tasks = { ((SetStatusRequest)r).Refs.Select(x => FakeHub.Info($"DM-{x}", "done")) } }
            }
        };
        var (exit, _, error) = await hub.RunAsync(["close", .. refs, "--outcome", "Fixed", "--cwd", @"C:\other"]);
        Assert.Equal(0, exit);
        Assert.StartsWith("warning: the outcome \"Fixed\" names no commit, PR, path or URL", error,
            StringComparison.Ordinal);
        Assert.EndsWith(tail, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DropNamingATaskId_DoesNotWarn()
    {
        var hub = new FakeHub
        { Replies = { ["SetStatus"] = _ => new SetStatusReply { Tasks = { FakeHub.Info("DM-1", "dropped") } } } };
        var (exit, _, error) = await hub.RunAsync("close", "DM-1", "--drop", "dup of DM-12");
        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(("dropped", "dup of DM-12"),
            (hub.One<SetStatusRequest>("SetStatus").Status, hub.One<SetStatusRequest>("SetStatus").Reason));
    }

    [Theory]
    [InlineData("label DM-1 needs-owner --remove", false, "label removed: needs-owner from DM-1\n")]
    [InlineData("label 12 infra", true, "label added: infra to 12\n")]
    public async Task Label_AddsOrRemoves_WritesAtOnce(string commandLine, bool present, string expected)
    {
        var hub = new FakeHub();
        var (exit, output, error) = await hub.RunAsync(commandLine.Split(' '));
        Assert.Equal((0, expected, ""), (exit, output, error));
        var r = hub.One<LabelRequest>("Label");
        Assert.Equal((commandLine.Split(' ')[1], commandLine.Split(' ')[2], present), (r.Ref, r.Label, r.Present));
        Assert.NotEqual("", r.Envelope.IdempotencyKey, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("note DM-1 --text t")]
    [InlineData("note DM-1 --text t --write")]
    public async Task Note_WritesAtOnce_WriteFlagAccepted(string commandLine)
    {
        var hub = new FakeHub();
        var (exit, output, _) = await hub.RunAsync(commandLine.Split(' '));
        Assert.Equal((0, "noted: DM-1\n"), (exit, output));
        Assert.Equal("t", hub.One<NoteRequest>("Note").Text);
    }

    [Fact]
    public async Task StaleRevision_Exit1_NamesTheReRead()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["Update"] = _ =>
                    throw new RpcException(new Status(StatusCode.Aborted, "task 7 was changed by another write"))
            }
        };
        var (exit, _, error) = await hub.RunAsync("update", "DM-1", "--rev", "2", "--title", "t");
        Assert.Equal((1, "error: DM-1 changed since rev 2 - re-read with aghub show DM-1\n"), (exit, error));
    }

    [Theory]
    [InlineData(StatusCode.NotFound)]
    [InlineData(StatusCode.FailedPrecondition)]
    [InlineData(StatusCode.Aborted)]
    public async Task Refusal_Exit1_WithTheHubsMessage(StatusCode code)
    {
        var hub = new FakeHub
        { Replies = { ["Claim"] = _ => throw new RpcException(new Status(code, "claimed by s2")) } };
        var (exit, _, error) = await hub.RunAsync("claim", "DM-1");
        Assert.Equal(1, exit);
        Assert.StartsWith("error: claimed by s2", error);
    }

    [Theory]
    [InlineData("ready")]
    [InlineData("add --title t")]
    public async Task HubUnavailable_Exit2(string commandLine)
    {
        var hub = new FakeHub { Replies = { ["Ready"] = Down, ["Add"] = Down } };
        var (exit, _, error) = await hub.RunAsync(commandLine.Split(' '));
        Assert.Equal(2, exit);
        Assert.StartsWith("error: hub unavailable", error);

        static IMessage Down(IMessage _)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, "no pipe"));
        }
    }

    [Fact]
    public async Task Json_PrintsTheReplyAsProtoJson()
    {
        var hub = new FakeHub { Replies = { ["Ready"] = _ => new ReadyReply { Tasks = { FakeHub.Info("DM-1") } } } };
        var (_, output, _) = await hub.RunAsync("ready", "--json");
        Assert.Equal("DM-1",
            JsonElement.Parse(output).GetProperty("tasks")[0].GetProperty("displayId").GetString());
    }

    [Theory]
    [InlineData("**Bold lead.** rest of it", "Bold lead.")]
    [InlineData("**#656 Agents Hub design.** more", "Agents Hub design.")]
    [InlineData("First sentence. Second one.", "First sentence.")]
    [InlineData("Is it? Yes", "Is it?")]
    [InlineData("one line\nsecond", "one line")]
    [InlineData("#12 plain", "plain")]
    [InlineData("**unclosed bold. tail", "unclosed bold.")]
    [InlineData("", "(untitled L9)")]
    public void TitleOf_Rules(string text, string expected)
    {
        Assert.Equal(expected, BacklogMapper.TitleOf(text, 9));
    }

    [Fact]
    public void LongTitle_IsCutAtAWordBoundaryWithEllipsis()
    {
        var t = BacklogMapper.TitleOf(string.Join(' ', Enumerable.Repeat("word", 60)), 1);
        Assert.True(t.Length <= 80);
        Assert.EndsWith("…", t);
        Assert.DoesNotContain("wor…", t);
    }
}
