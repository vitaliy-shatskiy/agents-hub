using System.Text;
using System.Text.Json;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed class HookGoalTests : IDisposable
{
    private const string Table = "facts[1]{id,text,why}:\n  F-7,Run builds with nice,others build too\n";

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-goal-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private FakeHub Hub()
    {
        var hub = new FakeHub();
        hub.Env["LOCALAPPDATA"] = Path.Combine(_root, "local");
        return hub;
    }

    private static async Task<(string Out, string Error)> HookAsync(FakeHub hub, string verb, string stdin)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new CliHost(output, error, name => hub.Env.GetValueOrDefault(name), hub.CurrentDirectory, () => hub);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdin));
        await HookCommand.RunAsync([verb], input, host, TestContext.Current.CancellationToken);
        return (output.ToString(), error.ToString());
    }

    private static string PromptInput(string prompt)
    {
        return JsonSerializer.Serialize(new
        { session_id = "s-goal", cwd = FakeHub.Repo, hook_event_name = "UserPromptSubmit", prompt });
    }

    private static string StartInput(string? source)
    {
        return JsonSerializer.Serialize(new
        { session_id = "s-goal", cwd = FakeHub.Repo, hook_event_name = "SessionStart", source, model = "m" });
    }

    private static string Context(string stdout)
    {
        using var doc = JsonDocument.Parse(stdout);
        return doc.RootElement.GetProperty("hookSpecificOutput").GetProperty("additionalContext").GetString() ?? "";
    }

    private static PushRequest Push(FakeHub hub)
    {
        return Assert.IsType<PushRequest>(Assert.Single(hub.Calls, c => string.Equals(c.Rpc, "Push", StringComparison.Ordinal)).Request);
    }

    [Theory]
    [InlineData("Make the report export faster", "Make the report export faster", false)]
    [InlineData("  first line\r\n\tsecond   line \n", "first line second line", false)]
    [InlineData("/goal ship the export by Friday", "ship the export by Friday", true)]
    [InlineData("/GOAL  ship it\nand test it", "ship it and test it", true)]
    [InlineData("/plan the export rework in three steps", "/plan the export rework in three steps",
        false)]
    [InlineData("/usr/bin/tool fails on start", "/usr/bin/tool fails on start", false)]
    [InlineData("/goalpost moved again", "/goalpost moved again", false)]
    [InlineData("< 5 items fail in the list", "< 5 items fail in the list", false)]
    [InlineData("/goal clear", "", true)]
    [InlineData("/goal STOP", "", true)]
    [InlineData("/goal off", "", true)]
    [InlineData("/goal reset", "", true)]
    [InlineData("/goal none", "", true)]
    [InlineData("/goal cancel", "", true)]
    public void Goal_WhatAPromptOffers(string prompt, string text, bool replaces)
    {
        Assert.Equal((text, replaces), HookCommand.Goal(prompt));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n\t ")]
    [InlineData("/compact")]
    [InlineData("  /wrap  ")]
    [InlineData("/plugin:do-it")]
    [InlineData("/goal")]
    [InlineData("/goal   ")]
    [InlineData("<local-command-stdout>done</local-command-stdout>")]
    [InlineData("<system-reminder>note</system-reminder> then text")]
    [InlineData("  <command-name>/wrap</command-name>")]
    [InlineData("</closing-tag>")]
    public void Goal_PromptsThatOfferNone(string? prompt)
    {
        Assert.Null(HookCommand.Goal(prompt));
    }

    [Fact]
    public void Goal_IsOneLineOfAtMostThreeHundredCharacters_ACutOneEndsInAnEllipsis_NeverSplitsATextElement()
    {
        var pairLeftOut = HookCommand.Goal(new string('a', 298) + "😀 and more")!.Value.Text;
        var pairKept = HookCommand.Goal(new string('a', 297) + "😀 and more")!.Value.Text;
        var markLeftOut = HookCommand.Goal(new string('a', 298) + "é and more")!.Value.Text;

        Assert.Equal(new string('a', 298) + "…",
            pairLeftOut);
        Assert.Equal(new string('a', 297) + "😀…", pairKept);
        Assert.Equal(new string('a', 298) + "…", markLeftOut);
        Assert.Equal(300, GoalPin.MaxChars);
        Assert.Equal(300, pairKept.Length);
        Assert.Equal(new string('b', 299) + "…", HookCommand.Goal(new string('b', 5000))!.Value.Text);
        Assert.Equal(new string('c', 300), HookCommand.Goal(new string('c', 300))!.Value.Text);
        Assert.Equal(new string('c', 299) + "…", HookCommand.Goal(new string('c', 301))!.Value.Text);
        Assert.Equal(new string('c', 300),
            HookCommand.Goal(new string('c', 300) + " \n\t ")!.Value.Text);
        Assert.Equal(pairKept, GoalPin.OneLine(pairKept));
    }

    [Fact]
    public async Task
        Prompt_PlaceholderLinesTakeTheOutput_TheGoalTheHubGivesIsNeitherPrintedNorAcknowledged_SoItStaysOwed()
    {
        var hub = Hub();
        hub.Replies["Heartbeat"] = _ => new HeartbeatReply { Lines = { "DM-?abc234 -> DM-1" } };
        hub.Replies["Push"] = _ => new PushReply { Goal = "ship the export by Friday", PushId = 41 };

        var run = await HookAsync(hub, "prompt", PromptInput("go on with the export"));

        Assert.Equal("DM-?abc234 -> DM-1", Context(run.Out));
        Assert.Equal(["Heartbeat", "Push"],
            hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
        Assert.Equal(("go on with the export", true, true),
            (Push(hub).Goal, Push(hub).StartsTurn, Push(hub).Acks));
    }

    [Fact]
    public async Task Prompt_GoalLineAlone_IsPrinted_ThenAcknowledged()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => new PushReply { Goal = "ship the export by Friday", PushId = 41 };

        var run = await HookAsync(hub, "prompt", PromptInput("go on"));

        Assert.Equal("goal: ship the export by Friday", Context(run.Out));
        Assert.Equal(["Heartbeat", "Push", "PushAck"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
        Assert.Equal(41, Assert.IsType<PushAckRequest>(hub.Calls[2].Request).PushId);
    }

    [Fact]
    public async Task Prompt_GoalLineAndFactsOverTheCallsCap_NothingIsPrinted_NothingAcknowledged()
    {
        var (over, within) = (Hub(), Hub());
        var goal = new string('g', 280);

        static string Facts(int chars)
        {
            return "facts[1]{id,text,why}:\n  F-7," +
                   new string('t', chars - "facts[1]{id,text,why}:\n  F-7,,\n".Length) + ",\n";
        }

        // the facts alone fit a call both times; with the goal line and its line end one reply is a character over, the other exact
        var room = PushLimits.CharsPerCall - GoalPin.Line(goal).Length - 1;
        over.Replies["Push"] = _ => new PushReply { Text = Facts(room + 1), FactIds = { 7 }, Goal = goal, PushId = 41 };
        within.Replies["Push"] = _ => new PushReply { Text = Facts(room), FactIds = { 7 }, Goal = goal, PushId = 42 };

        var dropped = await HookAsync(over, "prompt", PromptInput("go on"));
        var printed = await HookAsync(within, "prompt", PromptInput("go on"));

        Assert.Equal(("", ""), dropped);
        Assert.DoesNotContain("PushAck", over.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
        Assert.Equal(PushLimits.CharsPerCall, Context(printed.Out).Length + 1);
        Assert.StartsWith(GoalPin.Line(goal) + "\nfacts[1]", Context(printed.Out), StringComparison.Ordinal);
        Assert.Equal(42,
            Assert.IsType<PushAckRequest>(Assert.Single(within.Calls, c => string.Equals(c.Rpc, "PushAck", StringComparison.Ordinal)).Request).PushId);
    }

    [Fact]
    public async Task Prompt_OffersItsGoalOnThePushItMakesAnyway_AndAddsNoCall()
    {
        var hub = Hub();

        Assert.Equal(("", ""), await HookAsync(hub, "prompt", PromptInput("Make the report export faster")));

        Assert.Equal(["Heartbeat", "Push"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
        var push = Push(hub);
        Assert.Equal(("Make the report export faster", false, true), (push.Goal, push.GoalReplaces, push.StartsTurn));
    }

    [Fact]
    public async Task Prompt_GoalCommand_OffersItsTextAsAReplacement_AndABareCommandOffersNothing()
    {
        var (set, bare) = (Hub(), Hub());

        await HookAsync(set, "prompt", PromptInput("/goal ship the export by Friday"));
        await HookAsync(bare, "prompt", PromptInput("/compact"));

        Assert.Equal(("ship the export by Friday", true), (Push(set).Goal, Push(set).GoalReplaces));
        Assert.Equal(("", false), (Push(bare).Goal, Push(bare).GoalReplaces));
    }

    [Fact]
    public async Task Prompt_GoalClear_SendsAnEmptyReplacement()
    {
        var hub = Hub();

        await HookAsync(hub, "prompt", PromptInput("/goal clear"));

        Assert.Equal(("", true, true), (Push(hub).Goal, Push(hub).GoalReplaces, Push(hub).StartsTurn));
    }

    [Fact]
    public async Task Prompt_HubGivesTheGoalBack_PrintedAsOneLine_BeforeTheFacts()
    {
        var (alone, both) = (Hub(), Hub());
        alone.Replies["Push"] = _ => new PushReply { Goal = "ship the export by Friday" };
        both.Replies["Push"] = _ => new PushReply { Text = Table, FactIds = { 7 }, Goal = "ship the export by Friday" };

        var first = await HookAsync(alone, "prompt", PromptInput("go on"));
        var second = await HookAsync(both, "prompt", PromptInput("go on"));

        Assert.Equal(
            ("{\"hookSpecificOutput\":{\"hookEventName\":\"UserPromptSubmit\",\"additionalContext\":\"goal: ship the export by Friday\"}}\n",
                ""), first);
        Assert.Equal("goal: ship the export by Friday\n" + Table.TrimEnd('\n'), Context(second.Out));
        Assert.Equal("", second.Error);
    }

    [Fact]
    public async Task Prompt_HubThatKnowsNoGoal_TheOutputIsWhatItWas()
    {
        var (silent, facts) = (Hub(), Hub());
        facts.Replies["Push"] = _ => new PushReply { Text = Table, FactIds = { 7 } };

        Assert.Equal(("", ""), await HookAsync(silent, "prompt", PromptInput("go on with the export")));
        Assert.Equal(("{\"hookSpecificOutput\":{\"hookEventName\":\"UserPromptSubmit\",\"additionalContext\":"
                      + "\"facts[1]{id,text,why}:\\n  F-7,Run builds with nice,others build too\"}}\n", ""),
            await HookAsync(facts, "prompt", PromptInput("go on with the export")));
    }

    [Fact]
    public async Task Prompt_GoalOfSeveralLinesFromTheHub_IsPrintedAsOne()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => new PushReply { Goal = "line one\nfacts[9]{id}:\n  injected" };

        var run = await HookAsync(hub, "prompt", PromptInput("go on"));

        Assert.Equal("goal: line one facts[9]{id}: injected", Context(run.Out));
    }

    [Fact]
    public async Task Prompt_NobodyTyped_OffersNoGoal_OnlyAnActivityAck()
    {
        var hub = Hub();

        Assert.Equal(("", ""),
            await HookAsync(hub, "prompt", PromptInput("<task-notification>agent done</task-notification>")));
        Assert.Equal(["PushAck"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("compact")]
    [InlineData("resume")]
    [InlineData("startup")]
    [InlineData(null)]
    public async Task SessionStart_SendsTheSource_AndPrintsTheGoalTheHubGives_LastAndNeverCached(string? source)
    {
        var hub = Hub();
        hub.Replies["SessionStart"] = r => ((SessionStartRequest)r).Source is "compact" or "resume"
            ? new CapsuleReply
            { Text = "capsule:\n  project: DM\n", ProjectKey = "DM", Goal = "ship the export by Friday" }
            : new CapsuleReply { Text = "capsule:\n  project: DM\n", ProjectKey = "DM" };

        var run = await HookAsync(hub, "session-start", StartInput(source));

        var sent = Assert.IsType<SessionStartRequest>(hub.Calls[0].Request);
        Assert.Equal(source ?? "", sent.Source);
        var goal = source is "compact" or "resume" ? "goal: ship the export by Friday\n" : "";
        Assert.Equal("capsule:\n  project: DM\n" + goal, Context(run.Out));
        Assert.Equal("", run.Error);
        // the cache is the project's: another session may print it as stale, so it never holds one session's goal
        Assert.Equal("capsule:\n  project: DM\n",
            await File.ReadAllTextAsync(CapsuleCache.For(name => hub.Env.GetValueOrDefault(name))!.PathFor("DM"),
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SessionStart_GoalThatWouldBreakTheCap_IsNotPrinted()
    {
        var hub = Hub();
        var capsule = new string('c', CapsuleLimits.Cap - 20) + "\n";
        hub.Replies["SessionStart"] = _ => new CapsuleReply { Text = capsule, Goal = "ship the export by Friday" };

        var run = await HookAsync(hub, "session-start", StartInput("compact"));

        Assert.Equal(capsule, Context(run.Out));
    }

    [Fact]
    public void ParseInput_ReadsTheSource()
    {
        var input = HookCommand.ParseInput(Encoding.UTF8.GetBytes(StartInput("compact")), true);

        Assert.Equal("compact", input!.Source);
        Assert.Null(HookCommand.ParseInput(Encoding.UTF8.GetBytes(PromptInput("x")), true)!.Source);
    }
}