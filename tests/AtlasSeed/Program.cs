using System.Globalization;
using System.Text.Json;
using AgentsHub.Atlas;
using AgentsHub.Atlas.Domain;
using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;

// AtlasSeed <repository> <hub config arguments...>: starts the hub core over the given database with no site port, writes an invented Atlas into the personal organisation as two generations, and stops.
// The web smoke runs it before it starts the hub. <repository> is the directory of a registered project: the project view's nodes are written from files under it, so they carry that project's key.
// Generation 2 changes one hook's budget, drops the skill s13, adds the skill fresh and adds a column to the table ubt_Task.
if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
{
    await Console.Error.WriteLineAsync(
        "usage: AtlasSeed <repository directory of a registered project> <hub config arguments...>");
    return 2;
}

// never the installed hub's database: without a data path the core would open and migrate the machine's default one
if (!args.Where((a, i) => a.StartsWith("--Hub:DataPath=", StringComparison.OrdinalIgnoreCase)
        ? a.Length > "--Hub:DataPath=".Length
        : string.Equals(a, "--Hub:DataPath", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
          args[i + 1].Length > 0).Any())
{
    await Console.Error.WriteLineAsync(
        "AtlasSeed: refused - pass --Hub:DataPath=<test database>; it never runs over the default database");
    return 2;
}

var repo = TextRefScan.NormalizePath(args[0]) ?? args[0];
var app = AgentsHub.Core.Program.Build([.. args[1..], "--Hub:SitePort=0"],
    b => b.Services.AddGraphQLServer().ModifyOptions(o => o.LazyInitialization = true));
await app.StartAsync();
try
{
    var graph = app.Services.GetService<IGraphService>()
                ?? throw new InvalidOperationException("the graph is not enabled: pass --Graph:Enabled=true");
    var generations = app.Services.GetRequiredService<AtlasGenerations>();
    var time = app.Services.GetRequiredService<TimeProvider>();
    var ubt = app.Services.GetRequiredService<IUbtService>();
    var ct = CancellationToken.None;
    var org = (await ubt.OrgsAsync(ct))
              .FirstOrDefault(o => o.Name == nameof(DataClass.Personal) && o.DataClass == DataClass.Personal)?.Id
              ?? await ubt.CreateOrgAsync(nameof(DataClass.Personal), DataClass.Personal, ChangeContext.Owner, ct);

    async Task<int> WriteAsync(IEnumerable<Slot> slots)
    {
        var edges = 0;
        foreach (var s in slots)
        {
            var diff = await graph.ReplaceEdgesAsync(org, s.Origin, s.Source, s.Edges, s.Nodes, s.Attrs,
                ChangeContext.Owner, ct);
            edges += diff.Added;
        }

        return edges;
    }

    async Task NextSecondAsync()
    {
        var now = time.GetUtcNow();
        var next = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)).AddSeconds(1).AddMilliseconds(50);
        await Task.Delay(next - now, time, ct);
    }

    async Task<string> GenerationAsync()
    {
        var g = await generations.RecordAsync(new AtlasGenerationDraft(AtlasGeneration.ByPush, time.GetUtcNow(),
            new Dictionary<long, AtlasOrgCounts> { [org] = AtlasOrgCounts.Zero }, 0, 0), ChangeContext.Owner, ct);
        return g.At.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
    }

    var first = await WriteAsync(Seed.First(repo, time.GetUtcNow()));
    // one Work-marked node, when the run has a work organisation (the seed makes none of its own)
    var work = (await ubt.OrgsAsync(ct)).FirstOrDefault(o => o.DataClass == DataClass.Work)?.Id;
    if (work is { } w)
    {
        var s = Seed.WorkSkill();
        await graph.ReplaceEdgesAsync(w, s.Origin, s.Source, s.Edges, s.Nodes, s.Attrs, ChangeContext.Owner, ct);
    }

    var at1 = await GenerationAsync();
    // an as-of address carries whole seconds, so each generation step waits for the next second to begin
    await NextSecondAsync();
    var second = await WriteAsync(Seed.Second(repo));
    await NextSecondAsync();
    var at2 = await GenerationAsync();
    // a source changed after the last generation: the five hooks of settings.local.json are flagged, two of them left in the Far stack
    var changedFile = new NodeRef(NodeKinds.File, Seed.LocalSettings);
    if (await graph.NodeAsync(changedFile, ct) is null)
        await Console.Error.WriteLineAsync("AtlasSeed: no file node for settings.local.json - nothing is flagged");
    else
        await graph.SetFingerprintAsync(changedFile, "seed:changed", ChangeContext.Owner, ct);
    await Console.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
        $"atlas: generation 1 at {at1}, {first} edges added; generation 2 at {at2}, {second} edges added"));
}
finally
{
    await app.StopAsync();
    await app.DisposeAsync();
}

return 0;

internal sealed record Slot(
    string Origin,
    string Source,
    IReadOnlyList<EdgeDraft> Edges,
    IReadOnlyList<NodeAttrDraft> Attrs,
    IReadOnlyList<NodeDraft>? Nodes = null);

internal static class Seed
{
    private const string Home = "C:/atlas-seed/home";

    public const string LocalSettings = Home + "/settings.local.json";

    private static readonly (string Event, string Name, int Order, int Budget, string Effect, string Impl, string?
        Script)[] Hooks =
        [
            ("PreToolUse", "kettle", 1, 500, "deny", "script", "kettle.js"),
            ("PreToolUse", "steam", 2, 300, "context", "host", "steam.ps1"),
            ("PreToolUse", "cup-check", 3, 200, "observe", "script", null),
            ("PreToolUse", "git-guard", 4, 1000, "deny", "script", "git-guard.js"),
            ("Stop", "lint", 1, 5000, "context", "script", "lint.sh"),
            ("SessionStart", "hello", 1, 100, "context", "script", null)
        ];

    private static NodeRef N(string kind, string key)
    {
        return new NodeRef(kind, key);
    }

    private static EdgeDraft E(NodeRef from, string kind, NodeRef to, string? attrs = null)
    {
        return new EdgeDraft(from, kind, to, Attrs: attrs);
    }

    private static NodeAttrDraft A(NodeRef node, object value, int? line = null)
    {
        return new NodeAttrDraft(node, JsonSerializer.Serialize(value), line);
    }

    private static NodeDraft L(NodeRef node, string label)
    {
        return new NodeDraft(node, label);
    }

    private static NodeRef Hook(string @event, string name)
    {
        return N(NodeKinds.Hook, $"{@event}:{name}");
    }

    private static NodeRef Skill(string name)
    {
        return N(NodeKinds.Skill, name);
    }

    private static NodeRef Script(string name)
    {
        return N(NodeKinds.Script, $"{Home}/hooks/{name}");
    }

    private static NodeRef Rule(string name)
    {
        return N(NodeKinds.Rule, name);
    }

    private static NodeRef File(string path)
    {
        return N(NodeKinds.File, path);
    }

    private static Slot HooksSlot(int kettleBudget)
    {
        return new Slot("parser:settings-hooks", $"{Home}/settings.json",
            [
                .. Hooks.Where(h => h.Script is not null)
                    .Select(h => E(Hook(h.Event, h.Name), EdgeKinds.Runs, Script(h.Script!)))
            ],
            [
                .. Hooks.Select(h => A(Hook(h.Event, h.Name),
                    new
                    {
                        @event = h.Event, order = h.Order,
                        matcher = h.Event != "PreToolUse" ? null : h.Order % 2 == 1 ? "Bash" : "Edit|Write",
                        budgetMs = h.Name == "kettle" ? kettleBudget : h.Budget, effect = h.Effect, impl = h.Impl
                    }, h.Order))
            ],
            [
                .. Hooks.Select(h => L(Hook(h.Event, h.Name), h.Name)),
                .. Hooks.Where(h => h.Script is not null).Select(h => L(Script(h.Script!), h.Script!))
            ]);
    }

    private static NodeRef Mcp(string name)
    {
        return N(NodeKinds.McpServer, name);
    }

    private static NodeRef Model(string name)
    {
        return N(NodeKinds.Model, name);
    }

    private static NodeRef Md(string path)
    {
        return N(NodeKinds.ClaudeMd, $"{Home}/{path}");
    }

    private static NodeRef Repo(string name)
    {
        return N(NodeKinds.Repo, $"C:/atlas-seed/src/{name}");
    }

    private static IEnumerable<string> Numbered(string stem, int count)
    {
        return Enumerable.Range(0, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{stem}{i:00}"));
    }

    private static IEnumerable<Slot> LandscapeSlots()
    {
        var local = Numbered("notify-", 5).ToArray();
        yield return new Slot("parser:hook-wiring", LocalSettings,
            [.. local.Select(n => E(Hook("Notification", n), EdgeKinds.Runs, Script("notify.js")))], [],
            [
                .. local.Select(n => L(Hook("Notification", n), n)), L(Script("notify.js"), "notify.js"),
                L(File(LocalSettings), "settings.local.json")
            ]);
        var plugin = Numbered("audit-", 7).ToArray();
        yield return new Slot("parser:hook-wiring", $"{Home}/plugins/audit/hooks/hooks.json",
            [.. plugin.Select(n => E(Hook("PostToolUse", n), EdgeKinds.Runs, Script("audit.ps1")))], [],
            [.. plugin.Select(n => L(Hook("PostToolUse", n), n)), L(Script("audit.ps1"), "audit.ps1")]);
        string[] servers = ["code-graph", "memory", "browser", "docs", "mail"];
        yield return new Slot("parser:mcp-config", $"{Home}/.mcp.json",
            [
                .. servers.Select(x => E(N(NodeKinds.Agent, "barista"), EdgeKinds.References, Mcp(x))),
                E(N(NodeKinds.Agent, "barista"), EdgeKinds.References, Model("coder-14b-q5")),
                E(N(NodeKinds.Agent, "roaster"), EdgeKinds.References, Model("rerank-base"))
            ], [],
            [
                .. servers.Select(x => L(Mcp(x), x)), L(Model("coder-14b-q5"), "coder-14b-q5"),
                L(Model("rerank-base"), "rerank-base")
            ]);
        string[] files = ["CLAUDE.md", "rules/memory.md", "agents/test-runner.md", "rules/git.md", "rules/style.md"];
        yield return new Slot("parser:claude-md", $"{Home}/CLAUDE.md",
        [
            .. files.Select(x => E(Repo("cafe"), EdgeKinds.References, Md(x))),
            E(Repo("roastery"), EdgeKinds.References, Md("CLAUDE.md")),
            E(Md("CLAUDE.md"), EdgeKinds.References, Rule("clean-cups")),
            E(Md("rules/memory.md"), EdgeKinds.References, Rule("no-decaf"))
        ], [], [.. files.Select(x => L(Md(x), x)), L(Repo("cafe"), "cafe"), L(Repo("roastery"), "roastery")]);
    }

    public static Slot WorkSkill()
    {
        return new Slot("parser:skills", $"{Home}/work-skills",
            [E(Skill("orbit-review"), EdgeKinds.References, File($"{Home}/work-skills/orbit-review/run.ps1"))], [],
            [L(Skill("orbit-review"), "orbit-review"), L(File($"{Home}/work-skills/orbit-review/run.ps1"), "run.ps1")]);
    }

    private static Slot SkillsSlot(IEnumerable<string> names)
    {
        return new Slot("parser:skills", $"{Home}/skills",
            [.. names.Select(n => E(Skill(n), EdgeKinds.References, File($"{Home}/skills/{n}/run.ps1")))], [],
            [.. names.SelectMany(n => new[] { L(Skill(n), n), L(File($"{Home}/skills/{n}/run.ps1"), "run.ps1") })]);
    }

    private static IEnumerable<string> Skills(int count)
    {
        return Enumerable.Range(0, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"s{i:00}"));
    }

    private static Slot ModelSlot(string repo, bool extraColumn)
    {
        static NodeRef T(string name)
        {
            return N(NodeKinds.Table, $"cafe@{name}");
        }

        static object Col(string name, string type, string? key = null)
        {
            return key is null ? new { name, type } : new { name, type, key };
        }

        static string Refs(params (string Column, bool Soft)[] r)
        {
            return JsonSerializer.Serialize(new { refs = r.Select(x => new { column = x.Column, soft = x.Soft }) });
        }

        object Table(string module, params object[] columns)
        {
            return new { module, columns, indexes = Array.Empty<object>(), migration = "Initial" };
        }

        object[] task = extraColumn
            ? [Col("Id", "long", "pk"), Col("Title", "text"), Col("Priority", "int")]
            : [Col("Id", "long", "pk"), Col("Title", "text")];
        return new Slot("parser:ef-model", $"{repo}/src/Migrations/Snapshot.cs",
            [
                E(T("ubt_Comment"), EdgeKinds.References, T("ubt_Task"), Refs(("TaskId", false), ("ParentId", false))),
                E(T("ubt_Comment"), EdgeKinds.References, T("mem_Fact"), Refs(("FactId", true))),
                E(T("mem_Source"), EdgeKinds.References, T("mem_Fact"), Refs(("FactId", false))),
                E(T("ubt_Event"), EdgeKinds.References, T("ubt_Task"), Refs(("TaskId", false))),
                E(T("ubt_Event"), EdgeKinds.References, T("ubt_Event"), Refs(("ParentId", false)))
            ],
            [
                A(T("ubt_Task"), Table("Tasks", task), 10),
                A(T("ubt_Comment"),
                    Table("Tasks", Col("Id", "long", "pk"), Col("TaskId", "long", "fk"), Col("ParentId", "long", "fk"),
                        Col("FactId", "text")), 20),
                A(T("mem_Fact"), Table("Memory", Col("Id", "long", "pk")), 30),
                A(T("mem_Source"), Table("Memory", Col("Id", "long", "pk"), Col("FactId", "long", "fk")), 40),
                A(T("srch_Index"), Table("Search", Col("Id", "long", "pk")), 50),
                // wider than the ten rows a table node shows, with a reference to itself
                A(T("ubt_Event"), Table("Tasks", Col("Id", "long", "pk"), Col("TaskId", "long", "fk"),
                    Col("ParentId", "long", "fk"), Col("Kind", "text"), Col("Actor", "text"),
                    Col("At", "datetime"), Col("Field", "text"), Col("Before", "text"), Col("After", "text"),
                    Col("Note", "text"), Col("Session", "text"), Col("Origin", "text"),
                    Col("Seq", "int")), 60)
            ],
            [
                .. new[] { "ubt_Task", "ubt_Comment", "mem_Fact", "mem_Source", "srch_Index", "ubt_Event" }.Select(n =>
                    L(T(n), n))
            ]);
    }

    public static IEnumerable<Slot> First(string repo, DateTimeOffset now)
    {
        yield return HooksSlot(500);
        yield return SkillsSlot(Skills(14));
        yield return new Slot("parser:agents", $"{Home}/agents",
        [
            E(N(NodeKinds.Agent, "barista"), EdgeKinds.References, Skill("s00")),
            E(N(NodeKinds.Agent, "roaster"), EdgeKinds.References, Skill("s01"))
        ], []);
        foreach (var slot in LandscapeSlots())
            yield return slot;
        yield return new Slot("parser:rules", $"{Home}/rules/registry.js",
        [
            E(Script("kettle.js"), EdgeKinds.Implements, Rule("clean-cups")),
            E(Script("git-guard.js"), EdgeKinds.Implements, Rule("clean-cups")),
            E(Script("steam.ps1"), EdgeKinds.Implements, Rule("no-decaf"))
        ], []);

        static NodeRef Container(string key)
        {
            return N(NodeKinds.Container, key);
        }

        static NodeRef Component(string ns, string name)
        {
            return N(NodeKinds.Component, $"{ns}.{name}");
        }

        const string Tasks = "AgentsHub.Modules.Tasks",
            Memory = "AgentsHub.Modules.Memory",
            Graph = "AgentsHub.Modules.Graph",
            Indexing = "AgentsHub.Core.Indexing";

        object Comp(string ns, params object[] methods)
        {
            return new
            {
                kind = "class", @namespace = ns, project = "hub", registered = true, methods,
                methodsTotal = methods.Length + 3
            };
        }

        object Method(string name, int line, string rpc)
        {
            return new { name, line, rpcs = new[] { rpc }, tables = new[] { "table:cafe@ubt_Task" } };
        }

        yield return new Slot("parser:c4", $"{repo}/src/Hub/Hub.csproj",
            [
                E(N(NodeKinds.System, "agents-hub"), EdgeKinds.References, N(NodeKinds.System, "github")),
                E(Container("cli"), EdgeKinds.References, Container("hub")),
                E(Container("hub"), EdgeKinds.References, Container("db")),
                E(Component(Memory, "FactService"), EdgeKinds.References, Component(Tasks, "TaskService")),
                E(Component(Tasks, "TaskService"), EdgeKinds.References, Component(Graph, "GraphService")),
                E(Component(Tasks, "TaskService"), EdgeKinds.References, Component(Tasks, "TaskStore")),
                E(Component(Indexing, "Indexer"), EdgeKinds.References, Component(Graph, "GraphService")),
                E(File($"{repo}/src/Hub/Tasks/TaskService.cs"), EdgeKinds.Implements, Component(Tasks, "TaskService")),
                E(File($"{repo}/src/Hub/Tasks/TaskStore.cs"), EdgeKinds.Implements, Component(Tasks, "TaskStore"))
            ],
            [
                A(Container("cli"), new { role = "client" }), A(Container("hub"), new { role = "process" }),
                A(Container("db"), new { role = "store" }),
                A(Component(Tasks, "TaskService"),
                    Comp(Tasks, Method("Add", 10, "rpc:Tasks/Add"), Method("Get", 20, "rpc:Tasks/Get"))),
                A(Component(Tasks, "TaskStore"), Comp(Tasks)), A(Component(Memory, "FactService"), Comp(Memory)),
                A(Component(Graph, "GraphService"), Comp(Graph)), A(Component(Indexing, "Indexer"), Comp(Indexing))
            ],
            [
                L(N(NodeKinds.System, "agents-hub"), "Agents Hub"), L(N(NodeKinds.System, "github"), "GitHub"),
                L(Container("cli"), "aghub"), L(Container("hub"), "hub"), L(Container("db"), "hub.db"),
                L(Component(Tasks, "TaskService"), "TaskService"), L(Component(Tasks, "TaskStore"), "TaskStore"),
                L(Component(Memory, "FactService"), "FactService"),
                L(Component(Graph, "GraphService"), "GraphService"), L(Component(Indexing, "Indexer"), "Indexer")
            ]);
        yield return new Slot("parser:cli-verbs", $"{repo}/src/Cli/Verbs.cs",
        [
            E(N(NodeKinds.CliVerb, "task add"), EdgeKinds.References, N(NodeKinds.Rpc, "Tasks/Add")),
            E(N(NodeKinds.CliVerb, "task show"), EdgeKinds.References, N(NodeKinds.Rpc, "Tasks/Get"))
        ], []);
        // the commits of the last 30 days: TaskService's file is busy, TaskStore's never committed (no row); the rows sit on files and the Project view merges them onto the components they declare
        var days = Enumerable.Range(1, 23)
            .Select(i => now.UtcDateTime.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray();
        yield return new Slot(CommitCounts.Origin, CommitCounts.SourcePath(repo), [],
        [
            A(File($"{repo}/src/Hub/Tasks/TaskService.cs"),
                new
                {
                    lastCommitAt = now.UtcDateTime.AddDays(-1)
                        .ToString("yyyy-MM-ddT09:00:00Z", CultureInfo.InvariantCulture),
                    commitDays = days
                })
        ]);

        string[] actors = ["cli", "hub", "store", "db"];
        var steps = Enumerable.Range(0, 30).Select(i => new
        {
            n = i + 1,
            from = actors[i % actors.Length],
            to = actors[(i + 1) % actors.Length],
            label = i % 2 == 0 ? $"Tasks.Add{i}" : $"writes row {i}",
            kind = "call",
            file = i == 2 ? null : $"src/Step{i}.cs",
            line = i == 2 ? (int?)null : 10 + i,
            section = $"s{i / 10 + 1}",
            state = i == 2 ? "not-derived" : "derived"
        }).ToArray();
        yield return new Slot("parser:scenarios", $"{repo}/planned/scenarios.json", [],
        [
            A(N(NodeKinds.Scenario, "push"),
                new
                {
                    name = "push",
                    actors = actors.Select(a => new { id = a, label = a.ToUpperInvariant(), planned = a == "db" }),
                    steps
                }),
            A(N(NodeKinds.Scenario, "refresh"),
                new { name = "refresh", actors = Array.Empty<object>(), steps = steps.Take(2) })
        ], [L(N(NodeKinds.Scenario, "push"), "push"), L(N(NodeKinds.Scenario, "refresh"), "refresh")]);

        var service = N(NodeKinds.Service, "AgentsHub");
        yield return new Slot("parser:deploy-probe", "probe:seed-pc",
            [
                E(service, EdgeKinds.References, N(NodeKinds.Account, "NT SERVICE\\AgentsHub")),
                E(service, EdgeKinds.References, N(NodeKinds.Directory, "C:/ProgramData/AgentsHub"),
                    """{"access":"M","quiet":true}"""),
                E(service, EdgeKinds.References, N(NodeKinds.Directory, "C:/ProgramData/AgentsHub/logs"),
                    """{"access":"R"}"""),
                E(service, EdgeKinds.References, N(NodeKinds.Endpoint, "pipe:agentshub"))
            ],
            [
                A(service, new { state = "both", declared = "auto", observed = "auto" }),
                A(N(NodeKinds.Account, "NT SERVICE\\AgentsHub"), new { state = "observed", observed = "present" }),
                A(N(NodeKinds.Directory, "C:/ProgramData/AgentsHub"),
                    new { state = "declared", declared = "present", access = new { hub = "M", owner = "F" } }),
                A(N(NodeKinds.Directory, "C:/ProgramData/AgentsHub/logs"),
                    new
                    {
                        state = "mismatch", declared = "M", observed = "R", access = new { hub = "R", owner = "F" }
                    }),
                A(N(NodeKinds.Endpoint, "pipe:agentshub"), new { state = "both" }),
                A(N(NodeKinds.Service, "AgentsHubIndexer"),
                    new { state = "mismatch", fact = "Start type", declared = "automatic", observed = "manual" })
            ]);

        yield return ModelSlot(repo, false);

        NodeRef P(string name, bool test = false)
        {
            return N(test ? NodeKinds.TestProject : NodeKinds.SolutionProject, $"{repo}/src/{name}/{name}.csproj");
        }

        static NodeRef Pkg(string name)
        {
            return N(NodeKinds.Package, name);
        }

        (string Name, bool Test, string[] Projects, string[] Packages)[] projects =
        [
            ("App", false, ["A"], ["Json"]), ("A", false, ["B"], ["Grpc"]), ("B", false, ["C"], ["Grpc"]),
            ("C", false, ["A"], []), ("Lib", false, [], []),
            ("Tests", true, ["App"], ["xunit"])
        ];
        foreach (var p in projects)
            yield return new Slot("parser:csproj", $"{repo}/src/{p.Name}/{p.Name}.csproj",
                [
                    .. p.Projects.Select(x => E(P(p.Name, p.Test), EdgeKinds.References, P(x))),
                    .. p.Packages.Select(x => E(P(p.Name, p.Test), EdgeKinds.References, Pkg(x)))
                ],
                [A(P(p.Name, p.Test), new { test = p.Test })],
                [L(P(p.Name, p.Test), p.Name)]);
        yield return new Slot("parser:csproj", $"{repo}/Directory.Packages.props", [],
        [
            A(Pkg("Grpc"), new { version = "1.2.0", overrides = new[] { new { project = "B", version = "1.3.0" } } }),
            A(Pkg("Json"), new { version = "1.0.0", overrides = Array.Empty<object>() }),
            A(Pkg("xunit"), new { version = "2.9.0", overrides = Array.Empty<object>() })
        ]);

        NodeRef D(string n)
        {
            return N(NodeKinds.Decision, $"{repo}@{n}");
        }

        string[] titles =
        [
            "edges carry their origin", "a missing target is drawn dashed", "zoom is three named levels",
            "one layout engine for every canvas", "a stack says how many it holds"
        ];

        string Title(string n)
        {
            return titles[int.Parse(n[1..], CultureInfo.InvariantCulture) % titles.Length];
        }

        object Dec(string n, string state, string area, string? successor = null)
        {
            return successor is null
                ? new { summary = Title(n), state, area }
                : new { summary = Title(n), state, area, successor };
        }

        yield return new Slot("parser:decision-citations", $"{repo}/docs/spec.md",
            [
                E(File($"{repo}/src/Graph.cs"), EdgeKinds.Cites, D("D1")),
                E(File($"{repo}/docs/notes.md"), EdgeKinds.Cites, D("D2")),
                E(File($"{repo}/src/Graph.cs"), EdgeKinds.Cites, D("D5")),
                E(File($"{repo}/tests/GraphTests.cs"), EdgeKinds.Cites, D("D6")),
                E(File($"{repo}/docs/spec.md"), EdgeKinds.Implements, D("D1"))
            ],
            [
                A(D("D1"), Dec("D1", "in-code", "Graph")), A(D("D2"), Dec("D2", "superseded", "Graph", "D5")),
                .. new[] { "D10", "D11", "D12", "D13", "D14" }.Select(n => A(D(n), Dec(n, "in-code", "Graph"))),
                A(D("D5"), Dec("D5", "in-code", "Atlas")), A(D("D6"), Dec("D6", "amended", "Atlas"))
            ],
            [.. new[] { "D1", "D2", "D10", "D11", "D12", "D13", "D14", "D5", "D6" }.Select(n => L(D(n), n))]);
    }

    public static IEnumerable<Slot> Second(string repo)
    {
        yield return HooksSlot(700);
        yield return SkillsSlot([.. Skills(13), "fresh"]);
        yield return ModelSlot(repo, true);
    }
}