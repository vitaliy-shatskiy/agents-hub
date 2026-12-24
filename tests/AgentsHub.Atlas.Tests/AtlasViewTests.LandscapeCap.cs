using AgentsHub.Graph;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Atlas.Tests;

public sealed partial class AtlasViewTests
{
    [Fact]
    public async Task Landscape_OverTheCap_SmallGroupsKept()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var scripts = Enumerable.Range(1, 2100)
            .Select(i => new NodeRef(NodeKinds.Script, $"C:/tools/s{i:D4}.ps1")).ToList();
        await WriteAsync(h, h.Personal, "parser:hook-callees", "C:/tools/hooks.manifest.json", [],
            [.. scripts.Select(s => new NodeAttrDraft(s, """{"lang":"ps1"}"""))]);
        var (file, config) = (new NodeRef(NodeKinds.File, "C:/home/.claude/settings.json"),
            new NodeRef(NodeKinds.Config, "~/.claude/settings.json"));
        await WriteAsync(h, h.Personal, "parser:configs", "C:/home/.claude/settings.json",
            [new EdgeDraft(file, EdgeKinds.Implements, config, Line: 1)]);
        var (service, account) = (new NodeRef(NodeKinds.Service, "Cafe"),
            new NodeRef(NodeKinds.Account, @"NT SERVICE\Cafe"));
        await WriteAsync(h, h.Personal, "parser:deploy-script", "C:/home/repo/deploy/install-service.ps1",
            [new EdgeDraft(service, EdgeKinds.References, account)],
            [new NodeAttrDraft(service, """{"state":"declared"}""", 22)]);

        var set = await Service(h).ViewAsync(AtlasView.Landscape, Personal(h), null, Ct);

        Assert.Equal((true, AtlasViews.NodeCap), (set.NodesCapped, set.Nodes.Count));
        var refs = set.Nodes.Select(n => n.Node.Ref).ToHashSet();
        Assert.Superset(new HashSet<NodeRef>([file, config, service, account]), refs);
        Assert.Contains(set.Edges, e => e.Edge.From == file && e.Edge.To == config);
        Assert.Equal(AtlasViews.NodeCap - 4,
            refs.Count(r => string.Equals(r.Kind, NodeKinds.Script, StringComparison.Ordinal)));
        Assert.Contains(scripts[0], refs);
        Assert.DoesNotContain(scripts[^1], refs);
    }
}
