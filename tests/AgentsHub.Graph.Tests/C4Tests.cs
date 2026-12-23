using System.Text.Json;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>C4: the C# readers, components, containers and planned nodes over the Cafe fixtures.</summary>
/// <param name="cafe">the Cafe fixture read through <c>c4</c> once per class: tests only read it.</param>
public sealed class C4Tests(C4CafeRead cafe) : IClassFixture<C4CafeRead>
{
    private const string Store = "component:R@component:Cafe.Core.SqlOrderStore";

    // ------------------------------------------------------------------------------------------------ planned

    private const string Planned = """
                                   {
                                     "subgroups": [
                                       { "id": "modules", "nodes": [
                                         { "id": "hub:core", "label": "Core", "builtBy": "Cafe.Core" },
                                         { "id": "hub:menu", "label": "Menu files", "builtBy": "src/Cafe.Menu/**" },
                                         { "id": "hub:stats", "label": "Stats", "builtBy": "Cafe.Stats" },
                                         { "id": "hub:web", "label": "Web site", "c4": "container", "builtBy": ["src/web/**"] },
                                         { "id": "hub:backup", "label": "Backup", "c4": "store" },
                                         { "id": "hub:gh", "label": "GitHub Issues", "c4": "external" }
                                       ] }
                                     ],
                                     "edges": [
                                       { "from": "hub:proj:Cafe.Core", "to": "hub:web", "label": "serves" },
                                       { "from": "hub:stats", "to": "hub:gh", "label": "syncs" },
                                       { "from": "hub:core", "to": "hub:backup", "label": "backs up" },
                                       { "from": "hub:nowhere", "to": "hub:gh", "label": "dropped" }
                                     ]
                                   }
                                   """;

    internal const string PlannedInTools = "/tools/landscape/planned/agents-hub.json";
    internal const string PlannedInDocs = "/docs/agents-hub.json";

    private const string Service = """
                                   namespace Demo.Core;

                                   /// <summary>Calls <c>ghost.Run(</c> only in this comment.</summary>
                                   public sealed partial class Worker(IClock clock, Store store) : IWorker, IDisposable
                                   {
                                       const string Sql = "SELECT 1; -- { not a brace";
                                       readonly Queue<Func<Task>> _queue = new();

                                       public Worker(Store store) : this(null, store)
                                       {
                                       }

                                       public async Task<(int Count, string Name)> RunAsync(int limit, CancellationToken ct)
                                       {
                                           if (limit > 0)
                                               return await Helper(limit);
                                           var x = Compute(limit);
                                           return (x, "n");
                                       }

                                       public Task<int> CountAsync() => store.CountAsync(1,
                                           2);

                                       static int Compute(int n) => n + 1;
                                   }

                                   public interface IWorker { Task<int> CountAsync(); }
                                   enum Mode { A, B }

                                   """;

    private static readonly string Repo =
        TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "project", "repo"))!;

    private static readonly ProjectSetup Setup = Read(new ProjectSetup(OptionsFor(Repo)));

    private static readonly string Src = Service.ReplaceLineEndings("\n");

    private static ProjectOptions OptionsFor(string repo, string? planned = null)
    {
        return new ProjectOptions(
            [repo], ["tests"], DecisionLetter: "Q", SpecFile: "docs/spec.md", DecisionHeading: "Decisions",
            PlannedFile: planned,
            Stores: [new DeclaredStore("receipts", "receipt spool", "JSONL files", ["ReceiptSpool"])]);
    }

    private static ProjectSetup Read(ProjectSetup s)
    {
        _ = s.Refresh();
        return s;
    }

    private static string Show(NodeRef r, string? repo = null)
    {
        return $"{r.Kind}:{r.Key.Replace(repo ?? Repo, "R", StringComparison.Ordinal)}";
    }

    /// <summary>Every listed project and code file of the repository through <c>c4</c>.</summary>
    internal static List<ParseResult> All(ProjectSetup? s = null, string? repo = null)
    {
        var r = repo ?? Repo;
        var p = new C4Parser(s ?? Setup);
        return
        [
            .. Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories).Select(f => TextRefScan.NormalizePath(f)!)
                .Where(p.Accepts).Order(StringComparer.Ordinal)
                .Select(f => p.Parse(new ParseInput(f, File.ReadAllText(f), 1, RepoPath: r)))
        ];
    }

    private static Dictionary<string, string> Attrs(IEnumerable<ParseResult> rs, string? repo = null)
    {
        var o = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in rs.SelectMany(r => r.Attrs ?? []))
            o[Show(a.Node, repo)] = AttrJson.Canonical(a.Json).Replace(repo ?? Repo, "R", StringComparison.Ordinal);
        return o;
    }

    private static string[] Edges(IEnumerable<ParseResult> rs, string kind)
    {
        return
        [
            .. rs.SelectMany(r => r.Edges)
                .Where(e => e.Kind == kind && e.From.Kind is NodeKinds.Component or NodeKinds.Container)
                .Select(e => $"{Show(e.From)} -{e.Kind}-> {Show(e.To)}").Distinct().Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public void Components_EqualRegistrations()
    {
        var a = Attrs(cafe.All);
        var components = a.Where(x => x.Key.StartsWith("component:", StringComparison.Ordinal))
            .ToDictionary(x => x.Key, x => x.Value);
        Assert.Equal(
            [
                "component:R@component:Cafe.Core.Barista ['singleton']",
                "component:R@component:Cafe.Core.IOrderStore ['singleton, implemented by SqlOrderStore']",
                "component:R@component:Cafe.Core.OrdersService ['gRPC service']",
                Store + " ['singleton as IOrderStore']"
            ],
            components.Select(x =>
                    $"{x.Key} [{string.Join(", ", JsonElement.Parse(x.Value).GetProperty("registered").EnumerateArray().Select(r => $"'{r.GetString()}'"))}]")
                .Order(StringComparer.Ordinal));
        Assert.All(components.Values, v => Assert.Contains("\"project\":\"Cafe.Core\"", v, StringComparison.Ordinal));
        // each written by one file only: the one declaring it (no second row from a file that merely uses it)
        Assert.All(
            cafe.All.SelectMany(r => r.Attrs ?? []).Where(x => x.Node.Kind == NodeKinds.Component).GroupBy(x => x.Node),
            g => Assert.Single(g));
    }

    [Fact]
    public void Component_DependsOn_ConstructorParameter()
    {
        var all = cafe.All;
        Assert.Equal(
            [
                "component:R@component:Cafe.Core.OrdersService -references-> component:R@component:Cafe.Core.Barista",
                "component:R@component:Cafe.Core.OrdersService -references-> component:R@component:Cafe.Core.IOrderStore"
            ],
            Edges(all, EdgeKinds.References).Where(e => e.StartsWith("component:", StringComparison.Ordinal)));
        Assert.Equal([Store + " -implements-> component:R@component:Cafe.Core.IOrderStore"],
            Edges(all, EdgeKinds.Implements));
        Assert.Contains(all.SelectMany(r => r.Edges),
            e => Show(e.From) == "file:R/src/Cafe.Core/OrderStore.cs" && Show(e.To) == Store && e.Line == 7);
    }

    [Fact]
    public void Component_Methods_WithTheirRpcsAndTables()
    {
        var a = Attrs(cafe.All);
        Assert.Equal(
            "{\"kind\":\"class\",\"methods\":[{\"line\":9,\"name\":\"AddAsync\",\"rpcs\":[\"R@cafe.Orders.Place\"],\"tables\":[\"R@ord_Order\"]},"
            + "{\"line\":16,\"name\":\"FindAsync\",\"rpcs\":[\"R@cafe.Orders.Find\"],\"tables\":[\"R@ord_Order\"]}],\"methodsTotal\":3,"
            + "\"namespace\":\"Cafe.Core\",\"project\":\"Cafe.Core\",\"registered\":[\"singleton as IOrderStore\"]}",
            a[Store]);
        Assert.Contains(
            "\"methods\":[{\"line\":18,\"name\":\"Brew\",\"rpcs\":[\"R@cafe.Orders.Place\"],\"tables\":[]}],\"methodsTotal\":2",
            a["component:R@component:Cafe.Core.Barista"], StringComparison.Ordinal);
        Assert.Contains("\"methods\":[],\"methodsTotal\":0", a["component:R@component:Cafe.Core.IOrderStore"],
            StringComparison.Ordinal); // an interface lists none
    }

    [Fact]
    public void Component_Method_NotReachedByAnRpc_Left_Out()
    {
        var a = Attrs(cafe.All);
        Assert.DoesNotContain("\"Count\"", a[Store], StringComparison.Ordinal); // public, called by no handler
        Assert.DoesNotContain("\"Clean\"", a["component:R@component:Cafe.Core.Barista"], StringComparison.Ordinal);
        Assert.DoesNotContain("\"Steam\"", a["component:R@component:Cafe.Core.Barista"],
            StringComparison.Ordinal); // reached, not public
    }

    [Fact]
    public void Component_Methods_CappedAt100_TotalCounted()
    {
        var root = Directory.CreateTempSubdirectory("aghub-c4-").FullName;
        try
        {
            void Put(string rel, string text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, rel))!);
                File.WriteAllText(Path.Combine(root, rel), text);
            }

            Put("A/A.csproj",
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <Protobuf Include=\"a.proto\" />\n  </ItemGroup>\n</Project>\n");
            Put("A/a.proto",
                "syntax = \"proto3\";\npackage a;\nservice S {\n  rpc Go (R) returns (R);\n}\nmessage R {}\n");
            Put("A/Program.cs",
                "namespace A;\n\nstatic class Program\n{\n    static void Main()\n    {\n        builder.Services.AddSingleton<Big>();\n        app.MapGrpcService<Svc>();\n    }\n}\n");
            Put("A/Svc.cs",
                "namespace A;\n\npublic sealed class Svc(Big big) : S.SBase\n{\n    public override Task<R> Go(R r, ServerCallContext c)\n    {\n"
                + string.Concat(Enumerable.Range(0, 120).Select(i => $"        big.M{i}();\n")) +
                "        return Task.FromResult(r);\n    }\n}\n");
            Put("A/Big.cs",
                "namespace A;\n\npublic sealed class Big\n{\n" + string.Concat(Enumerable.Range(0, 140)
                    .Select(i => $"    public void M{i}()\n    {{\n    }}\n\n")) + "}\n");
            var repo = TextRefScan.NormalizePath(root)!;
            var a = Attrs(All(Read(new ProjectSetup(OptionsFor(repo))), repo), repo);
            using var big = JsonDocument.Parse(a["component:R@component:A.Big"]);
            var methods = big.RootElement.GetProperty("methods").EnumerateArray()
                .Select(m => m.GetProperty("name").GetString()).ToList();
            Assert.Equal(100, methods.Count);
            Assert.Equal([.. Enumerable.Range(0, 100).Select(i => $"M{i}")], methods); // in source order
            Assert.Equal(140, big.RootElement.GetProperty("methodsTotal").GetInt32());
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public void Container_ExeProjectAndStore()
    {
        var all = cafe.All;
        var containers = Attrs(all).Where(x => x.Key.StartsWith("container:", StringComparison.Ordinal))
            .Select(x => $"{x.Key} {x.Value}").Order(StringComparer.Ordinal);
        Assert.Equal(
            [
                "container:R@container:Cafe.Cli {\"folder\":\"src/Cafe.Cli\",\"project\":\"Cafe.Cli\",\"role\":\"process\"}", // OutputType Exe
                "container:R@container:Cafe.Core {\"folder\":\"src/Cafe.Core\",\"project\":\"Cafe.Core\",\"role\":\"process\"}", // the host: it maps a gRPC service
                "container:R@endpoint:pipe:Cafe.Core {\"folder\":\"src/Cafe.Core\",\"project\":\"Cafe.Core\",\"role\":\"endpoint\"}",
                "container:R@store:db:CafeDbContext {\"folder\":\"src/Cafe.Core\",\"project\":\"Cafe.Core\",\"role\":\"store\"}",
                "container:R@store:db:MenuDbContext {\"folder\":\"src/Cafe.Menu\",\"project\":\"Cafe.Menu\",\"role\":\"store\"}",
                "container:R@store:receipts {\"folder\":\"src/Cafe.Core\",\"project\":\"Cafe.Core\",\"role\":\"files\"}" // a declared store, its sub "JSONL files"
            ],
            containers);
        // the host uses its stores and listens on the pipe; a library's context is the host's store
        Assert.Equal(
            [
                "container:R@container:Cafe.Core -references-> container:R@endpoint:pipe:Cafe.Core",
                "container:R@container:Cafe.Core -references-> container:R@store:db:CafeDbContext",
                "container:R@container:Cafe.Core -references-> container:R@store:db:MenuDbContext",
                "container:R@container:Cafe.Core -references-> container:R@store:receipts"
            ],
            Edges(all, EdgeKinds.References).Where(e => e.StartsWith("container:", StringComparison.Ordinal)));
        Assert.Contains(all.SelectMany(r => r.Edges),
            e => Show(e.From) == "solution-project:R/src/Cafe.Cli/Cafe.Cli.csproj" &&
                 Show(e.To) == "container:R@container:Cafe.Cli");
    }

    /// <summary>A read costs about 0.3 s: parse through <c>Setup</c>, never a second read; the caller deletes <c>Root</c>.</summary>
    private static (string Root, string Repo, RepoFacts Facts, ProjectSetup Setup) CafeCopy(Action<string> edit)
    {
        var root = Directory.CreateTempSubdirectory("aghub-c4-copy-").FullName;
        foreach (var f in Directory.EnumerateFiles(Repo, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(root, Path.GetRelativePath(Repo, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to);
        }

        edit(root);
        var repo = TextRefScan.NormalizePath(root)!;
        var setup = Read(new ProjectSetup(OptionsFor(repo)));
        return (root, repo, setup.Catalog.For(repo), setup);
    }

    /// <summary>A member's tables are those of everything it reaches, whichever member of a call cycle is asked first.</summary>
    [Theory]
    [InlineData("CycA", "CycB")]
    [InlineData("CycB", "CycA")]
    public void TablesBelow_OnACallCycle_TheSameWhicheverIsAskedFirst(string first, string second)
    {
        var (root, _, facts, _) = CafeCopy(r => File.WriteAllText(Path.Combine(r, "src", "Cafe.Core", "Cycle.cs"), """
            namespace Cafe.Core;

            public sealed class CycA(CycB b, CycC c)
            {
                public void M1()
                {
                    b.M2();
                    c.M3();
                }
            }

            public sealed class CycB(CycA a)
            {
                public void M2() => a.M1();
            }

            public sealed class CycC(CafeDbContext db)
            {
                public int M3() => db.Orders.Count();
            }

            """));
        try
        {
            var walk = new C4Parser.Walk(facts);

            HashSet<string> Below(string cls)
            {
                return walk.TablesBelow(facts.CSharp.Classes[cls],
                    facts.CSharp.Classes[cls].Methods.Single(m => !m.IsCtor));
            }

            Assert.Equal(["ord_Order"], Below(first));
            Assert.Equal(["ord_Order"], Below(second));
            Assert.Equal(["ord_Order"], Below("CycC"));
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    /// <summary>Two projects that listen are two endpoints, never one merged node; a client connects to the host's.</summary>
    [Fact]
    public void Container_PipeEndpoint_PerListeningProject()
    {
        var (root, repo, _, setup) = CafeCopy(r => File.WriteAllText(Path.Combine(r, "src", "Cafe.Cli", "Side.cs"),
            "namespace Cafe.Cli;\n\nstatic class Side\n{\n    static void Run(dynamic k)\n    {\n        k.ListenNamedPipe(\"cafe-side\");\n        using var c = new NamedPipeClientStream(\"cafe\");\n    }\n}\n"));
        try
        {
            var all = All(setup, repo);
            var pipes = Attrs(all, repo).Where(x => x.Key.Contains("endpoint:pipe", StringComparison.Ordinal))
                .Select(x => $"{x.Key} {x.Value}").Order(StringComparer.Ordinal);
            Assert.Equal(
                [
                    "container:R@endpoint:pipe:Cafe.Cli {\"folder\":\"src/Cafe.Cli\",\"project\":\"Cafe.Cli\",\"role\":\"endpoint\"}",
                    "container:R@endpoint:pipe:Cafe.Core {\"folder\":\"src/Cafe.Core\",\"project\":\"Cafe.Core\",\"role\":\"endpoint\"}"
                ],
                pipes);
            var edges = all.SelectMany(r => r.Edges).Where(e =>
                    e.Kind == EdgeKinds.References && e.To.Key.Contains("endpoint:pipe", StringComparison.Ordinal))
                .Select(e => $"{Show(e.From, repo)} -> {Show(e.To, repo)}").Distinct().Order(StringComparer.Ordinal);
            Assert.Equal(
                [
                    "container:R@container:Cafe.Cli -> container:R@endpoint:pipe:Cafe.Cli",
                    "container:R@container:Cafe.Cli -> container:R@endpoint:pipe:Cafe.Core",
                    "container:R@container:Cafe.Core -> container:R@endpoint:pipe:Cafe.Core"
                ],
                edges);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    private static string[] PipeReferences(IEnumerable<ParseResult> all, string repo)
    {
        return
        [
            .. all.SelectMany(r => r.Edges).Where(e =>
                    e.Kind == EdgeKinds.References && e.To.Key.Contains("endpoint:pipe", StringComparison.Ordinal))
                .Select(e => $"{Show(e.From, repo)} -> {Show(e.To, repo)}").Distinct().Order(StringComparer.Ordinal)
        ];
    }

    /// <summary>
    ///     With two gRPC services a pipe client connects to the one whose class overrides the rpcs it calls; calls that reach
    ///     both or a shared name get no edge.
    /// </summary>
    [Fact]
    public void PipeClient_OfTwoListeners_ConnectsToTheOneThatServesItsRpcs_AnAmbiguousOneToNone()
    {
        var (root, repo, _, setup) = CafeCopy(r =>
        {
            void Put(string rel, string text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(r, rel))!);
                File.WriteAllText(Path.Combine(r, rel), text);
            }

            var slnx = Path.Combine(r, "Cafe.slnx");
            File.WriteAllText(slnx, File.ReadAllText(slnx).Replace(
                "<Project Path=\"src/Cafe.Menu/Cafe.Menu.csproj\" />",
                "<Project Path=\"src/Cafe.Menu/Cafe.Menu.csproj\" />\n    <Project Path=\"src/Cafe.Kitchen/Cafe.Kitchen.csproj\" />",
                StringComparison.Ordinal));
            // the second listener: it serves the Menu service (List, and a Find the Orders service declares too)
            Put("src/Cafe.Kitchen/Cafe.Kitchen.csproj",
                "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n  </PropertyGroup>\n</Project>\n");
            Put("src/Cafe.Kitchen/Program.cs", """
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

                                               """);
            // the kitchen is a client too: this file opens the pipe and calls nothing; its project's one rpc call is Place
            Put("src/Cafe.Kitchen/Link.cs",
                "namespace Cafe.Kitchen;\n\nstatic class Link\n{\n    static Stream Open() => new NamedPipeClientStream(\"cafe\");\n}\n");
            Put("src/Cafe.Kitchen/Reorder.cs",
                "namespace Cafe.Kitchen;\n\nstatic class Reorder\n{\n    static void Run(dynamic orders)\n    {\n        orders.PlaceAsync(null);\n    }\n}\n");
            // the hosting project of the first registration is the kitchen's client: its file calls the kitchen's List
            Put("src/Cafe.Core/KitchenLink.cs",
                "namespace Cafe.Core;\n\nstatic class KitchenLink\n{\n    static void Run(dynamic menu)\n    {\n        using var c = new NamedPipeClientStream(\"cafe-kitchen\");\n        menu.ListAsync(null);\n    }\n}\n");
            Put("src/Cafe.Cli/Side.cs",
                "namespace Cafe.Cli;\n\nstatic class Side\n{\n    static void Run(dynamic orders)\n    {\n        using var c = new NamedPipeClientStream(\"cafe\");\n        orders.PlaceAsync(null);\n    }\n}\n");
            // Find is an rpc of both services: the call cannot say which listener it reaches
            Put("src/Cafe.Menu/Link.cs",
                "namespace Cafe.Menu;\n\nstatic class Link\n{\n    static void Run(dynamic x)\n    {\n        using var c = new NamedPipeClientStream(\"somewhere\");\n        x.FindAsync(null);\n    }\n}\n");
        });
        try
        {
            Assert.Equal(
                [
                    "container:R@container:Cafe.Cli -> container:R@endpoint:pipe:Cafe.Core",
                    "container:R@container:Cafe.Core -> container:R@endpoint:pipe:Cafe.Core", // its own: it listens there
                    "container:R@container:Cafe.Core -> container:R@endpoint:pipe:Cafe.Kitchen",
                    "container:R@container:Cafe.Kitchen -> container:R@endpoint:pipe:Cafe.Core", // by its project's calls
                    "container:R@container:Cafe.Kitchen -> container:R@endpoint:pipe:Cafe.Kitchen" // its own
                ],
                PipeReferences(All(setup, repo), repo));
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    /// <summary>The same on this repository, where the core and the indexer worker both map a gRPC service.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void TheRealRepository_PipeClients_ConnectToTheListenerThatServesThem()
    {
        using var
            casing = PathKeys.CacheDiskCasing(); // as the Indexer parses: each directory's disk casing listed once
        var root = RealRepository.Root;
        var parser = new C4Parser(RealRepository.Setup(OptionsFor(root)));

        string[] Of(string relative)
        {
            var file = root + "/" + relative;
            return PipeReferences([parser.Parse(new ParseInput(file, File.ReadAllText(file), 1, RepoPath: root))],
                root);
        }

        Assert.Equal(["container:R@container:AgentsHub.Core -> container:R@endpoint:pipe:AgentsHub.Worker.Indexer"],
            Of("src/AgentsHub.Core/Embedding/WorkerEmbeddingModel.cs"));
        Assert.Equal(["container:R@container:AgentsHub.Hooks -> container:R@endpoint:pipe:AgentsHub.Core"],
            Of("src/AgentsHub.Hooks/HubClient.cs"));
    }

    /// <summary>The walk is transitive: a public member only the handler's callee calls is reached by the rpc.</summary>
    [Fact]
    public void Walk_ReachesAMemberOnlyTheSecondHopCalls()
    {
        var (root, repo, facts, _) = CafeCopy(r =>
        {
            var f = Path.Combine(r, "src", "Cafe.Core", "OrdersService.cs");
            var text = File.ReadAllText(f).ReplaceLineEndings("\n");
            var edited = text.Replace(
                "public sealed class Barista\n{\n    public void Brew(string drink) => Steam(drink);",
                "public sealed class Barista(Grinder grinder)\n{\n    public void Brew(string drink) => grinder.Grind(drink);",
                StringComparison.Ordinal);
            Assert.NotEqual(text, edited);
            File.WriteAllText(f,
                edited + "\npublic sealed class Grinder(Hopper hopper)\n{\n    public void Grind(string drink) => hopper.Drop();\n}\n"
                       + "\npublic sealed class Hopper\n{\n    public void Drop()\n    {\n    }\n}\n");
        });
        try
        {
            var walk = new C4Parser.Walk(facts);

            string[] RpcsOf(string cls, string name)
            {
                return walk.Rpcs.TryGetValue(facts.CSharp.Classes[cls].Methods.Single(m => m.Name == name), out var s)
                    ? [.. s.Select(x => x.Replace(repo, "R", StringComparison.Ordinal))]
                    : [];
            }

            Assert.Equal(["R@cafe.Orders.Place"], RpcsOf("Barista", "Brew")); // the first hop
            Assert.Equal(["R@cafe.Orders.Place"], RpcsOf("Grinder", "Grind")); // the second
            Assert.Equal(["R@cafe.Orders.Place"], RpcsOf("Hopper", "Drop")); // the third
            Assert.Empty(RpcsOf("Barista", "Clean"));
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    /// <summary>The whole of this repository through <c>c4</c>: the cost is the call walk's.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void TheRealRepository_Components_WithRpcsAndTables()
    {
        using var
            casing = PathKeys.CacheDiskCasing(); // as the Indexer parses: each directory's disk casing listed once
        var root = RealRepository.Root;
        var a = Attrs(All(RealRepository.Setup(OptionsFor(root)), root), root);
        var components = a.Where(x => x.Key.StartsWith("component:", StringComparison.Ordinal)).ToList();
        Assert.Contains(components,
            x => x.Value.Contains("\"registered\":[\"gRPC service\"]", StringComparison.Ordinal));
        Assert.Contains(components, x => JsonElement.Parse(x.Value).GetProperty("methods").EnumerateArray()
            .Any(m => m.GetProperty("rpcs").GetArrayLength() > 0 && m.GetProperty("tables").GetArrayLength() > 0));
    }

    /// <summary>Setups reading <see cref="Planned" /> at both places, by the planned file's full path.</summary>
    internal static Dictionary<string, ProjectSetup> PlannedSetups()
    {
        return new[] { PlannedInTools, PlannedInDocs }.ToDictionary(p => Repo + p,
            p => Read(new ProjectSetup(OptionsFor(Repo, Repo + p))), StringComparer.Ordinal);
    }

    private ParseResult PlannedResult(string path)
    {
        var p = new PlannedParser(cafe.Planned[path]);
        Assert.True(p.Accepts(path));
        return p.Parse(new ParseInput(path, Planned, 1));
    }

    [Fact]
    public void Planned_BuiltByResolved_NotEmitted()
    {
        var r = PlannedResult(Repo + "/tools/landscape/planned/agents-hub.json");
        var nodes = r.Nodes.Select(n => Show(n.Ref)).Where(n => !n.StartsWith("file:", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
        // a project name and a path glob of the code: built, gone from the list
        Assert.Equal(
        [
            "component:agents-hub:hub:stats", "container:agents-hub:hub:backup", "container:agents-hub:hub:web",
            "system:agents-hub:hub:gh"
        ], nodes);
        // their edges move to the built project; an end nothing names drops the edge
        Assert.Equal(
            [
                "component:agents-hub:hub:stats -references-> system:agents-hub:hub:gh {\"label\":\"syncs\",\"planned\":true}",
                "solution-project:R/src/Cafe.Core/Cafe.Core.csproj -references-> container:agents-hub:hub:backup {\"label\":\"backs up\",\"planned\":true}",
                "solution-project:R/src/Cafe.Core/Cafe.Core.csproj -references-> container:agents-hub:hub:web {\"label\":\"serves\",\"planned\":true}"
            ],
            r.Edges.Where(e => e.Kind == EdgeKinds.References)
                .Select(e => $"{Show(e.From)} -{e.Kind}-> {Show(e.To)} {AttrJson.Canonical(e.Attrs!)}")
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Planned_Unbuilt_PlannedAttr()
    {
        var r = PlannedResult(Repo + "/tools/landscape/planned/agents-hub.json");
        var a = r.Attrs!.ToDictionary(x => Show(x.Node), x => AttrJson.Canonical(x.Json), StringComparer.Ordinal);
        Assert.Equal(
            "{\"builtBy\":[\"src/web/**\"],\"c4\":\"container\",\"planned\":true,\"projectKey\":\"agents-hub\"}",
            a["container:agents-hub:hub:web"]);
        Assert.Equal("{\"c4\":\"external\",\"planned\":true,\"projectKey\":\"agents-hub\"}",
            a["system:agents-hub:hub:gh"]);
        Assert.Equal("{\"builtBy\":[\"Cafe.Stats\"],\"planned\":true,\"projectKey\":\"agents-hub\"}",
            a["component:agents-hub:hub:stats"]);
    }

    [Fact]
    public void Planned_ProjectKey_FromFileName_NotFromPath()
    {
        // the planned file lies inside the Cafe repository (another project's tree): its nodes are still the planned file's project
        var r = PlannedResult(Repo + "/docs/agents-hub.json");
        Assert.All(r.Attrs!, x => Assert.Contains("\"projectKey\":\"agents-hub\"", x.Json, StringComparison.Ordinal));
        Assert.All(r.Attrs!, x => Assert.StartsWith("agents-hub:", x.Node.Key, StringComparison.Ordinal));
        Assert.DoesNotContain(r.Attrs!, x => x.Node.Key.Contains(Repo, StringComparison.Ordinal));
    }

    /// <summary>
    ///     A planned file is about one repository (<c>project.root</c>, else the one it lies in) and builds nothing of
    ///     another; in none of several with no root declared, nothing is built.
    /// </summary>
    [Theory]
    [InlineData("inside")]
    [InlineData("root")]
    [InlineData("outside")]
    public void Planned_BuiltBy_ResolvedOnlyInThePlannedFilesRepository(string where)
    {
        var rootDeclared = where == "root";
        var root = Directory.CreateTempSubdirectory("aghub-c4-other-").FullName;
        try
        {
            void Put(string rel, string text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, rel))!);
                File.WriteAllText(Path.Combine(root, rel), text);
            }

            // another organisation's repository: a project named as a planned node's builtBy, a file its glob matches, a project an edge names
            Put("Cafe.Stats/Cafe.Stats.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
            Put("Cafe.Stats/Stats.cs", "namespace Cafe.Stats;\n");
            Put("src/web/index.ts", "export {};\n");
            Put("Other.Only/Other.Only.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
            var other = TextRefScan.NormalizePath(root)!;
            // declared: the planned file lies outside every repository and project.root names its one; else it lies inside its own
            var path = where == "inside"
                ? Repo + "/tools/landscape/planned/agents-hub.json"
                : other + "-config/planned/agents-hub.json";
            var options = OptionsFor(Repo, path) with { Repos = [other, Repo] };
            if (rootDeclared)
                options = options with { Root = Repo.Replace('/', Path.DirectorySeparatorChar) };
            var r = new PlannedParser(Read(new ProjectSetup(options))).Parse(new ParseInput(path,
                Planned.Replace("{ \"from\": \"hub:nowhere\"",
                    "{ \"from\": \"hub:proj:Other.Only\", \"to\": \"hub:gh\", \"label\": \"foreign\" },\n{ \"from\": \"hub:nowhere\"",
                    StringComparison.Ordinal), 1));
            Assert.DoesNotContain(r.Nodes,
                n => n.Ref.Key.StartsWith(other, StringComparison.OrdinalIgnoreCase) && n.Ref.Kind != NodeKinds.File);
            Assert.DoesNotContain(r.Edges,
                e => e.From.Key.StartsWith(other, StringComparison.OrdinalIgnoreCase) &&
                     e.Kind == EdgeKinds.References);
            var planned = r.Nodes.Select(n => Show(n.Ref)).Where(n => !n.StartsWith("file:", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal);
            if (where == "outside")
            {
                // about no repository: every node stays planned, and only the edges between two planned nodes are left
                Assert.Equal(
                [
                    "component:agents-hub:hub:core", "component:agents-hub:hub:menu", "component:agents-hub:hub:stats",
                    "container:agents-hub:hub:backup",
                    "container:agents-hub:hub:web", "system:agents-hub:hub:gh"
                ], planned);
                Assert.DoesNotContain(r.Nodes, n => n.Ref.Kind is NodeKinds.SolutionProject or NodeKinds.TestProject);
                Assert.Equal(
                    [
                        "component:agents-hub:hub:core -> container:agents-hub:hub:backup",
                        "component:agents-hub:hub:stats -> system:agents-hub:hub:gh"
                    ],
                    r.Edges.Where(e => e.Kind == EdgeKinds.References).Select(e => $"{Show(e.From)} -> {Show(e.To)}")
                        .Order(StringComparer.Ordinal));
                return;
            }

            Assert.Equal(
            [
                "component:agents-hub:hub:stats", "container:agents-hub:hub:backup", "container:agents-hub:hub:web",
                "system:agents-hub:hub:gh"
            ], planned);
            Assert.Equal(3, r.Edges.Count(e => e.Kind == EdgeKinds.References));
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    /// <summary>A declared root that is no configured repository builds nothing and says so in the run's notes.</summary>
    [Fact]
    public void Planned_ADeclaredRootThatIsNoConfiguredRepository_BuildsNothing_AndIsSaidInTheRunsNotes()
    {
        var elsewhere = Repo + "-moved";
        var path = Repo + "/tools/landscape/planned/agents-hub.json";
        var setup = Read(new ProjectSetup(OptionsFor(Repo, path) with
        {
            Root = elsewhere.Replace('/', Path.DirectorySeparatorChar)
        }));
        _ = setup.TakeRunNotes();

        var r = new PlannedParser(setup).Parse(new ParseInput(path, Planned, 1));

        Assert.Equal(6, r.Nodes.Count(n => n.Ref.Kind != NodeKinds.File)); // nothing built: every node stays planned
        Assert.Equal([$"{elsewhere}: not a configured repository: its project files and code derive nothing"],
            setup.TakeRunNotes());
    }

    /// <summary>A repository at a drive root (keyed without a slash) is found by a file inside it and by a declared root.</summary>
    [Fact]
    public void OwnRepo_ARepositoryAtADriveRoot_IsFound()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a drive root: Windows");
        var letter = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        var drive = TextRefScan.NormalizePath(letter)!;
        Assert.Equal(letter.TrimEnd('\\'), drive);
        var deeper = drive + "/work/tea";

        Assert.Equal(drive, PlannedParser.OwnRepoOf([drive, deeper], null, drive + "/planned/agents-hub.json"));
        Assert.Equal(deeper,
            PlannedParser.OwnRepoOf([drive, deeper], null, deeper + "/planned/agents-hub.json")); // the innermost
        Assert.Equal(drive, PlannedParser.OwnRepoOf([drive, deeper], letter, deeper + "/x.json"));
        Assert.Equal(deeper,
            PlannedParser.OwnRepoOf([drive, deeper],
                deeper.Replace('/', Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, "elsewhere.json"));
        // control: a file in neither of two repositories, no root: none
        Assert.Null(PlannedParser.OwnRepoOf([deeper, drive + "/work/coffee"], null, drive + "/other/x.json"));
    }

    [Fact]
    public void ParseTypes_ReadsKindNamespaceBasesAndPrimaryConstructorParameters_CommentsAndStringsDoNotCount()
    {
        var types = CsText.Types(Src);
        Assert.Equal(["class Worker", "interface IWorker", "enum Mode"], types.Select(t => $"{t.Kind} {t.Name}"));
        var w = types[0];
        Assert.Equal("Demo.Core", w.Namespace);
        Assert.Equal(["IWorker", "IDisposable"], w.Bases);
        Assert.Equal(["IClock clock", "Store store"], w.Params.Select(p => $"{p.Type} {p.Name}"));
        Assert.Equal(4, w.Line);
    }

    /// <summary>A nested positional record is a type, never a public method that returns "record".</summary>
    [Fact]
    public void ParseMembers_ANestedPositionalTypeIsNoMethod()
    {
        const string src =
            "namespace N;\n\npublic sealed class Outer\n{\n    public sealed record Row(long Id, string Name);\n\n    public readonly record struct Pair(int A, int B);\n\n"
            + "    public Row Make(long id) => new(id, \"x\");\n}\n";
        Assert.Equal(["Make"], CsText.Members(src, CsText.Types(src)[0]).Methods.Select(x => x.Name));
    }

    [Fact]
    public void ParseMembers_TakesTheMembersAtMemberIndentationOnly()
    {
        var m = CsText.Members(Src, CsText.Types(Src)[0]);
        Assert.Equal(["Worker", "RunAsync", "CountAsync", "Compute"], m.Methods.Select(x => x.Name));
        var run = m.Methods[1];
        Assert.Equal(13, run.Line);
        Assert.Equal(["int", "CancellationToken"], run.Params.Select(p => p.Type));
        Assert.Contains("Compute(limit)", run.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("CountAsync", run.Body,
            StringComparison.Ordinal); // a body ends where the next member starts
        Assert.True(m.Methods[0].IsCtor);
        Assert.True(m.Methods[3].IsStatic);
        Assert.Contains("store.CountAsync", m.Methods[2].Body,
            StringComparison.Ordinal); // an expression body that continues on the next line
        Assert.Equal("Queue", m.Fields["_queue"]);
        Assert.Equal("Store", m.Fields["store"]); // a primary-constructor parameter is a field
    }

    [Fact]
    public void Blank_KeepsOffsets_Enclosing_NamesTheConditionACallSitsUnder()
    {
        var b = ProjectText.Blank(Src);
        Assert.Equal(Src.Length, b.Length);
        Assert.DoesNotContain("ghost.Run", b, StringComparison.Ordinal);
        Assert.DoesNotContain("not a brace", b, StringComparison.Ordinal);
        var run = CsText.Members(Src, CsText.Types(Src)[0]).Methods[1];
        Assert.Equal("if (limit > 0)",
            CsText.Enclosing(run.Body, run.Body.IndexOf("Helper(", StringComparison.Ordinal)));
        Assert.Equal("", CsText.Enclosing(run.Body, run.Body.IndexOf("Compute(", StringComparison.Ordinal)));
        const string braced =
            "x()\n{\n    try\n    {\n        A();\n    }\n    catch (IOException ex) when (ex.HResult == 5)\n    {\n        Go(() =>\n        {\n            B();\n        });\n    }\n}";
        Assert.Equal("catch (IOException ex) when (ex.HResult == 5)",
            CsText.Enclosing(braced, braced.IndexOf("B()", StringComparison.Ordinal))); // a lambda is looked through
        Assert.Equal("", CsText.Enclosing(braced, braced.IndexOf("A()", StringComparison.Ordinal)));
    }

    [Fact]
    public void ParseRegistrations_ReadsTheLifetimeTheServiceAndTheImplementationOfEveryForm()
    {
        var regs = CsText.Registrations(
            "var db = new HubDbOptions { Path = p };\nbuilder.Services.AddSingleton(db);\nbuilder.Services.AddSingleton(TimeProvider.System);\n"
            + "builder.Services.AddSingleton(s => new HubWriter(db, s.GetRequiredService<TimeProvider>()));\nbuilder.Services.AddSingleton<IUbtService>(s =>\n"
            + "    new UbtService(s.GetRequiredService<HubWriter>()));\nbuilder.Services.AddScoped<IThing, Thing>();\nbuilder.Services.AddSingleton<QueueReplayer>();\n"
            + "builder.Services.AddHostedService<HubMigration>();\nbuilder.Services.AddGrpc(o => o.Interceptors.Add<ErrorMapping>());\napp.MapGrpcService<HubGrpcService>();");
        Assert.Equal(
            [
                "singleton HubDbOptions HubDbOptions 2", "singleton TimeProvider TimeProvider 3",
                "singleton HubWriter HubWriter 4", "singleton IUbtService UbtService 5",
                "scoped IThing Thing 7", "singleton QueueReplayer QueueReplayer 8",
                "hosted service HubMigration HubMigration 9",
                "gRPC interceptor ErrorMapping ErrorMapping 10", "gRPC service HubGrpcService HubGrpcService 11"
            ],
            regs.Select(r => $"{r.Kind} {r.Service} {r.Implementation} {r.Line}"));
    }

    [Fact]
    public void DeriveComponents_TopLevelTypesWithTheirConstructorDependenciesInterfacesAndRegistrations()
    {
        // the index's top-level types and their constructor dependencies; a component is a registered type only
        var ix = CSharpIndex.Build(
        [
            new CsSource("src/A/Svc.cs",
                "namespace A;\npublic sealed class Svc(IRepo repo, ILogger<Svc> log) : ISvc\n{\n    sealed class Inner { }\n}\npublic interface ISvc { }\nenum E { X }\n",
                "A"),
            new CsSource("src/A/Migrations/M.cs", "class M { }", "A"),
            new CsSource("src/B/Repo.cs",
                "namespace B;\npublic class Repo : IRepo\n{\n    public Repo(Db db)\n    {\n    }\n}\npublic interface IRepo { }\npublic class Db { }\n",
                "B")
        ]);
        Assert.Equal(["Svc", "ISvc", "Repo", "IRepo", "Db"], ix.Types.Keys);
        Assert.Equal(["IRepo", "ILogger"], ix.Types["Svc"].Deps);
        Assert.Equal(["Db"], ix.Types["Repo"].Deps);
        Assert.Equal("Repo", ix.ImplementerOf["IRepo"]);
        Assert.Equal(2, ix.Types["Svc"].Line);
    }
}

/// <summary>The Cafe fixture read through <c>c4</c> once, outside every test's time.</summary>
public sealed class C4CafeRead
{
    public IReadOnlyList<ParseResult> All { get; } = C4Tests.All();

    /// <summary>By the planned file's path; each a full read of the Cafe repository.</summary>
    public IReadOnlyDictionary<string, ProjectSetup> Planned { get; } = C4Tests.PlannedSetups();
}
