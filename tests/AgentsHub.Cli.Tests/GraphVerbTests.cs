using Google.Protobuf;

namespace AgentsHub.Cli.Tests;

public sealed class GraphVerbTests
{
    [Fact]
    public async Task GraphLink_Idempotent()
    {
        // the hub keeps an identical live link and returns its id, so a repeated command prints the same line
        var hub = new FakeHub { Replies = { ["GraphLink"] = _ => new GraphLinkReply { EdgeId = 41 } } };

        var first = await hub.RunAsync("graph", "link", "fact:F-311", "relates", "task:DM-12");
        var again = await hub.RunAsync("graph", "link", "fact:F-311", "relates", "task:DM-12");

        Assert.Equal((0, "linked: fact:F-311 relates task:DM-12 (edge 41)\n", ""), first);
        Assert.Equal(first, again);
        var requests = hub.Calls.Select(c => (GraphLinkRequest)c.Request).ToList();
        Assert.All(requests, r => Assert.Equal(("fact:F-311", "relates", "task:DM-12"), (r.From, r.Kind, r.To)));
        Assert.NotEqual(requests[0].Envelope.IdempotencyKey, requests[1].Envelope.IdempotencyKey);
    }

    [Theory]
    [InlineData("graph link fact:F-1 cites task:DM-2")]
    [InlineData("graph link fact:F-1 relates")]
    [InlineData("graph show fact:F-1 --hops 4")]
    [InlineData("graph show fact:F-1 --limit 201")]
    public async Task Graph_BadArguments_Exit2(string commandLine)
    {
        var hub = new FakeHub();
        Assert.Equal(2, (await hub.RunAsync(FactVerbTests.Split(commandLine))).Exit);
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task GraphShow_Toon_And_Json_Request()
    {
        var reply = new GraphShowReply
        {
            Neighbors =
            {
                new GraphNeighbor
                {
                    Node = "card:/mem/build.md", Label = "Build etiquette", Hops = 1, Path = { "<holds" },
                    Origin = "parser:holds"
                },
                new GraphNeighbor
                {
                    Node = "file:/w/hub/x.cs", Label = "x.cs", Hops = 2, Path = { "<holds", "cites>" },
                    Origin = "parser:fact-path"
                }
            }
        };
        var hub = new FakeHub { Replies = { ["GraphShow"] = _ => reply } };

        var toon = await hub.RunAsync("graph", "show", "fact:F-311", "--hops", "2", "--kind", "holds", "--kind",
            "cites");
        var json = await hub.RunAsync("graph", "show", "fact:F-311", "--json");

        Assert.Equal((0,
            "neighbors[2]{node,label,hops,path,origin}:\n  \"card:/mem/build.md\",Build etiquette,1,<holds,\"parser:holds\"\n"
            + "  \"file:/w/hub/x.cs\",x.cs,2,<holds cites>,\"parser:fact-path\"\n", ""), toon);
        Assert.Equal(reply, JsonParser.Default.Parse<GraphShowReply>(json.Out));
        var sent = (GraphShowRequest)hub.Calls[0].Request;
        Assert.Equal(("fact:F-311", 2, 30, "holds cites"),
            (sent.Node, sent.Hops, sent.Limit, string.Join(' ', sent.EdgeKinds)));
    }

    [Fact]
    public async Task GraphShow_AtTheMaximum_SaysHowToNarrow()
    {
        var hub = new FakeHub { Replies = { ["GraphShow"] = _ => new GraphShowReply { Truncated = true } } };
        var (_, output, _) = await hub.RunAsync("graph", "show", "fact:F-1", "--limit", "200");
        Assert.EndsWith(
            "more: neighbours past the first 200 not shown - 200 is the maximum; narrow with --kind or fewer --hops\n",
            output);
    }
}