using Google.Protobuf;

namespace AgentsHub.Cli.Tests;

public sealed class AtlasVerbTests
{
    private const string Answer = "subject: \"solution-project:/w/tea/src/Tea.Cli/Tea.Cli.csproj\"\n"
                                  + "dependsOn[1]{edge,kind,key,label,unresolved}:\n  references,package,System.CommandLine,System.CommandLine,false\n"
                                  + "more: 2 not shown\n";

    [Fact]
    public async Task Atlas_Question_PrintsToon()
    {
        var reply = new AtlasReply { Text = Answer, Rows = 1, Truncated = true };
        var hub = new FakeHub { Replies = { ["Atlas"] = _ => reply } };

        var toon = await hub.RunAsync("atlas", "depends-on", "Tea.Cli.csproj", "--limit", "1");
        var json = await hub.RunAsync("atlas", "depends-on", "Tea.Cli.csproj", "--json");

        Assert.Equal((0, Answer + "next: aghub atlas depends-on Tea.Cli.csproj --limit 2\n", ""), toon);
        Assert.Equal(reply, JsonParser.Default.Parse<AtlasReply>(json.Out));
        var sent = (AtlasRequest)hub.Calls[0].Request;
        Assert.Equal(("depends-on", "Tea.Cli.csproj", 1, FakeHub.Repo),
            (sent.Question, sent.Subject, sent.Limit, sent.Envelope.Cwd));
        Assert.Equal(30, ((AtlasRequest)hub.Calls[1].Request).Limit);
    }

    [Fact]
    public async Task RefreshVerb_PrintsQueued_Exit0()
    {
        var hub = new FakeHub
        { Replies = { ["AtlasRefresh"] = _ => new AtlasRefreshReply { Queued = true, RunningSinceUnixMs = 5 } } };
        var joined = new FakeHub
        {
            Replies = { ["AtlasRefresh"] = _ => new AtlasRefreshReply { Coalesced = true, RunningSinceUnixMs = 5 } }
        };

        Assert.Equal((0, "queued\n", ""), await hub.RunAsync("atlas", "refresh"));
        Assert.Equal((0, "already queued\n", ""), await joined.RunAsync("atlas", "refresh"));
        var sent = hub.One<AtlasRefreshRequest>("AtlasRefresh");
        Assert.Equal((FakeHub.Repo, false, ""),
            (sent.Envelope.Cwd, sent.Wait, sent.Envelope.IdempotencyKey));
    }

    [Fact]
    public async Task RefreshVerb_Wait_PrintsTheGeneration_OrThatNothingChanged_AFailedRunExits1()
    {
        var wrote = new FakeHub
        {
            Replies =
            {
                ["AtlasRefresh"] = _ => new AtlasRefreshReply
                    { Queued = true, Completed = true, Ok = true, GenerationId = 41 }
            }
        };
        var nothing = new FakeHub
        {
            Replies =
            {
                ["AtlasRefresh"] = _ => new AtlasRefreshReply { Coalesced = true, Completed = true, Ok = true }
            }
        };
        var failed = new FakeHub
        {
            Replies =
            {
                ["AtlasRefresh"] = _ => new AtlasRefreshReply { Queued = true, Completed = true, GenerationId = 42 }
            }
        };

        Assert.Equal((0, "queued\ngeneration 41\n", ""), await wrote.RunAsync("atlas", "refresh", "--wait"));
        Assert.True(wrote.One<AtlasRefreshRequest>("AtlasRefresh").Wait);
        Assert.Equal((0, "already queued\nno new generation: the run changed nothing\n", ""),
            await nothing.RunAsync("atlas", "refresh", "--wait"));
        Assert.Equal(
            (1, "queued\ngeneration 42\n",
                "error: the refresh run failed; its outcome is in the hub's job list (atlas-refresh)\n"),
            await failed.RunAsync("atlas", "refresh", "--wait"));
    }

    [Fact]
    public async Task Atlas_NotTruncated_NoNextLine()
    {
        var hub = new FakeHub
        { Replies = { ["Atlas"] = _ => new AtlasReply { Text = "subject: x\nruns[0]:\n", Rows = 0 } } };
        Assert.Equal((0, "subject: x\nruns[0]:\n", ""), await hub.RunAsync("atlas", "runs", "hook:Stop:kettle"));
    }

    [Fact]
    public async Task Atlas_AtTheMaximum_SaysToNarrow()
    {
        var hub = new FakeHub
        {
            Replies = { ["Atlas"] = _ => new AtlasReply { Text = "more: 9 not shown\n", Rows = 200, Truncated = true } }
        };
        var (_, output, _) = await hub.RunAsync("atlas", "depended-on-by", "skill:brew", "--limit", "200");
        Assert.EndsWith("next: 200 is the maximum; ask about a narrower subject\n", output);
    }

    [Theory]
    [InlineData("atlas uses skill:brew")]
    [InlineData("atlas runs")]
    [InlineData("atlas runs skill:brew --limit 0")]
    [InlineData("atlas runs skill:brew --limit 201")]
    public async Task Atlas_BadArguments_Exit2(string commandLine)
    {
        var hub = new FakeHub();
        Assert.Equal(2, (await hub.RunAsync(FactVerbTests.Split(commandLine))).Exit);
        Assert.Empty(hub.Calls);
    }
}