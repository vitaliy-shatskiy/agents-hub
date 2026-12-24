using AgentsHub.Graph;
using AgentsHub.Memory.Freshness;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlGraphScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Searches, capped flags and file nodes at a card's path over hidden card rows.</summary>
public sealed class GraphqlGraphScopeSearchTests
{
    [Fact]
    public async Task SearchCapped_PageCapOverHiddenRowsOnly_NotCapped()
    {
        await using var g = await GraphHub.StartAsync();
        await g.NodesAsync(g.Work,
            [.. Enumerable.Range(1, 520).Select(i => ($"card:C:/nowhere/many-{i:000}.md", "many-card"))]);
        using var site = await SiteSession.SignInAsync(g.Hub);
        var scope = new { project = "WK" };

        var none = await site.QueryAsync(SearchQuery, new { t = "many-card", s = scope });
        // hidden rows are left out of the query itself, so no page cap speaks of them
        await g.NodesAsync(g.Work, ("agent:many", "many-card"));
        var one = await site.QueryAsync(SearchQuery, new { t = "many-card", s = scope });

        NoErrors(none);
        NoErrors(one);
        Assert.Equal("{\"nodes\":[],\"capped\":false}", none!["data"]!["graphSearch"]!.ToJsonString());
        Assert.Equal("{\"nodes\":[{\"ref\":\"agent:many\"}],\"capped\":false}",
            one!["data"]!["graphSearch"]!.ToJsonString());
    }

    // hidden card rows must not use up the pages the search reads and push a visible match out
    [Fact]
    public async Task Search_MatchBehindHiddenRows_Found()
    {
        await using var g = await GraphHub.StartAsync();
        await g.NodesAsync(g.Work,
        [
            .. Enumerable.Range(1, 520).Select(i => ($"card:C:/nowhere/deep-{i:000}.md", "deep-card")),
            ("doc:deep", "deep-card")
        ]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var found = await site.QueryAsync(SearchQuery, new { t = "deep-card", s = new { project = "WK" } });

        NoErrors(found);
        Assert.Equal("{\"nodes\":[{\"ref\":\"doc:deep\"}],\"capped\":false}",
            found!["data"]!["graphSearch"]!.ToJsonString());
    }

    // a file node at a card's path (a memory root inside an indexed repository) is hidden with the card
    [Fact]
    public async Task FileNodeAtACardsPath_SeenOnlyWithTheCard()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var task = new NodeRef("task", "WK-1");
        var (atCard, plain) = (new NodeRef("file", CardFingerprinter.NodeKey(s.Cards["p2-plan"].Path)),
            new NodeRef("file", "C:/repos/second/src/app.cs"));
        await h.Services.GetRequiredService<IGraphService>().ReplaceEdgesAsync(await OrgAsync(h, MemoryHub.WorkOrg),
            "parser:seed", "C:/seed/files.md",
            [new EdgeDraft(task, "names", atCard), new EdgeDraft(task, "names", plain)], ChangeContext.Owner, Ct);
        var at = h.Hub.Time.GetUtcNow().AddSeconds(1);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));

        // the walk now and as of the write, and the paths to the node: with the card, or as for a node that does not exist
        async Task<(bool Now, bool Then, string Paths)> WalkedAsync(object scope)
        {
            var (now, then) = (await h.QueryAsync(GraphWalkQuery, new { f = task.ToString(), d = 1, s = scope }),
                await h.QueryAsync(GraphWalkQuery, new { f = task.ToString(), d = 1, s = scope, at }));
            var paths = await h.QueryAsync(PathsQuery, new { a = task.ToString(), b = atCard.ToString(), s = scope });
            NoErrors(now);
            NoErrors(then);
            return (Refs(now!["data"]!["graphWalk"]!["nodes"]).Contains(atCard.ToString()),
                Refs(then!["data"]!["graphWalk"]!["nodes"]).Contains(atCard.ToString()),
                paths?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>() ??
                $"{paths!["data"]!["graphPaths"]!["paths"]!.AsArray().Count} path");
        }

        Assert.Equal((false, false, "NOT_FOUND"), await WalkedAsync(new { project = "WK" }));
        Assert.Equal((true, true, "1 path"), await WalkedAsync(new { project = P2 }));

        async Task<(bool AtCard, bool Plain, bool Found, bool Neighbour)> SeenAsync(object scope)
        {
            var (card, file) = (await h.QueryAsync(NodeQuery, new { r = atCard.ToString(), s = scope }),
                await h.QueryAsync(NodeQuery, new { r = plain.ToString(), s = scope }));
            var found = await h.QueryAsync(SearchQuery, new { t = "p2-notes.md", s = scope });
            var anchor = await h.QueryAsync(NodeQuery, new { r = task.ToString(), s = scope });
            NoErrors(card);
            NoErrors(file);
            NoErrors(found);
            NoErrors(anchor);
            var others = anchor!["data"]!["graphNode"]!["edges"]!["edges"]!.AsArray()
                .Select(e => e!["node"]!["other"]!["ref"]!.GetValue<string>()).ToList();
            Assert.Contains(plain.ToString(), others);
            return (card!["data"]!["graphNode"] is not null, file!["data"]!["graphNode"] is not null,
                Refs(found!["data"]!["graphSearch"]!["nodes"]).Contains(atCard.ToString()),
                others.Contains(atCard.ToString()));
        }

        Assert.Equal((false, true, false, false), await SeenAsync(new { project = "WK" }));
        Assert.Equal((true, true, true, true), await SeenAsync(new { project = P2 }));
    }

    [Fact]
    public async Task CappedFlags_NotSetByHiddenCardNodes()
    {
        await using var g = await GraphHub.StartAsync();
        await g.NodesAsync(g.Work,
        [
            .. Enumerable.Range(1, 60).Select(i => ($"card:C:/nowhere/bulk-{i}.md", "bulk-card")),
            ("doc:bulk", "bulk-card"), ("doc:hub", "hub")
        ]);
        await g.EdgesAsync(g.Work,
        [
            .. Enumerable.Range(1, 60).Select(i => ("doc:hub", "names", $"card:C:/nowhere/bulk-{i}.md")),
            ("doc:hub", "names", "doc:bulk")
        ]);
        using var site = await SiteSession.SignInAsync(g.Hub);
        var scope = new { project = "WK" };

        var search = await site.QueryAsync(SearchQuery, new { t = "bulk-card", s = scope });
        var walk = await site.QueryAsync(GraphWalkQuery, new { f = "doc:hub", d = 2, s = scope });
        var node = await site.QueryAsync(NodeQuery, new { r = "doc:hub", s = scope });

        NoErrors(search);
        NoErrors(walk);
        NoErrors(node);
        Assert.Equal("{\"nodes\":[{\"ref\":\"doc:bulk\"}],\"capped\":false}",
            search!["data"]!["graphSearch"]!.ToJsonString());
        var walked = walk!["data"]!["graphWalk"]!;
        Assert.Equal(["doc:bulk", "doc:hub"], Refs(walked["nodes"]).Order(StringComparer.Ordinal));
        Assert.Equal((false, 1, false),
            (walked["nodesCapped"]!.GetValue<bool>(), walked["edgesTotal"]!.GetValue<int>(),
                walked["edgesCapped"]!.GetValue<bool>()));
        var edges = node!["data"]!["graphNode"]!["edges"]!;
        Assert.Equal((1, 1), (edges["total"]!.GetValue<int>(), edges["edges"]!.AsArray().Count));
        Assert.Equal("[{\"kind\":\"names\",\"count\":1}]", edges["byKind"]!.ToJsonString());
    }
}
