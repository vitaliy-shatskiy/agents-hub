using System.Text.Json;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>Dynamic scenarios over the Cafe fixtures: <c>cafe place</c> through the rpc to the store and tables.</summary>
public sealed partial class ScenarioTests : IClassFixture<ScenarioCafeRead>
{
    private const string Place =
        """{ "scenarios": [{ "id": "place", "name": "Place an order", "entries": ["verb:place"] }] }""";

    private const string Kitchen = """
                                   namespace Cafe.Kitchen;

                                   static class Program
                                   {
                                       static void Main(string[] args)
                                       {
                                           var builder = WebApplication.CreateBuilder(args);
                                           builder.WebHost.ConfigureKestrel(k => k.ListenNamedPipe("cafe-kitchen"));
                                           var app = builder.Build();
                                           app.MapGrpcService<MenuService>();
                                           app.Run();
                                       }
                                   }

                                   public sealed class MenuService : Menu.MenuBase
                                   {
                                       public override Task<ListReply> List(ListRequest request, ServerCallContext context) => Task.FromResult(new ListReply());

                                       public override Task<FindReply> Find(FindRequest request, ServerCallContext context) => Task.FromResult(new FindReply());
                                   }

                                   """;

    private const string Extra = """
                                 namespace Cafe.Core;

                                 public sealed class Writer(CafeDbContext db)
                                 {
                                     public async Task WriteAsync(Func<CafeDbContext, Task> work) => await work(db);
                                 }

                                 public sealed class ReceiptReplayer
                                 {
                                     public void Replay()
                                     {
                                         var text = File.ReadAllText("receipts.jsonl");
                                     }
                                 }

                                 public sealed class Counter(SqlOrderStore store, Writer writer, ReceiptReplayer replayer)
                                 {
                                     public int Run() => store.Count();

                                     public Task Save() =>
                                         writer.WriteAsync(async d => d.Orders.Add(new Order()));

                                     public void Again() => replayer.Replay();
                                 }

                                 """;

    private const string Replay = """
                                  namespace Cafe.Core;

                                  public sealed class Replayer
                                  {
                                      readonly Dictionary<string, Func<string, Task>> _handlers;

                                      public Replayer(OrdersService orders)
                                      {
                                          _handlers = new(StringComparer.Ordinal)
                                          {
                                              ["Place"] = x => orders.Place(x),
                                              ["Find"] = x => orders.Find(x),
                                          };
                                      }

                                      public async Task Replay(string rpc)
                                      {
                                          if (_handlers.TryGetValue(rpc, out var handler))
                                              await handler(rpc);
                                      }
                                  }

                                  """;

    private const string Overloads = """
                                     namespace Cafe.Core;

                                     public sealed class Ledger(Barista barista)
                                     {
                                         public void Sum(string drink) => barista.Brew(drink);

                                         public int Total(CafeDbContext db) => Sum(db, 1);

                                         public void Named() => Sum("flat white");

                                         static int Sum(CafeDbContext db, int id) => db.Orders.Count();
                                     }

                                     """;

    private static readonly string Repo =
        TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "project", "repo"))!;

    private static readonly string File = Repo + "/planned/scenarios.json";

    /// <summary>The default options, read once: a read costs about 0.3 s.</summary>
    internal static readonly ProjectSetup Cafe = Read(Options(Repo, File));

    /// <summary>The tracked scenarios fixture against this repository's code, derived once.</summary>
    private static readonly Lazy<ParseResult> Real = new(() =>
    {
        using var
            casing = PathKeys.CacheDiskCasing(); // as the Indexer parses: each directory's disk casing listed once
        var root = RealRepository.Root;
        // non-null: NormalizePath returns null only for a null path
        var file = TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "real-repository",
            "scenarios.json"))!;
        return DeriveWith(
            new ProjectOptions([root], ["tests"], "LogEntity", HookRunType: "HookRun", ScenariosFile: file),
            System.IO.File.ReadAllText(file));
    });

    private static ProjectOptions Options(string repo, string file, string? hookRun = null, string? otherRepo = null)
    {
        return new ProjectOptions(
            otherRepo is null ? [repo] : [otherRepo, repo], ["tests"], "LogEntity", HookRunType: hookRun,
            ScenariosFile: file,
            Stores: [new DeclaredStore("receipts", "receipt spool", "JSONL files", ["ReceiptSpool"])],
            Access: [new DeclaredAccess("SqlOrderStore", "write")]);
    }

    private static ProjectSetup Read(ProjectOptions options)
    {
        var setup = new ProjectSetup(options);
        _ = setup.Refresh();
        return setup;
    }

    private static ParseResult Derive(string scenarios, string? hookRun = null, string? otherRepo = null)
    {
        return hookRun is null && otherRepo is null
            ? DeriveOn(Cafe, scenarios)
            : DeriveWith(Options(Repo, File, hookRun, otherRepo), scenarios);
    }

    private static ParseResult DeriveWith(ProjectOptions options, string scenarios)
    {
        return DeriveOn(Read(options), scenarios);
    }

    private static ParseResult DeriveOn(ProjectSetup setup, string scenarios)
    {
        var p = new ScenariosParser(setup);
        var file = setup.Options.ScenariosFile!;
        Assert.True(p.Accepts(file));
        Assert.False(p.Accepts(file + ".other"));
        return p.Parse(new ParseInput(file, scenarios, 1));
    }

    /// <summary>
    ///     A copy of the Cafe repository with <paramref name="edit" /> applied; <paramref name="run" /> gets its
    ///     normalised path.
    /// </summary>
    private static void InCafeCopy(Action<string> edit, Action<string> run)
    {
        var root = Directory.CreateTempSubdirectory("aghub-scn-copy-").FullName;
        try
        {
            foreach (var f in Directory.EnumerateFiles(Repo, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(root, Path.GetRelativePath(Repo, f));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                System.IO.File.Copy(f, to);
            }

            edit(root);
            run(TextRefScan.NormalizePath(root)!);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    private static JsonElement Attr(ParseResult r, string id)
    {
        return JsonElement.Parse(Assert.Single(r.Attrs!,
                a => string.Equals(a.Node.Kind, NodeKinds.Scenario, StringComparison.Ordinal) &&
                     a.Node.Key.EndsWith("@scenario:" + id, StringComparison.Ordinal))
            .Json);
    }

    private static List<JsonElement> Steps(ParseResult r, string id)
    {
        return [.. Attr(r, id).GetProperty("steps").EnumerateArray()];
    }

    private static string Line(JsonElement s)
    {
        return
            $"{s.GetProperty("from").GetString()} > {s.GetProperty("to").GetString()}: {s.GetProperty("label").GetString()}";
    }

    private static string? Str(JsonElement s, string p)
    {
        return s.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static string Src(JsonElement s)
    {
        return
            $"{Str(s, "file")}:{(s.GetProperty("line").ValueKind == JsonValueKind.Number ? s.GetProperty("line").GetInt32() : 0)}";
    }

    // a write: verb -> rpc -> gRPC handler -> service -> single writer -> tables -> change log
    [Fact]
    public void Scenario_Write_StepsInSourceOrder()
    {
        var r = Derive(Place);
        var a = Attr(r, "place");
        Assert.Equal("Place an order", a.GetProperty("name").GetString());
        var s = Steps(r, "place");
        Assert.Equal(
            [
                "actor > cli: cafe place", "cli > pipe: rpc Place", "pipe > OrdersService: Place",
                "OrdersService > SqlOrderStore: AddAsync",
                "SqlOrderStore > db: one transaction: ord_Order",
                "SqlOrderStore > log: change-log rows, same transaction", "OrdersService > Barista: Brew"
            ],
            s.Select(Line), StringComparer.Ordinal);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], s.Select(x => x.GetProperty("n").GetInt32()));
        Assert.All(s, x => Assert.Equal("derived", Str(x, "state")));
        Assert.All(s, x => Assert.Equal("cafe place", Str(x, "section")));
        Assert.Equal("gRPC over the named pipe", Str(s[1], "note"));
        Assert.Equal(["ord_Order"], s[4].GetProperty("tables").EnumerateArray().Select(t => t.GetString()), StringComparer.Ordinal);
        Assert.Equal(["ord_Order"], s[5].GetProperty("tables").EnumerateArray().Select(t => t.GetString()), StringComparer.Ordinal);
        Assert.Equal(["actor", "cli", "pipe", "OrdersService", "Barista", "SqlOrderStore", "db", "log"],
            a.GetProperty("actors").EnumerateArray().Select(x => x.GetProperty("id").GetString()), StringComparer.Ordinal);
        Assert.Equal("cafe CLI", a.GetProperty("actors")[1].GetProperty("label").GetString());
        Assert.Equal(NodeKinds.Scenario, Assert.Single(r.Nodes, n => string.Equals(n.Ref.Kind, NodeKinds.Scenario, StringComparison.Ordinal)).Ref.Kind);
    }

    [Fact]
    public void Scenario_Steps_CarryFileAndLine()
    {
        var s = Steps(Derive(Place), "place");
        Assert.Equal(
            [
                "src/Cafe.Cli/Verbs/OrderVerbs.cs:8", "src/Cafe.Cli/Verbs/OrderVerbs.cs:11",
                "src/Cafe.Core/OrdersService.cs:5",
                "src/Cafe.Core/OrdersService.cs:7", "src/Cafe.Core/OrderStore.cs:9", "src/Cafe.Core/OrderStore.cs:9",
                "src/Cafe.Core/OrdersService.cs:8"
            ],
            s.Select(Src), StringComparer.Ordinal);
    }

    [Fact]
    public void Scenario_NamesEveryStepNode()
    {
        var r = Derive(Place);
        var named = r.Edges.Where(e => string.Equals(e.Kind, EdgeKinds.Names, StringComparison.Ordinal)).Select(e =>
                $"{e.From.Kind}>{e.To.Kind}:{e.To.Key.Replace(Repo, "R", StringComparison.Ordinal)}")
            .Order(StringComparer.Ordinal);
        Assert.Equal(
            [
                "scenario>cli-verb:R@cafe OrderVerbs.Place", "scenario>component:R@component:Cafe.Core.Barista",
                "scenario>component:R@component:Cafe.Core.OrdersService",
                "scenario>component:R@component:Cafe.Core.SqlOrderStore",
                "scenario>rpc:R@cafe.Orders.Place", "scenario>table:R@ord_Order"
            ],
            named, StringComparer.Ordinal);
        // every node a step names is one the other parsers emit under the same key: the verb, the rpc, the table, the components
        var setup = Cafe;
        IGraphParser[] others =
            [new CliVerbsParser(setup), new ProtoParser(setup), new EfModelParser(setup), new C4Parser(setup)];
        var emitted = new HashSet<NodeRef>();
        foreach (var f in Directory.EnumerateFiles(Repo, "*", SearchOption.AllDirectories)
                     .Select(f => TextRefScan.NormalizePath(f)!))
            foreach (var p in others.Where(p => p.Accepts(f)))
                emitted.UnionWith(p.Parse(new ParseInput(f, System.IO.File.ReadAllText(f), 1, RepoPath: Repo)).Nodes
                    .Select(n => n.Ref));
        var names = r.Edges.Where(e => string.Equals(e.Kind, EdgeKinds.Names, StringComparison.Ordinal)).ToList();
        Assert.Equal(6, names.Count);
        Assert.All(names, e => Assert.Contains(e.To, emitted));
    }

    // "not derived": an rpc without a handler, an entry the code does not hold, a member nothing calls
    [Fact]
    public void Scenario_MissingEntry_NotDerivedStep()
    {
        var r = Derive(
            """{ "scenarios": [{ "id": "backup", "name": "Backup", "entries": ["verb:backup", "method:Nobody.Calls", "weird"] }] }""");
        var s = Steps(r, "backup");
        Assert.Equal(
            [
                ("missing", "not derived: no CLI verb \"backup\" in the code"),
                ("missing", "not derived: no member Nobody.Calls in the code"),
                ("missing", "not derived: unknown entry point weird")
            ],
            s.Select(x => (Str(x, "kind"), Str(x, "label"))));
        Assert.All(s, x => Assert.Equal("not-derived", Str(x, "state")));
        Assert.All(s, x => Assert.Null(Str(x, "file")));
        Assert.DoesNotContain(r.Edges, e => string.Equals(e.Kind, EdgeKinds.Names, StringComparison.Ordinal));
    }

    // several entry points: the walk can end at the first rpc; a member entry says who calls it and when
    [Fact]
    public void Scenario_UntilRpc_EndsAtTheFirstRpc_MemberEntrySaysItsCaller()
    {
        // the caller is found by the static form Class.Member( only; OrdersService calls Brew on an instance: "nothing calls"
        var r = Derive(
            """{ "scenarios": [{ "id": "find", "name": "Find", "entries": [{ "at": "verb:find-order", "until": "rpc" }, "method:Barista.Brew"] }] }""");
        var s = Steps(r, "find");
        Assert.Equal(["actor > cli: cafe find-order", "cli > SqlOrderStore: FindAsync"], s.Take(2).Select(Line), StringComparer.Ordinal);
        var rpc = s.FindIndex(x => string.Equals(Line(x), "cli > pipe: rpc Find", StringComparison.Ordinal));
        Assert.True(rpc > 1);
        Assert.Equal("cafe find-order", Str(s[rpc], "section"));
        // until rpc: nothing of the Find handler after the rpc step
        Assert.DoesNotContain(s, x => string.Equals(Str(x, "to"), "OrdersService", StringComparison.Ordinal));
        Assert.Equal("Barista > Barista: not derived: nothing in the code calls Barista.Brew", Line(s[rpc + 1]));
        Assert.Equal("Barista.Brew", Str(s[rpc + 1], "section"));
    }

    // repeated calls: a method already walked is named again and points at its first step
    [Fact]
    public void Scenario_RepeatedCall_ContinuesAsFromItsFirstStep()
    {
        var s = Steps(
            Derive(
                """{ "scenarios": [{ "id": "twice", "name": "Twice", "entries": ["verb:place", "verb:place"] }] }"""),
            "twice");
        var brew = s.Where(x => string.Equals(Str(x, "label"), "Brew", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, brew.Count);
        Assert.Null(Str(brew[0], "note"));
        Assert.Equal($"continues as from step {brew[0].GetProperty("n").GetInt32()}", Str(brew[1], "note"));
    }

    // an rpc without a handler in the gRPC class (the Menu service's List; only OrdersService is mapped)
    [Fact]
    public void Scenario_RpcWithoutHandler_NotDerivedStep()
    {
        var s = Steps(
            Derive("""{ "scenarios": [{ "id": "menu", "name": "Menu", "entries": ["hook:session-start"] }] }""",
                "HookRun"), "menu");
        Assert.Equal(
        [
            "actor > cli: cafe hook session-start", "cli > pipe: rpc List",
            "pipe > pipe: not derived: no handler for rpc List in OrdersService"
        ], s.Select(Line), StringComparer.Ordinal);
        Assert.Equal("src/Cafe.Cli/Hooks/HookCommand.cs:5", Src(s[0]));
        Assert.Equal(["derived", "derived", "not-derived"], s.Select(x => Str(x, "state")), StringComparer.Ordinal);
    }

    /// <summary>
    ///     With two gRPC listeners an rpc step goes to the class that overrides that rpc; an rpc both serve is said, not
    ///     guessed.
    /// </summary>
    [Fact]
    public void Scenario_OfTwoListeners_AnRpcStepGoesToTheClassThatOverridesIt_AnRpcBothServeToNone()
    {
        InCafeCopy(
            r =>
            {
                var slnx = Path.Combine(r, "Cafe.slnx");
                System.IO.File.WriteAllText(slnx, System.IO.File.ReadAllText(slnx).Replace(
                    "<Project Path=\"src/Cafe.Menu/Cafe.Menu.csproj\" />",
                    "<Project Path=\"src/Cafe.Menu/Cafe.Menu.csproj\" />\n    <Project Path=\"src/Cafe.Kitchen/Cafe.Kitchen.csproj\" />",
                    StringComparison.Ordinal));
                Directory.CreateDirectory(Path.Combine(r, "src", "Cafe.Kitchen"));
                System.IO.File.WriteAllText(Path.Combine(r, "src", "Cafe.Kitchen", "Cafe.Kitchen.csproj"),
                    "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n  </PropertyGroup>\n</Project>\n");
                System.IO.File.WriteAllText(Path.Combine(r, "src", "Cafe.Kitchen", "Program.cs"), Kitchen);
            },
            repo =>
            {
                var r = DeriveWith(Options(repo, repo + "/planned/scenarios.json", "HookRun"),
                    """{ "scenarios": [{ "id": "two", "name": "Two", "entries": ["hook:session-start", "verb:place", "verb:find-order"] }] }""");
                var s = Steps(r, "two").Select(Line).ToList();
                Assert.Equal("pipe > MenuService: List", s[s.IndexOf("cli > pipe: rpc List") + 1]);
                Assert.Equal("pipe > OrdersService: Place", s[s.IndexOf("cli > pipe: rpc Place") + 1]);
                Assert.Equal(
                    "pipe > pipe: not derived: rpc Find is served by OrdersService and MenuService: the call does not say which",
                    s[s.IndexOf("cli > pipe: rpc Find") + 1]);
                Assert.DoesNotContain(s, x => x.Contains("no handler", StringComparison.Ordinal));
                // both gRPC classes are lifelines, right after the pipe; both are components the scenario names
                var actors = Attr(r, "two").GetProperty("actors").EnumerateArray()
                    .Select(a => a.GetProperty("id").GetString()).ToList();
                Assert.Equal(["pipe", "OrdersService", "MenuService"], actors.Skip(actors.IndexOf("pipe")).Take(3), StringComparer.Ordinal);
                Assert.Contains(r.Edges,
                    e => string.Equals(e.Kind, EdgeKinds.Names, StringComparison.Ordinal) &&
                         e.To.Key.EndsWith("@component:Cafe.Kitchen.MenuService", StringComparison.Ordinal));
            });
    }

    /// <summary>A step carries <c>node</c> only when it names exactly one; each is a target of a <c>names</c> edge.</summary>
    [Fact]
    public void Scenario_Steps_CarryTheNodeTheyName()
    {
        var r = Derive(
            """{ "scenarios": [{ "id": "both", "name": "Both", "entries": ["verb:place", "verb:find-order"] }] }""");
        var s = Steps(r, "both");
        var named = r.Edges.Where(e => string.Equals(e.Kind, EdgeKinds.Names, StringComparison.Ordinal)).Select(e => $"{e.To.Kind}:{e.To.Key}")
            .ToHashSet(StringComparer.Ordinal);

        string? Node(string line)
        {
            return Str(s.First(x => string.Equals(Line(x), line, StringComparison.Ordinal)), "node");
        }

        Assert.Equal($"rpc:{Repo}@cafe.Orders.Place", Node("cli > pipe: rpc Place"));
        Assert.StartsWith($"cli-verb:{Repo}@cafe ", Node("actor > cli: cafe place"));
        Assert.Null(Node("cli > pipe: rpc Find")); // Orders.Find or Menu.Find: the call cannot say
        var stores = s.Where(x =>
            string.Equals(Str(x, "kind"), "store", StringComparison.Ordinal) && x.TryGetProperty("tables", out var t) && t.GetArrayLength() == 1 &&
            string.Equals(Str(x, "to"), "db", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(stores);
        Assert.All(stores, x => Assert.Equal($"table:{Repo}@{x.GetProperty("tables")[0].GetString()}", Str(x, "node")));
        var nodes = s.Select(x => Str(x, "node")).OfType<string>().ToList();
        Assert.True(nodes.Count >= 3);
        Assert.All(nodes, n => Assert.Contains(n, named));
    }
}
