using static AgentsHub.EndToEnd.Tests.GraphqlGraphScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A deleted card in every past picture of the graph, on a seeded hub of its own.</summary>
public sealed class GraphqlGraphScopeDeletedCardTests
{
    // a deleted card, or an edge parsed from it, appears in no picture: its node would be a dead end
    [Fact]
    public async Task DeletedCard_AsOf_AbsentFromEveryPastPicture()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        string[] slugs = ["org-wide", "wk-plan"];
        await SourcedByAsync(h, s, slugs);
        var before = h.Hub.Time.GetUtcNow().AddSeconds(30);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));
        object wk = new { project = "WK" }, p2 = new { project = P2 }, acme = new { org = "Acme" };
        // the premise: live, the organisation sees both cards and both edges
        Assert.Equal("org-wide org-wide-edge wk-plan wk-plan-edge", await PictureAsync(h, s, acme, null, slugs));

        File.Delete(s.Cards["org-wide"].Path);
        File.Delete(s.Cards["wk-plan"].Path);
        await ImportAsync(h);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(1));

        // as of the seeding and of an instant with the edges, when WK, P2 and the organisation each saw org-wide; and now
        foreach (var at in new DateTimeOffset?[] { s.At, before, null })
            Assert.Equal(("", "", ""),
                (await PictureAsync(h, s, wk, at, slugs), await PictureAsync(h, s, p2, at, slugs),
                    await PictureAsync(h, s, acme, at, slugs)));
    }
}
