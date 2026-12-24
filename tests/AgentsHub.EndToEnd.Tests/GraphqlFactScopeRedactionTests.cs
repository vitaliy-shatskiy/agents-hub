using AgentsHub.Graph;
using AgentsHub.Memory.Freshness;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Stale reasons, history rows and source changes that name a card outside the scope are redacted.</summary>
public sealed class GraphqlFactScopeRedactionTests
{
    [Fact]
    public async Task StaleReasons_AndHistory_CardOutsideTheScope_Redacted()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var (k1, k2) = (CardFingerprinter.NodeKey(s.Cards["shared-a"].Path),
            CardFingerprinter.NodeKey(s.Cards["shared-b"].Path));
        await MemoryOf(h).MarkStaleAsync([s[Shared].Id], $"{k1} changed; {k2} gone", ChangeContext.Hub, Ct);
        const string Query = "query($l: String!, $s: FactScopeInput!) { fact(displayId: $l, scope: $s) { staleReasons "
                             + "history { edges { node { changes { field from to } } } } } }";

        var wk = await h.QueryAsync(Query, new { l = s[Shared].DisplayId, s = new { project = "WK" } });
        var p2 = await h.QueryAsync(Query, new { l = s[Shared].DisplayId, s = new { project = P2 } });

        NoErrors(wk);
        NoErrors(p2);
        var (wkJson, p2Json) = (wk!.ToJsonString(), p2!.ToJsonString());
        Assert.Contains("shared-a", wkJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("shared-b", wkJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("shared-b", p2Json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("shared-a", p2Json, StringComparison.OrdinalIgnoreCase);
        var reason = Assert.Single(wk["data"]!["fact"]!["staleReasons"]!.AsArray())!.GetValue<string>();
        Assert.Equal($"{k1} changed; (outside this scope) gone", reason);
    }

    [Fact]
    public async Task SourceChanges_FileCitedOnlyThroughAHiddenCard_NotListed()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var graph = h.Services.GetRequiredService<IGraphService>();
        var acme = await OrgAsync(h, MemoryHub.WorkOrg);
        var fact = new NodeRef("fact", s[Shared].DisplayId);

        NodeRef File(string name)
        {
            return new NodeRef("file", CardFingerprinter.NodeKey(Path.Combine(h.Root("work-repo"), name)));
        }

        // L cites one file through each card that holds it
        await graph.ReplaceEdgesAsync(acme, "parser:seed", CardFingerprinter.NodeKey(s.Cards["shared-a"].Path),
            [new EdgeDraft(fact, "cites", File("deploy-a.md"))], ChangeContext.Owner, Ct);
        await graph.ReplaceEdgesAsync(acme, "parser:seed", CardFingerprinter.NodeKey(s.Cards["shared-b"].Path),
            [new EdgeDraft(fact, "cites", File("deploy-b.md"))], ChangeContext.Owner, Ct);
        await MemoryOf(h).MarkStaleAsync([s[Shared].Id], "check deploy failed", ChangeContext.Hub, Ct);
        const string Query =
            "query($l: String!, $s: FactScopeInput!) { fact(displayId: $l, scope: $s) { sourceChanges { path } } }";

        async Task<List<string>> FilesAsync(object scope)
        {
            var body = await h.QueryAsync(Query, new { l = s[Shared].DisplayId, s = scope });
            NoErrors(body);
            return
            [
                .. body!["data"]!["fact"]!["sourceChanges"]!.AsArray()
                    .Select(c => Path.GetFileName(c!["path"]!.GetValue<string>())).Order(StringComparer.Ordinal)
            ];
        }

        Assert.Equal(["deploy-a.md"], await FilesAsync(new { project = "WK" }));
        Assert.Equal(["deploy-b.md"], await FilesAsync(new { project = P2 }));
        Assert.Equal(["deploy-a.md", "deploy-b.md"], await FilesAsync(new { org = "Acme" }));
    }
}
