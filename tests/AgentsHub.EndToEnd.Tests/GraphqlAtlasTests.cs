using System.Text.Json.Nodes;
using AgentsHub.Atlas;
using AgentsHub.Atlas.Domain;
using AgentsHub.Core.Graphql;
using AgentsHub.Graph;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlAtlasKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     Node detail with paged edges, the live Tasks overlay and the generation on the change feed. All projects means the
///     personal organisations only. One hub for the class: each test reads only what it seeded.
/// </summary>
public sealed class GraphqlAtlasTests(SharedGraphHub shared) : IClassFixture<SharedGraphHub>
{
    [Fact]
    public async Task AtlasSearch_TextOver256_Refused()
    {
        await using var g = await shared.WorldAsync();
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.Equal("REFUSED", Code(await site.QueryAsync(SearchQuery, new { t = new string('x', 257) })));
        Assert.Null(
            (await site.QueryAsync(SearchQuery, new { t = new string('x', 256) }))?["errors"]); // the cap itself passes
    }

    [Fact]
    public async Task AtlasNode_NotVisible_Null()
    {
        await using var g = await shared.WorldAsync();
        var (wa, wb, pa, pb) = ($"w_a{g.Suffix}", $"w_b{g.Suffix}", $"p_a{g.Suffix}", $"p_b{g.Suffix}");
        await TablesAsync(g, g.Work, "w.cs", [(wa, wb)]);
        await TablesAsync(g, g.Personal, "p.cs", [(pa, pb)]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.Null(
            (await site.QueryAsync(NodeQuery, new { v = "DATA_MODEL", r = $"table:{wa}" }))!["data"]!["atlasNode"]);
        Assert.Null(
            (await site.QueryAsync(NodeQuery, new { v = "DATA_MODEL", r = $"table:nowhere{g.Suffix}" }))!["data"]![
                "atlasNode"]);
        Assert.Null(
            (await site.QueryAsync(NodeQuery,
                new { v = "LANDSCAPE", r = $"table:{pa}" }))!["data"]!["atlasNode"]); // not in that view
        Assert.Equal($"table:{wa}",
            Data(await site.QueryAsync(NodeQuery, new { v = "DATA_MODEL", r = $"table:{wa}", s = g.WkScope }),
                    "atlasNode")["node"]!["ref"]!
                .GetValue<string>());
    }

    [Fact]
    public async Task AtlasNode_Edges_KeysetPages_NoDuplicates()
    {
        await using var g = await shared.WorldAsync();

        string K(string key)
        {
            return key + g.Suffix;
        }

        await TablesAsync(g, g.Personal, "Hub.cs",
            [(K("hub"), K("a")), (K("hub"), K("b")), (K("hub"), K("c")), (K("d"), K("hub")), (K("hub"), K("e"))],
            [new NodeAttrDraft(T(K("hub")), """{"module":"Core"}""")]);
        await TablesAsync(g, g.Work, "w.cs", [(K("hub"), K("w"))]); // a work edge: not in a personal page nor its total
        using var site = await SiteSession.SignInAsync(g.Hub);

        var seen = new List<string>();
        string? after = null;
        var pages = 0;
        while (true)
        {
            var detail =
                Data(
                    await site.QueryAsync(NodeQuery,
                        new { v = "DATA_MODEL", r = $"table:{K("hub")}", first = 2, after }), "atlasNode");
            var edges = detail["edges"]!;
            Assert.Equal(5, edges["total"]!.GetValue<int>());
            Assert.Equal("""{"module":"Core"}""", detail["node"]!["attrs"]![0]!["json"]!.GetValue<string>());
            seen.AddRange(edges["edges"]!.AsArray().Select(e => e!["node"]!["other"]!["ref"]!.GetValue<string>()));
            pages++;
            if (!edges["pageInfo"]!["hasNextPage"]!.GetValue<bool>())
                break;
            after = edges["pageInfo"]!["endCursor"]!.GetValue<string>();
        }

        Assert.Equal(3, pages);
        Assert.Equal(new[] { "a", "b", "c", "d", "e" }.Select(k => $"table:{K(k)}"),
            seen.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(5, seen.Distinct(StringComparer.Ordinal).Count());
        // as of before the node existed: none
        Assert.Null((await site.QueryAsync(NodeQuery,
            new { v = "DATA_MODEL", r = $"table:{K("hub")}", at = DateTimeOffset.UnixEpoch }))!["data"]!["atlasNode"]);
    }

    [Fact]
    public async Task AtlasGeneration_EventOnTheFeed()
    {
        await using var g = await shared.WorldAsync();
        using var site = await SiteSession.SignInAsync(g.Hub);
        var (socket, status) = await g.Hub.WebSocketAsync(site.Cookies);
        Assert.True(socket is not null, $"handshake {status}");
        using (socket)
        {
            await SendAsync(socket, new JsonObject { ["type"] = "connection_init", ["payload"] = new JsonObject() });
            Assert.Equal("connection_ack", (await NextAsync(socket))["type"]?.GetValue<string>());
            var from = g.Hub.Scalar("SELECT coalesce(max(Seq), 0) FROM log_Change");
            await SendAsync(socket, new JsonObject
            {
                ["id"] = "1", ["type"] = "subscribe",
                ["payload"] = new JsonObject
                { ["query"] = $"subscription {{ changes(afterSeq: {from}) {{ seq entity truncated }} }}" }
            });

            await RecordAsync(g, g.Personal);

            var entities = new List<string>();
            for (var i = 0; i < 10 && !entities.Contains("atlas-generation"); i++)
                entities.Add((await NextAsync(socket))["payload"]?["data"]?["changes"]?["entity"]?.GetValue<string>() ??
                             "?");
            Assert.Contains("atlas-generation", entities, StringComparer.Ordinal);
        }
    }

    [Fact]
    public async Task AtlasTaskOverlay_EmptyHub_ZeroEverywhere()
    {
        await using var g = await shared.WorldAsync();
        var (a, b) = ($"C:/repo{g.Suffix}/A", $"C:/repo{g.Suffix}/B");
        using var site = await SiteSession.SignInAsync(g.Hub);

        var overlay = Data(await site.QueryAsync(OverlayQuery, new { p = g.Cs.Key, c = new[] { a, b } }),
            "atlasTaskOverlay");

        Assert.Equal([a, b], overlay["containers"]!.AsArray().Select(c => c!["container"]!.GetValue<string>()), StringComparer.Ordinal);
        Assert.All(overlay["containers"]!.AsArray(), c => Assert.Empty(c!["counts"]!.AsArray()));
        Assert.Equal(0, overlay["total"]!.GetValue<int>());
        Assert.Equal("REFUSED",
            Code(await site.QueryAsync(OverlayQuery,
                new { p = g.Cs.Key, c = Enumerable.Range(0, 201).Select(i => $"C:/r/{i}").ToArray() })));
        Assert.Equal("NOT_FOUND", Code(await site.QueryAsync(OverlayQuery, new { p = "NOPE", c = new[] { a } })));
    }

    [Fact]
    public async Task AtlasTaskOverlay_TaskInTwoContainers_TotalOnce()
    {
        await using var g = await shared.WorldAsync();
        var repo = $"C:/repo{g.Suffix}";
        var ubt = TaskHub.Ubt(g.Hub);
        var one = await ubt.CreateTaskAsync(new NewTask(g.Cs.Key, "touches A and B"), ChangeContext.Owner, Ct);
        var two = await ubt.CreateTaskAsync(new NewTask(g.Cs.Key, "touches A"), ChangeContext.Owner, Ct);
        var sibling = await ubt.CreateTaskAsync(new NewTask(g.Cs.Key, "touches AB only"), ChangeContext.Owner, Ct);
        var other = await ubt.CreateTaskAsync(new NewTask(g.Wk.Key, "another project's"), ChangeContext.Owner, Ct);

        static string Task(TaskView t)
        {
            return "task:" + t.DisplayId;
        }

        await g.EdgesAsync(g.Personal, ($"file:{repo}/A/x.cs", "cites", Task(one)),
            (Task(one), "links-to", $"file:{repo}/B/y.cs"),
            ($"file:{repo}/A/sub/z.cs", "names", Task(two)), ($"file:{repo}/AB/q.cs", "cites", Task(sibling)),
            ($"file:{repo}/A/x.cs", "cites", Task(other)),
            ($"file:{repo}/A/x.cs", "implements", "task:" + sibling.DisplayId)); // another kind: not a touch
        using var site = await SiteSession.SignInAsync(g.Hub);

        var overlay =
            Data(await site.QueryAsync(OverlayQuery, new { p = g.Cs.Key, c = new[] { $"{repo}/A", $"{repo}/B" } }),
                "atlasTaskOverlay");

        var status = one.DisplayStatus;
        Assert.Equal(two.DisplayStatus, status);
        var counts = overlay["containers"]!.AsArray().Select(c =>
                c!["counts"]!.AsArray().Select(n => (n!["status"]!.GetValue<string>(), n["count"]!.GetValue<int>()))
                    .ToList())
            .ToList();
        Assert.Equal([(status, 2)], counts[0]);
        Assert.Equal([(status, 1)], counts[1]);
        Assert.Equal(2, overlay["total"]!.GetValue<int>());
    }

    [Fact]
    public async Task AtlasTaskOverlay_ContainerOver1024_Refused()
    {
        await using var g = await shared.WorldAsync();
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.Equal("REFUSED",
            Code(await site.QueryAsync(OverlayQuery,
                new { p = g.Cs.Key, c = new[] { "C:/" + new string('a', 1022) } })));
        Assert.Null((await site.QueryAsync(OverlayQuery,
            new { p = g.Cs.Key, c = new[] { "C:/" + new string('a', 1021) } }))?["errors"]); // 1,024 passes
    }

    /// <summary>A work project's task is not counted from the personal scope, though personal files cite it.</summary>
    [Fact]
    public async Task AtlasTaskOverlay_ProjectOutsideTheScope_Nothing()
    {
        await using var g = await shared.WorldAsync();
        var a = $"C:/repo{g.Suffix}/A";
        var work = await TaskHub.Ubt(g.Hub)
            .CreateTaskAsync(new NewTask(g.Wk.Key, "a client's"), ChangeContext.Owner, Ct);
        // the edge, the file and the task node it creates are all personal
        await g.EdgesAsync(g.Personal, ($"file:{a}/x.cs", "cites", "task:" + work.DisplayId));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var personal = Data(await site.QueryAsync(OverlayQuery, new { p = g.Wk.Key, c = new[] { a } }),
            "atlasTaskOverlay");
        var scoped = Data(await site.QueryAsync(OverlayQuery, new { p = g.Wk.Key, c = new[] { a }, s = g.WkScope }),
            "atlasTaskOverlay");

        Assert.Equal(0, personal["total"]!.GetValue<int>());
        Assert.Empty(personal["containers"]![0]!["counts"]!.AsArray());
        Assert.Equal(1, scoped["total"]!.GetValue<int>()); // positive control
    }

    /// <summary>The shared hub may hold other tests' pushes: only this test's checks are asserted.</summary>
    [Fact]
    public async Task AtlasActivity_GenerationNamesItsViews_SourceChecksRead()
    {
        await using var g = await shared.WorldAsync();
        await Generations(g).RecordAsync(new AtlasGenerationDraft(AtlasGeneration.ByPush, g.Hub.Time.GetUtcNow(),
                new Dictionary<long, AtlasOrgCounts> { [g.Personal] = AtlasOrgCounts.Zero }, 0, 0,
                Views: [AtlasView.Hooks, AtlasView.Landscape]), ChangeContext.Owner, Ct);
        var mine = (await g.Hub.App.Services.GetRequiredService<AtlasSourceChecks>()
                .CheckAsync(g.Hub.App.Services.GetRequiredService<IGraphService>(), Ct))
            .Where(c => c.OrgId == g.Personal).Select(c => SiteAtlasGeneration.TypedId("AtlasSourceCheck", c.Id))
            .ToHashSet(StringComparer.Ordinal);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var generation = Data(await site.QueryAsync("{ atlasGenerations(first: 1) { edges { node { views countedOrgIds } } } }"),
            "atlasGenerations")["edges"]![0]!["node"]!;
        var checks = Data(await site.QueryAsync(
                "{ atlasSourceVerdicts(first: 50) { edges { node { id view outcome sourcesChanged reason orgId } } } }"),
                "atlasSourceVerdicts")["edges"]!.AsArray()
            .Where(c => mine.Contains(c!["node"]!["id"]!.GetValue<string>())).ToList();

        Assert.Equal(["LANDSCAPE", "HOOKS"], generation["views"]!.AsArray().Select(v => v!.GetValue<string>()), StringComparer.Ordinal);
        // each check names the organisation it checked
        Assert.Equal([g.Personal], generation["countedOrgIds"]!.AsArray().Select(v => v!.GetValue<long>()));
        Assert.All(checks, c => Assert.Equal(g.Personal, c!["node"]!["orgId"]!.GetValue<long>()));
        Assert.Equal(AtlasViews.All.Count, mine.Count);
        Assert.Equal(mine.Count, checks.Count);
        Assert.All(checks, c => Assert.Equal("unchanged", c!["node"]!["outcome"]!.GetValue<string>()));
        Assert.Contains(checks,
            c => string.Equals(c!["node"]!["view"]!.GetValue<string>(), "DATA_MODEL", StringComparison.Ordinal));
    }
}
