using System.Text.Json;
using Google.Protobuf;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public sealed class FindVerbTests
{
    private const string SearchOff =
        "search is not enabled on this hub: set Search:Enabled to true in the machine config and restart the hub";

    private static FindAllReply TwoKinds(bool vectors)
    {
        return new FindAllReply
        {
            Hits =
            {
                new FindAllHit
                {
                    Kind = "task", Id = "DM-4", Title = "Harden the pipe ACL", Snippet = "the [pipe] ACL", Score = 0.03,
                    Sources = { "fts" }
                },
                new FindAllHit
                {
                    Kind = "fact", Id = "F-12", Title = "The hub listens on a named pipe.", Snippet = "named [pipe]",
                    Score = 0.02, Sources = { "fts", "recency" }, Stale = true
                }
            },
            VectorsUsed = vectors
        };
    }

    [Fact]
    public async Task Find_TasksAndFacts_KindColumn()
    {
        var hub = new FakeHub { Replies = { ["FindAll"] = _ => TwoKinds(true) } };

        var (exit, output, error) = await hub.RunAsync("find", "pipe", "--limit", "5");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal("hits[2]{kind,id,title,snippet,stale}:\n  task,DM-4,Harden the pipe ACL,\"the [pipe] ACL\",false\n"
                     + "  fact,F-12,The hub listens on a named pipe.,\"named [pipe]\",true\n", output);
        var sent = hub.One<FindAllRequest>("FindAll");
        Assert.Equal(("pipe", 5, false, 0, FakeHub.Repo),
            (sent.Query, sent.Limit, sent.AllProjects, sent.Kinds.Count, sent.Envelope.Cwd));
    }

    [Fact]
    public async Task Find_NoVectors_SaysSo_JsonCarriesIt()
    {
        var hub = new FakeHub { Replies = { ["FindAll"] = _ => TwoKinds(false) } };

        var toon = await hub.RunAsync("find", "pipe");
        var json = await hub.RunAsync("find", "pipe", "--json");

        Assert.EndsWith(
            "note: no vectors were used: hits come from full text and links; recency only orders hits of equal rank\n",
            toon.Out);
        Assert.Equal(TwoKinds(false), JsonParser.Default.Parse<FindAllReply>(json.Out));
    }

    [Theory]
    [InlineData("no vectors exist yet")]
    [InlineData(
        "emergency mode (or an unreadable power-mode flag): queries are answered without vectors and no embedding worker is started")]
    [InlineData("the query was not embedded within 2 s (Embedding:QueryTimeoutSeconds)")]
    public async Task Find_NoVectors_PrintsTheHubsReason(string reason)
    {
        var reply = TwoKinds(false);
        reply.NoVectorsReason = reason;
        var hub = new FakeHub { Replies = { ["FindAll"] = _ => reply } };

        var toon = await hub.RunAsync("find", "pipe");
        var json = await hub.RunAsync("find", "pipe", "--json");

        Assert.Equal(0, toon.Exit);
        Assert.EndsWith(
            $"note: no vectors were used ({reason}): hits come from full text and links; recency only orders hits of equal rank\n",
            toon.Out);
        Assert.Equal(reason, JsonParser.Default.Parse<FindAllReply>(json.Out).NoVectorsReason);
    }

    [Fact]
    public async Task Find_Json_CarriesTheCosineOfAVectorScoredHit_NoneForTheOthers()
    {
        var reply = TwoKinds(true);
        reply.Hits[1].Cosine = 0.71;
        var hub = new FakeHub { Replies = { ["FindAll"] = _ => reply } };

        var json = await hub.RunAsync("find", "pipe", "--json");
        var toon = await hub.RunAsync("find", "pipe");

        var hits = JsonElement.Parse(json.Out).GetProperty("hits");
        Assert.False(hits[0].TryGetProperty("cosine", out _));
        Assert.Equal(0.71, hits[1].GetProperty("cosine").GetDouble());
        Assert.Equal(reply, JsonParser.Default.Parse<FindAllReply>(json.Out));
        Assert.StartsWith("hits[2]{kind,id,title,snippet,stale}:\n", toon.Out);
    }

    [Fact]
    public async Task Find_TasksOnly_UsesTheOldRpc()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["Find"] = _ => new FindReply
                {
                    Hits =
                    {
                        new SearchHit
                            { DisplayId = "DM-4", Status = "open", Title = "Harden the pipe ACL", Snippet = "s" }
                    }
                }
            }
        };

        var (exit, output, _) = await hub.RunAsync("find", "pipe", "--tasks-only", "--all-projects");

        Assert.Equal(0, exit);
        Assert.Equal("hits[1]{id,status,title,snippet}:\n  DM-4,open,Harden the pipe ACL,s\n", output);
        var sent = hub.One<FindRequest>("Find");
        Assert.Equal(("pipe", true, 10), (sent.Query, sent.AllProjects, sent.Limit));
    }

    [Fact]
    public async Task Find_AHubWithoutTheSearch_IsTheTaskFind_OutputAndNextCommandAsBefore()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["FindAll"] = _ => throw new RpcException(new Status(StatusCode.Unimplemented, SearchOff)),
                ["Find"] = _ => new FindReply
                {
                    Hits =
                    {
                        new SearchHit
                            { DisplayId = "DM-4", Status = "open", Title = "Harden the pipe ACL", Snippet = "s" }
                    },
                    Remaining = 4
                }
            }
        };

        var (exit, output, error) = await hub.RunAsync("find", "pipe acl", "--limit", "1");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(
            "hits[1]{id,status,title,snippet}:\n  DM-4,open,Harden the pipe ACL,s\nmore: 4 not shown (5 in all) - aghub find \"pipe acl\" --limit 5\n",
            output);
        Assert.Equal(["FindAll", "Find"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
        var sent = Assert.IsType<FindRequest>(hub.Calls[1].Request);
        Assert.Equal(("pipe acl", false, 1, FakeHub.Repo),
            (sent.Query, sent.AllProjects, sent.Limit, sent.Envelope.Cwd));
    }

    [Fact]
    public async Task Find_Org_NamesTheOrganisation_AndNeverFallsBackToTasksAlone()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["FindAll"] = _ => new FindAllReply
                    { Hits = { TwoKinds(true).Hits }, Remaining = 3, VectorsUsed = true }
            }
        };
        var named = await hub.RunAsync("find", "pipe", "--org", "Acme", "--limit", "2");
        Assert.Equal("Acme", hub.One<FindAllRequest>("FindAll").Org);
        Assert.EndsWith("more: 3 not shown (5 in all) - aghub find pipe --org Acme --limit 5\n", named.Out);

        var off = new FakeHub
        {
            Replies = { ["FindAll"] = _ => throw new RpcException(new Status(StatusCode.Unimplemented, SearchOff)) }
        };
        Assert.Equal((2, "", $"error: {SearchOff}\n"), await off.RunAsync("find", "pipe", "--org", "Acme"));
        Assert.Equal(["FindAll"], off.Calls.Select(c => c.Rpc), StringComparer.Ordinal);

        var both = await off.RunAsync("find", "pipe", "--org", "Acme", "--tasks-only");
        Assert.Equal((2, "error: --org searches facts; drop --tasks-only\n"), (both.Exit, both.Error));
        Assert.Single(off.Calls);
    }

    [Fact]
    public async Task Find_AtTheMaximum_SaysToNarrow()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["FindAll"] = _ => new FindAllReply
                    { Hits = { TwoKinds(true).Hits }, Remaining = 60, VectorsUsed = true }
            }
        };
        var (_, output, _) = await hub.RunAsync("find", "pipe", "--limit", "2", "--all-projects");
        Assert.EndsWith("more: 60 not shown (62 in all) - 50 is the maximum; narrow the query\n", output);
    }
}