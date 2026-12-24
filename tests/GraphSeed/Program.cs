using System.Globalization;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;

// GraphSeed <scenario...> <hub config arguments...>: starts the hub core over the given database with no site port,
// writes the named graph scenarios into the personal organisation and stops. The web smoke runs it before the hub.
//   small - doc:/seed/small.md and 12 neighbours in 3 columns (5, 4, 3; 3 of them facts) with two brackets: 14 edges.
//           With Memory:Enabled the facts are real ones of the seed's own project GS; off, the keys are F-901..903
//   big   - doc:/seed/hub.md and 400 neighbours of 8 kinds (50 each), one edge each: 401 nodes, 400 edges
var scenarios = args.TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
if (scenarios.Count == 0 || scenarios.Any(s => s is not ("small" or "big")))
{
    await Console.Error.WriteLineAsync("usage: GraphSeed small|big [small|big] <hub config arguments...>");
    return 2;
}

// never the installed hub's database: without a data path the core would open (and migrate) the machine's default one
if (!args.Where((a, i) => a.StartsWith("--Hub:DataPath=", StringComparison.OrdinalIgnoreCase)
        ? a.Length > "--Hub:DataPath=".Length
        : string.Equals(a, "--Hub:DataPath", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
          args[i + 1].Length > 0).Any())
{
    await Console.Error.WriteLineAsync(
        "GraphSeed: refused - pass --Hub:DataPath=<test database>; it never runs over the default database");
    return 2;
}

var app = AgentsHub.Core.Program.Build([.. args[scenarios.Count..], "--Hub:SitePort=0"],
    // the seed never queries GraphQL: the schema is built on first use only
    b => b.Services.AddGraphQLServer().ModifyOptions(o => o.LazyInitialization = true));
await app.StartAsync();
try
{
    var graph = app.Services.GetService<IGraphService>()
                ?? throw new InvalidOperationException("the graph is not enabled: pass --Graph:Enabled=true");
    var ubt = app.Services.GetRequiredService<IUbtService>();
    var ct = CancellationToken.None;
    // the organisation `aghub project add` uses for a personal project ("Personal", HubGrpcService.ProjectAdd), so "All projects" sees it
    var org = (await ubt.OrgsAsync(ct))
              .FirstOrDefault(o => o.Name == nameof(DataClass.Personal) && o.DataClass == DataClass.Personal)?.Id
              ?? await ubt.CreateOrgAsync(nameof(DataClass.Personal), DataClass.Personal, ChangeContext.Owner, ct);
    foreach (var s in scenarios.Distinct())
    {
        var (nodes, edges, source) = s == "small"
            ? Small(await FactKeysAsync(app.Services.GetService<IMemoryService>(), ubt, ct))
            : Big();
        await graph.UpsertNodesAsync(org, nodes, ChangeContext.Owner, ct);
        var diff = await graph.ReplaceEdgesAsync(org, "parser:seed", source, edges, ChangeContext.Owner, ct);
        await Console.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"{s}: {nodes.Count} nodes, {diff.Added} edges added"));
    }
}
finally
{
    await app.StopAsync();
    await app.DisposeAsync();
}

return 0;

static NodeDraft Node(string kind, string key, string label)
{
    return new NodeDraft(new NodeRef(kind, key), label);
}

// The keys of small's three fact nodes. Memory off: fixed keys with no fact behind them. Memory on: facts of project GS,
// which no other project's list, count or "everywhere" group reads; a second run finds them by their text.
static async Task<string[]> FactKeysAsync(IMemoryService? memory, IUbtService ubt, CancellationToken ct)
{
    string[] texts = ["Seed fact 901", "Seed fact 902", "Seed fact 903"];
    if (memory is null)
        return ["F-901", "F-902", "F-903"];
    const string key = "GS";
    var project = (await ubt.ProjectsAsync(ct)).FirstOrDefault(p => p.Key == key)
                  ?? await ubt.AddProjectAsync(
                      new NewProject(nameof(DataClass.Personal), DataClass.Personal, key, "Graph seed"),
                      ChangeContext.Owner, ct);
    var have = (await memory.ListFactsAsync(
        new FactQuery(OrgScope.Project(project.Id), ProjectId: project.Id, Limit: 50), ct)).Facts;
    var keys = new List<string>();
    foreach (var text in texts)
        keys.Add((have.FirstOrDefault(f => f.Text == text)
                  ?? await memory.AddFactAsync(new NewFact(project.OrgId, project.Id, FactType.Reference, text),
                      ChangeContext.Owner, ct)).DisplayId);
    return [.. keys];
}

static (IReadOnlyList<NodeDraft> Nodes, IReadOnlyList<EdgeDraft> Edges, string Source) Small(string[] facts)
{
    var focus = Node(NodeKinds.Doc, "/seed/small.md", "Seed small");
    var fact1 = Node(NodeKinds.Fact, facts[0], "Seed fact 901");
    var fact2 = Node(NodeKinds.Fact, facts[1], "Seed fact 902");
    var rule = Node(NodeKinds.Rule, "seed-rule-1", "Seed rule 1");
    var skill = Node(NodeKinds.Skill, "seed-skill-1", "Seed skill 1");
    var script = Node(NodeKinds.Script, "seed-script-1", "Seed script 1");
    var config1 = Node(NodeKinds.Config, "seed-config-1", "Seed config 1");
    var config2 = Node(NodeKinds.Config, "seed-config-2", "Seed config 2");
    var fact3 = Node(NodeKinds.Fact, facts[2], "Seed fact 903");
    var agent = Node(NodeKinds.Agent, "seed-agent-1", "Seed agent 1");
    var hook1 = Node(NodeKinds.Hook, "seed-hook-1", "Seed hook 1");
    var hook2 = Node(NodeKinds.Hook, "seed-hook-2", "Seed hook 2");
    var mcp = Node(NodeKinds.McpServer, "seed-mcp-1", "Seed MCP server 1");

    EdgeDraft E(NodeDraft a, string kind, NodeDraft b)
    {
        return new EdgeDraft(a.Ref, kind, b.Ref);
    }

    IReadOnlyList<EdgeDraft> edges =
    [
        E(focus, EdgeKinds.Holds, fact1), E(focus, EdgeKinds.Holds, fact2), E(focus, EdgeKinds.Names, rule),
        E(focus, EdgeKinds.Names, skill),
        E(focus, EdgeKinds.Runs, script),
        E(rule, EdgeKinds.References, config1), E(rule, EdgeKinds.References, config2),
        E(skill, EdgeKinds.Holds, fact3), E(script, EdgeKinds.Runs, agent),
        E(config1, EdgeKinds.Names, hook1), E(config1, EdgeKinds.Names, hook2), E(agent, EdgeKinds.References, mcp),
        // the two brackets: inside column 1 and inside column 2
        E(rule, EdgeKinds.Names, skill), E(config1, EdgeKinds.LinksTo, config2)
    ];
    return ([focus, fact1, fact2, rule, skill, script, config1, config2, fact3, agent, hook1, hook2, mcp], edges,
        "/seed/small.md");
}

static (IReadOnlyList<NodeDraft> Nodes, IReadOnlyList<EdgeDraft> Edges, string Source) Big()
{
    var focus = Node(NodeKinds.Doc, "/seed/hub.md", "Seed hub");
    // eight kinds of eight display types (vocab.ts nodeKindType): rule, skill, agent, hook, script, config, mcp, code
    string[] kinds =
    [
        NodeKinds.Rule, NodeKinds.Skill, NodeKinds.Agent, NodeKinds.Hook, NodeKinds.Script, NodeKinds.Config,
        NodeKinds.McpServer, NodeKinds.Rpc
    ];
    var nodes = new List<NodeDraft> { focus };
    var edges = new List<EdgeDraft>();
    foreach (var kind in kinds)
        for (var i = 1; i <= 50; i++)
        {
            var n = Node(kind, string.Create(CultureInfo.InvariantCulture, $"seed-hub-{kind}-{i:000}"),
                string.Create(CultureInfo.InvariantCulture, $"Hub {kind} {i:000}"));
            nodes.Add(n);
            edges.Add(new EdgeDraft(focus.Ref, EdgeKinds.Names, n.Ref));
        }

    return (nodes, edges, "/seed/hub.md");
}
