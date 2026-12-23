using System.Text.Json;
using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Storage;

namespace AgentsHub.Atlas;

/// <summary>The view definitions (D168) and their units (D180).</summary>
public static class AtlasViews
{
    /// <summary>A capped set's card says this many and more ("2,000+").</summary>
    public const int NodeCap = 2000;

    public const int EdgeCap = 6000;

    /// <summary>A table's module (D180).</summary>
    public static readonly SetField TableModule = new(NodeKinds.Table, "module", SetFieldOp.Distinct);

    /// <summary>A scenario's steps (D180).</summary>
    public static readonly SetField ScenarioSteps = new(NodeKinds.Scenario, "steps", SetFieldOp.ArraySum);

    private static readonly string[] HarnessOrigins =
    [
        P("settings-hooks"), P("hook-callees"), P("skills"), P("agents"), P("rules"), P("mcp-config"), P("claude-md"),
        P("hook-wiring"), P("configs")
    ];

    /// <summary>A table-to-table edge, self references included.</summary>
    public static readonly EdgeEnds TableReference = new(NodeKinds.Table, EdgeKinds.References, NodeKinds.Table);

    /// <summary>Every view, in AtlasView order.</summary>
    public static IReadOnlyList<AtlasViewDef> All { get; } =
    [
        // no view reads a fact, task or card: the home cache relies on it
        new(AtlasView.Landscape, [.. HarnessOrigins, P("deploy-probe"), P("deploy-script")],
            [
                NodeKinds.Hook, NodeKinds.Script, NodeKinds.Skill, NodeKinds.Agent, NodeKinds.Rule, NodeKinds.McpServer,
                NodeKinds.ClaudeMd, NodeKinds.Tool,
                NodeKinds.Model, NodeKinds.File, NodeKinds.Repo, NodeKinds.HookVerb, NodeKinds.Account,
                NodeKinds.Service, NodeKinds.Config, NodeKinds.Command
            ],
            [EdgeKinds.Runs, EdgeKinds.References, EdgeKinds.Implements])
        {
            OriginKinds = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                [P("deploy-probe")] = [NodeKinds.Account, NodeKinds.Service],
                [P("deploy-script")] = [NodeKinds.Account, NodeKinds.Service]
            }
        },
        new(AtlasView.Project,
            [P("slnx"), P("csproj"), P("proto"), P("cli-verbs"), P("hook-verbs"), P("c4"), P("planned")],
            [
                NodeKinds.System, NodeKinds.Container, NodeKinds.Component, NodeKinds.SolutionProject,
                NodeKinds.TestProject, NodeKinds.Rpc,
                NodeKinds.CliVerb, NodeKinds.HookVerb, NodeKinds.Table, NodeKinds.File, NodeKinds.Repo
            ],
            [EdgeKinds.References, EdgeKinds.Implements])
        {
            Overlays = [CommitCounts.Origin]
        },
        // no edge kind (D27): a scenario's edges end at nodes outside this view; ScenariosNamingAsync reads them
        new(AtlasView.Dynamic, [P("scenarios")], [NodeKinds.Scenario], []),
        // the probe before the install script: a node's rows merge in this order, as viewOrigins.deployment on the web
        new(AtlasView.Deployment, [P("deploy-probe"), P("deploy-script")],
            [
                NodeKinds.Service, NodeKinds.Account, NodeKinds.Directory, NodeKinds.Endpoint, NodeKinds.RegistryKey,
                NodeKinds.File
            ],
            [EdgeKinds.References]),
        new(AtlasView.DataModel, [P("ef-model")], [NodeKinds.Table, NodeKinds.File],
            [EdgeKinds.References, EdgeKinds.Implements]),
        new(AtlasView.Matrix, [P("csproj")], [NodeKinds.SolutionProject, NodeKinds.TestProject, NodeKinds.Package],
            [EdgeKinds.References]),
        new(AtlasView.Decisions, [P("decision-citations")], [NodeKinds.Decision, NodeKinds.File],
            [EdgeKinds.Implements, EdgeKinds.Cites]),
        new(AtlasView.Hooks, [P("settings-hooks"), P("rules")], [NodeKinds.Hook, NodeKinds.Rule, NodeKinds.Script],
            [EdgeKinds.Runs, EdgeKinds.Implements])
    ];

    private static string P(string name)
    {
        return "parser:" + name;
    }

    public static IReadOnlyList<AtlasView> Of(IEnumerable<string> origins)
    {
        ArgumentNullException.ThrowIfNull(origins);
        var wrote = origins.ToHashSet(StringComparer.Ordinal);
        return [.. All.Where(d => d.Origins.Concat(d.Overlays).Any(wrote.Contains)).Select(d => d.View)];
    }

    /// <summary>A generation's stored views, comma-separated; null when none is given.</summary>
    public static string? Format(IReadOnlyCollection<AtlasView>? views)
    {
        return views is null ? null : string.Join(',', views.Distinct().Order());
    }

    /// <summary>The stored views back; a name no view has any more is left out.</summary>
    public static IReadOnlyList<AtlasView> Parse(string? stored)
    {
        return string.IsNullOrEmpty(stored)
            ? []
            :
            [
                .. stored.Split(',').Select(s => Enum.TryParse<AtlasView>(s, false, out var v) ? (AtlasView?)v : null)
                    .OfType<AtlasView>().Distinct().Order()
            ];
    }

    public static AtlasViewDef Def(AtlasView view)
    {
        return All.FirstOrDefault(d => d.View == view) ??
               throw new RefusedException($"atlas view {view} is not known");
    }

    public static IReadOnlyList<SetField> Fields(AtlasView view)
    {
        return view switch
        {
            AtlasView.DataModel => [TableModule],
            AtlasView.Dynamic => [ScenarioSteps],
            _ => []
        };
    }

    /// <summary>A view's units (D180) over the cut set; matches the web's cardCounts.</summary>
    public static IReadOnlyList<AtlasUnit> Units(AtlasView view, AtlasUnitInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        int N(params string[] kinds)
        {
            return kinds.Sum(k => inputs.NodesByKind.GetValueOrDefault(k));
        }

        int E(string kind)
        {
            return inputs.EdgesByKind.GetValueOrDefault(kind);
        }

        var nodes = inputs.NodesByKind.Values.Sum();
        var edges = inputs.EdgesByKind.Values.Sum();
        return view switch
        {
            AtlasView.Project =>
            [
                new AtlasUnit("repositories", N(NodeKinds.Repo)), new AtlasUnit("containers", N(NodeKinds.Container)),
                new AtlasUnit("components", N(NodeKinds.Component))
            ],
            AtlasView.Dynamic =>
            [
                new AtlasUnit("scenarios", N(NodeKinds.Scenario)),
                new AtlasUnit("steps", inputs.Fields.GetValueOrDefault(ScenarioSteps))
            ],
            AtlasView.DataModel =>
            [
                new AtlasUnit("tables", N(NodeKinds.Table)),
                new AtlasUnit("modules", inputs.Fields.GetValueOrDefault(TableModule)),
                new AtlasUnit("references", inputs.EdgesByEnds.GetValueOrDefault(TableReference))
            ],
            AtlasView.Matrix =>
            [
                new AtlasUnit("projects", N(NodeKinds.SolutionProject, NodeKinds.TestProject)),
                new AtlasUnit("packages", N(NodeKinds.Package)), new AtlasUnit("references", E(EdgeKinds.References))
            ],
            _ => [new AtlasUnit("nodes", nodes), new AtlasUnit("edges", edges)]
        };
    }

    private static int FieldValue(SetField f,
        IReadOnlyList<(NodeView Node, IReadOnlyList<GraphNodeAttrView> Attrs)> nodes)
    {
        var values = new HashSet<string>(StringComparer.Ordinal);
        var sum = 0;
        foreach (var a in nodes.Where(n => string.Equals(n.Node.Ref.Kind, f.NodeKind, StringComparison.Ordinal))
                     .SelectMany(n => n.Attrs))
        {
            using var doc = JsonDocument.Parse(a.Json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty(f.Field, out var v))
                continue;
            if (f.Op == SetFieldOp.Distinct &&
                v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Array or JsonValueKind.Object))
                values.Add(v
                    .GetRawText()); // the stored canonical JSON text, as the store's count compares it: a string "1" is not 1
            else if (f.Op == SetFieldOp.ArraySum && v.ValueKind == JsonValueKind.Array)
                sum += v.GetArrayLength();
        }

        return f.Op == SetFieldOp.Distinct ? values.Count : sum;
    }

    public static AtlasUnitInputs InputsOf(AtlasView view, ParsedSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        return InputsOf(view, [.. set.Nodes.Select(n => (n.Node, n.Attrs))], [.. set.Edges.Select(e => e.Edge)]);
    }

    public static AtlasUnitInputs InputsOf(AtlasSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        return InputsOf(set.View, [.. set.Nodes.Select(n => (n.Node, n.Attrs))], [.. set.Edges.Select(e => e.Edge)]);
    }

    private static AtlasUnitInputs InputsOf(AtlasView view,
        IReadOnlyList<(NodeView Node, IReadOnlyList<GraphNodeAttrView> Attrs)> nodes, IReadOnlyList<EdgeView> edges)
    {
        var fields = Fields(view).ToDictionary(f => f, f => FieldValue(f, nodes));
        return new AtlasUnitInputs(
            nodes.GroupBy(n => n.Node.Ref.Kind, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal),
            edges.GroupBy(e => e.Kind, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal), fields,
            edges.GroupBy(e => new EdgeEnds(e.From.Kind, e.Kind, e.To.Kind)).ToDictionary(g => g.Key, g => g.Count()));
    }

    public static AtlasUnitInputs InputsOf(ParsedSetCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        return new AtlasUnitInputs(counts.NodesByKind, counts.EdgesByKind, counts.Fields, counts.EdgesByEnds);
    }
}
