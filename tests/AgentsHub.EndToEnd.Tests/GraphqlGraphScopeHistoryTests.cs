using AgentsHub.Graph;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlGraphScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Past pictures of the graph and the Atlas are judged by the edges and directories of their instant.</summary>
public sealed class GraphqlGraphScopeHistoryTests
{
    // an unresolved link in a past picture is judged by the edges of that instant, not the live ones
    [Fact]
    public async Task UnresolvedLink_AsOf_JudgedByTheEdgesOfThatInstant()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var graph = h.Services.GetRequiredService<IGraphService>();
        var acme = await OrgAsync(h, MemoryHub.WorkOrg);
        var (card, ghost) = (MemoryImporter.CardNode(s.Cards["wk-plan"].Path), new NodeRef("card-ref", "temp-ghost"));
        await graph.ReplaceEdgesAsync(acme, "parser:seed", "C:/seed/ghost.md", [new EdgeDraft(card, "links-to", ghost)],
            ChangeContext.Owner, Ct,
            [new NodeDraft(ghost, "temp-ghost", true)]);
        var then = h.Hub.Time.GetUtcNow().AddSeconds(1);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        await graph.ReplaceEdgesAsync(acme, "parser:seed", "C:/seed/ghost.md", [], ChangeContext.Owner, Ct);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));

        async Task<(bool Listed, int Removed)> WalkAsync(object scope, DateTimeOffset? at)
        {
            var body = await h.QueryAsync(GraphWalkQuery, new { f = "task:WK-1", d = 2, s = scope, at });
            NoErrors(body);
            var walk = body!["data"]!["graphWalk"]!;
            return (Refs(walk["nodes"]).Contains(ghost.ToString()),
                walk["asOf"]?["removedNodes"]?.GetValue<int>() ?? 0);
        }

        // the link itself as the focus: found, or the answer of a node that does not exist
        async Task<string> FocusAsync(object scope, DateTimeOffset? at)
        {
            return (await h.QueryAsync(GraphWalkQuery, new { f = ghost.ToString(), d = 1, s = scope, at }))?["errors"]?
                [0]?["extensions"]?["code"]?.GetValue<string>() ?? "found";
        }

        Assert.Equal((true, 1), await WalkAsync(new { project = "WK" }, then));
        // named then by a card of WK; by nothing now; by no card P2 sees at either instant
        Assert.Equal(("found", "NOT_FOUND", "NOT_FOUND", "NOT_FOUND"), (await FocusAsync(new { project = "WK" }, then),
            await FocusAsync(new { project = "WK" }, null),
            await FocusAsync(new { project = P2 }, then), await FocusAsync(new { project = P2 }, null)));
    }

    // a deleted card shown by two directories: the past picture must not depend on the order the import removed its rows
    [Fact]
    public async Task DeletedCard_SeenThroughTwoRoots_AbsentFromEveryPastPicture()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("junctions are a Windows thing");
        var s = await SeedAsync();
        await using var h = s.Hub;
        TestLinks.Junction(Path.Combine(h.Root("second"), "org-link"), h.Root("acme-org"));
        await ImportAsync(h);
        var reader = h.Services.GetRequiredService<HubReader>();

        Task<List<bool>> RowsAsync()
        {
            return reader.ReadAsync<MemoryDbContext, List<bool>>((db, c) =>
                db.CardVisibilities.Where(v => db.Cards.Any(k => k.Id == v.CardId && k.Slug == "org-wide"))
                    .Select(v => v.IsRemoved).ToListAsync(c), Ct);
        }

        // the premise: one card, shown live by two directories (the organisation's, P2's through the junction)
        Assert.Equal([false, false], await RowsAsync());
        await SourcedByAsync(h, s, "org-wide");
        var before = h.Hub.Time.GetUtcNow().AddSeconds(30);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        object wk = new { project = "WK" }, p2 = new { project = P2 }, acme = new { org = "Acme" };
        Assert.Equal(("org-wide org-wide-edge", "org-wide org-wide-edge"),
            (await PictureAsync(h, s, wk, null, "org-wide"), await PictureAsync(h, s, p2, null, "org-wide")));

        File.Delete(s.Cards["org-wide"].Path);
        await ImportAsync(h);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal([true, true], await RowsAsync());

        // before the deletion both directories showed it to WK, P2 and the organisation; none of them has it in that picture, nor now
        foreach (var at in new DateTimeOffset?[] { before, null })
            Assert.Equal(("", "", ""), (await PictureAsync(h, s, wk, at, "org-wide"),
                await PictureAsync(h, s, p2, at, "org-wide"),
                await PictureAsync(h, s, acme, at, "org-wide")));
    }

    // a card shown by one directory, then another, then deleted: each past instant is judged by the rows of that instant
    [Fact]
    public async Task DeletedCard_AsOf_AbsentWhicheverDirectoryShowedIt()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        await SourcedByAsync(h, s, "org-wide");
        var p2 = (await h.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(p => p.Key == P2);
        var writer = h.Services.GetRequiredService<HubWriter>();

        Task ChangeAsync(Func<MemoryDbContext, Task> change)
        {
            return writer.WriteAsync(ChangeContext.Owner, async (w, c) =>
            {
                var db = w.Db<MemoryDbContext>();
                await change(db);
                return await db.SaveChangesAsync(c);
            }, Ct);
        }

        var (id, dir) = (0L, 0L);
        await ChangeAsync(async db =>
        {
            id = await db.Cards.Where(k => k.Slug == "org-wide").Select(k => k.Id).SingleAsync(Ct);
            var shown = await db.Directories.Where(d => d.ProjectId == p2.Id).OrderBy(d => d.Id).FirstAsync(Ct);
            dir = shown.Id;
            db.CardVisibilities.Add(new CardVisibility
            { CardId = id, DirectoryId = dir, OrgId = shown.OrgId, FileName = "org-rule.md" });
        });
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        await ChangeAsync(async db =>
        {
            foreach (var row in await db.CardVisibilities
                         .Where(v => v.CardId == id && !v.IsRemoved && v.DirectoryId != dir).ToListAsync(Ct))
                row.IsRemoved = true;
        });
        var between = h.Hub.Time.GetUtcNow().AddSeconds(30);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        await ChangeAsync(async db =>
        {
            foreach (var row in await db.CardVisibilities.Where(v => v.CardId == id && !v.IsRemoved).ToListAsync(Ct))
                row.IsRemoved = true;
            foreach (var row in await db.CardFacts.Where(cf => cf.CardId == id && !cf.IsRemoved).ToListAsync(Ct))
                row.IsRemoved = true;
        });
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        object wk = new { project = "WK" }, inP2 = new { project = P2 }, acme = new { org = "Acme" };

        // as of the seeding the organisation's directory showed it to WK, P2 and the organisation; at `between` only P2's directory did, to P2
        // and the organisation; no scope has it in either picture, nor now - and now no edge whose source is its file either
        foreach (var at in new DateTimeOffset?[] { s.At, between, null })
            Assert.Equal(("", "", ""), (await PictureAsync(h, s, wk, at, "org-wide"),
                await PictureAsync(h, s, inP2, at, "org-wide"),
                await PictureAsync(h, s, acme, at, "org-wide")));
    }

    // the Atlas's as-of read keeps its own hidden sources: a deleted card's file and edges stay out of it as of the walk's
    [Fact]
    public async Task DeletedCard_AtlasAsOf_AbsentFromEveryPastPicture()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var (graph, acmeId) = (h.Services.GetRequiredService<IGraphService>(), await OrgAsync(h, MemoryHub.WorkOrg));
        var key = CardFingerprinter.NodeKey(s.Cards["org-wide"].Path);
        // two edges of the view's origin parsed from the card's file: one to a file node at its path, one between two tables that every scope sees
        await graph.ReplaceEdgesAsync(acmeId, "parser:ef-model", key, [
            new EdgeDraft(new NodeRef("file", key), "implements", new NodeRef("table", "orders")),
            new EdgeDraft(new NodeRef("table", "orders"), "references", new NodeRef("table", "customers"))
        ], ChangeContext.Owner, Ct);
        var before = h.Hub.Time.GetUtcNow().AddSeconds(30);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        object wk = new { project = "WK" }, p2 = new { project = P2 }, acme = new { org = "Acme" };
        // the premise: live, WK, P2 and the organisation each read the card's file and the edge parsed from it
        Assert.Equal(("org-wide org-wide-edge", "org-wide org-wide-edge", "org-wide org-wide-edge"),
            (await AtlasPictureAsync(h, s, wk, null), await AtlasPictureAsync(h, s, p2, null),
                await AtlasPictureAsync(h, s, acme, null)));

        File.Delete(s.Cards["org-wide"].Path);
        await ImportAsync(h);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));

        // as of the instant before the deletion, when each of them saw the card; and now: none has its file or its edge in the picture
        foreach (var at in new DateTimeOffset?[] { before, null })
            Assert.Equal(("", "", ""),
                (await AtlasPictureAsync(h, s, wk, at), await AtlasPictureAsync(h, s, p2, at),
                    await AtlasPictureAsync(h, s, acme, at)));
    }
}
