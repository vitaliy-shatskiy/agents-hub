using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

public sealed partial class ProjectParserTests
{
    // ------------------------------------------------------------------------------------------------ edge cases

    [Fact]
    public void Proto_OneLineServiceAndNestedBlocks_Read()
    {
        const string text = "syntax = \"proto3\";\npackage cafe;\nservice Health { rpc Check (A) returns (B); }\n"
                            + "service Nested {\n  option (cafe.x) = { a: \"}\" };\n  rpc Ping (A) returns (B);\n}\n// service Gone { rpc X (A) returns (B); }\n";
        var r = ByName("proto")
            .Parse(new ParseInput(Repo + "/src/Cafe.Contracts/Protos/orders.proto", text, 1, RepoPath: Repo));
        Same([
            "file:R/src/Cafe.Contracts/Protos/orders.proto -implements-> rpc:R@cafe.Health.Check @3",
            "file:R/src/Cafe.Contracts/Protos/orders.proto -implements-> rpc:R@cafe.Nested.Ping @6" // an option block and a brace in a string
        ], Edges(r));
    }

    [Fact]
    public void Undeclared_Options_ParsersReadNothing()
    {
        var bare = cafe.Bare;
        Assert.False(new LogEntitiesParser(bare).Accepts(Repo + "/src/Cafe.Core/Domain/Order.cs"));
        Assert.False(new HookVerbsParser(bare).Accepts(Repo + "/src/Cafe.Cli/Hooks/HookCommand.cs"));
        Assert.False(new DecisionCitationsParser(bare).Accepts(Repo + "/docs/notes.md"));
    }

    [Fact]
    public void Catalog_NeverRead_ParserThrows()
    {
        var setup = new ProjectSetup(OptionsFor(Repo));
        Assert.False(setup.IsRead);
        Assert.Throws<InvalidOperationException>(() => new EfModelParser(setup).Parse(
            new ParseInput(Repo + "/src/Cafe.Menu/MenuDbContext.cs", "class X {}", 1, RepoPath: Repo)));
    }

    [Fact]
    public void Covers_ProjectFilesProtosAndSnapshots_NotOtherCode()
    {
        Assert.True(Setup.Covers(Repo + "/Cafe.slnx"));
        Assert.True(Setup.Covers(Repo + "/src/Cafe.Core/Cafe.Core.csproj"));
        Assert.True(Setup.Covers(Repo + "/src/Cafe.Contracts/Protos/menu.proto"));
        Assert.True(Setup.Covers(Repo + "/src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs"));
        Assert.True(Setup.Covers(Repo + "/src/Cafe.Core")); // a folder
        Assert.False(Setup.Covers(Repo + "/src/Cafe.Core/OrderStore.cs")); // waits for the next full run
        Assert.False(Setup.Covers(Path.GetDirectoryName(Repo) + "/other/Cafe.slnx")); // no configured repository
    }

    /// <summary>A relative repository path is matched; an unconfigured repository is told in the run's notes.</summary>
    [Fact]
    public async Task Catalog_RelativeRepoFound_UnconfiguredRepoNoted()
    {
        var setup = cafe.Relative;
        Assert.Equal(Repo, setup.Catalog.For(Repo).Key);
        Assert.NotEmpty(new CliVerbsParser(setup).Parse(new ParseInput(Repo + "/src/Cafe.Cli/Verbs/OrderVerbs.cs",
            await File.ReadAllTextAsync(Path.Combine(Repo, "src/Cafe.Cli/Verbs/OrderVerbs.cs"), CancellationToken.None), 1,
            RepoPath: Repo)).Edges);
        var other = Directory.CreateTempSubdirectory("aghub-project-other-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(other, "A.cs"), "static class A { static Command X() => new(\"x\"); }",
                CancellationToken.None);
            // the run's notes drain the setup it reads: a relative setup of its own, never the shared fixture's
            var unconfigured = RelativeSetup();
            await using var h = await GraphTestHost.CreateAsync();
            var run = await new Indexer(h.Graph, h.Ubt, All(unconfigured), [], [], [unconfigured]).IndexAsync(
                new IndexRequest([new IndexRoot(other, h.Personal)]), ChangeContext.Hub, CancellationToken.None);
            Assert.Empty(run.Errors);
            var note = Assert.Single(run.Notes!,
                n => n.Contains("not a configured repository", StringComparison.Ordinal));
            Assert.Contains(TextRefScan.NormalizePath(other)!, note, StringComparison.Ordinal);
            Assert.Empty(unconfigured.TakeRunNotes()); // told once
        }
        finally
        {
            TempDirs.DeleteTree(other);
        }
    }

    /// <summary>A table two parsers write keeps the catalog's label, whatever order the files are read in.</summary>
    [Fact]
    public async Task LoggedEntityOfAContextWithoutMigration_OneLabel_AnyOrder()
    {
        foreach (var order in (bool[])[true, false])
        {
            var setup = new ProjectSetup(OptionsFor(Repo));
            IGraphParser[] parsers = order
                ? [new EfModelParser(setup), new LogEntitiesParser(setup)]
                : [new LogEntitiesParser(setup), new EfModelParser(setup)];
            await using var h = await GraphTestHost.CreateAsync();
            var indexer = new Indexer(h.Graph, h.Ubt, parsers, [], [], [setup]);
            var roots = new[] { new IndexRoot(Repo, h.Personal) };
            Assert.Empty((await indexer.IndexAsync(new IndexRequest(roots), ChangeContext.Hub, CancellationToken.None))
                .Errors);
            await CheckAsync();
            Assert.Empty((await indexer.IndexAsync(
                new IndexRequest(roots, [Path.Combine(Repo, "src", "Cafe.Menu", "Drink.cs")]), ChangeContext.Hub,
                CancellationToken.None)).Errors);
            await CheckAsync();

            async Task CheckAsync()
            {
                var logged = await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.Table, Repo + "@log_Change"), 1,
                    [EdgeKinds.References], 50,
                    CancellationToken.None, WalkDirection.In);
                Assert.Contains("table:R@menu_Drink 'menu_Drink (no migration yet)'", Labels(logged), StringComparer.Ordinal);
                Assert.Contains(
                    "table:R@entity:Price 'Price (table name not derived: no ToTable and no migration yet)'",
                    Labels(logged), StringComparer.Ordinal);
                Assert.Contains("table:R@ord_Order 'ord_Order'", Labels(logged), StringComparer.Ordinal);
            }
        }

        static string[] Labels(IReadOnlyList<NeighborView> nodes)
        {
            return [.. nodes.Select(n => $"{Show(n.Node.Ref)} '{n.Node.Label}'")];
        }
    }

    /// <summary>A catalog over odd layouts: nested test and spike folders, a missing project, a verb in two files.</summary>
    [Fact]
    public void Catalog_RootProject_SaysEverythingItCannotDerive()
    {
        var root = Directory.CreateTempSubdirectory("aghub-project-root-").FullName;
        try
        {
            void Write(string relative, string text)
            {
                var path = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
            }

            Write("App.slnx",
                "<Solution>\n  <Project Path=\"App.csproj\" />\n  <Project Path=\"tests/T/T.csproj\" />\n  <Project Path=\"gone/Gone.csproj\" />\n</Solution>");
            Write("App.csproj",
                "<Project>\n  <ItemGroup>\n    <Protobuf Include=\"Protos/*.proto\" />\n    <Protobuf Include=\"api.proto\" />\n"
                + "    <ProjectReference Include=\"$(Root)/Lib/Lib.csproj\" />\n  </ItemGroup>\n</Project>");
            Write("api.proto", "syntax = \"proto3\";\nservice Api { rpc Get (A) returns (B); }\n");
            Write("tests/T/T.csproj",
                "<Project>\n  <ItemGroup>\n    <Protobuf Include=\"fake.proto\" />\n  </ItemGroup>\n</Project>");
            Write("tests/T/fake.proto",
                "syntax = \"proto3\";\nservice Fake { rpc Get (A) returns (B); rpc Other (A) returns (B); }\n");
            Write("tests/T/FakeVerbs.cs", "static class FakeVerbs { static Command Add() => new(\"add\"); }");
            Write("tests/Loose.cs",
                "[LogEntity(\"loose\")] class Loose {}"); // a tests folder without a project: no code either
            Write("spikes/S/S.csproj", "<Project />");
            Write("spikes/S/S.cs", "static class S { static Command Spike() => new(\"spike\"); }");
            Write("Verbs/A.cs", "static partial class Verbs\n{\n    static Command Add() => new(\"add\");\n}\n");
            Write("Verbs/B.cs", "static partial class Verbs\n{\n    static Command Add() => new(\"add\");\n}\n");
            Write("Hooks/H.cs",
                "static class H\n{\n    static async Task PongAsync(HookRun run) => await run.Api.GetAsync();\n"
                + "    public static async Task PingAsync(HookRun run) => await Task.CompletedTask;\n    static async Task<int> CountAsync(HookRun run) => 1;\n}\n");
            Write("Hooks/H2.cs",
                "static class H2\n{\n    static async Task PongAsync(HookRun run) => await Task.CompletedTask;\n}\n");
            Write("Domain/E.cs",
                "// [LogEntity(\"ghost\")] class Ghost {}\n[LogEntity(nameof(E))]\nclass E {}\n[LogEntity(\"f\")]\nclass F {}\n");
            var setup = Read(new ProjectSetup(OptionsFor(root)));
            var repo = TextRefScan.NormalizePath(root)!;
            var f = setup.Catalog.For(repo);

            string Rel(string p)
            {
                return p.Replace(repo, "R", StringComparison.Ordinal);
            }

            Same([
                "R/App.csproj: lists the proto glob Protos/*.proto, which a parser does not expand: its rpcs are not derived",
                "R/App.slnx: line 4: lists the project gone/Gone.csproj, which is missing",
                "R/Domain/E.cs: line 2: [LogEntity(...)] is not read (log-entities reads [LogEntity(\"name\")] on a class or record): its table does not read as logged",
                "R/Hooks/H.cs: line 4: a handler taking HookRun is not read as a hook verb (hook-verbs reads 'static async Task XAsync(HookRun' at the start of a line)",
                "R/Hooks/H.cs: line 5: a handler taking HookRun is not read as a hook verb (hook-verbs reads 'static async Task XAsync(HookRun' at the start of a line)",
                "App hook pong: verb declared in 2 files (R/Hooks/H.cs, R/Hooks/H2.cs): one node, implemented by each",
                "App Verbs.Add: verb declared in 2 files (R/Verbs/A.cs, R/Verbs/B.cs): one node, implemented by each"
            ], [.. f.Problems.Select(Rel).Order(StringComparer.Ordinal)]);
            Assert.Equal(["Get"], f.Rpcs.Keys, StringComparer.Ordinal); // the root project's proto; not the test project's
            Assert.Equal([repo + "@Api.Get"], f.Rpcs["Get"].Select(r => r.Key), StringComparer.Ordinal);
            Assert.True(f.IsCode(repo + "/Verbs/A.cs")); // the root project's
            Assert.False(f.IsCode(repo + "/tests/T/FakeVerbs.cs")); // a test project's
            Assert.False(f.IsCode(repo + "/tests/Loose.cs")); // under the tests folder
            Assert.False(f.IsCode(repo +
                                  "/spikes/S/S.cs")); // a project no solution lists, inside the root project's folder
            Assert.False(f.IsListedProject(repo + "/spikes/S/S.csproj"));
            Assert.Empty(new CsprojParser(setup)
                .Parse(new ParseInput(repo + "/spikes/S/S.csproj", "<Project />", 1, RepoPath: repo)).Nodes);
            var app = new CsprojParser(setup).Parse(new ParseInput(repo + "/App.csproj",
                File.ReadAllText(Path.Combine(root, "App.csproj")), 1, RepoPath: repo));
            Assert.Contains(app.Nodes,
                n => n.Ref.Key.EndsWith("/$(Root)/Lib/Lib.csproj", StringComparison.Ordinal) &&
                     n.IsUnresolved == true); // as stated
            Assert.Contains(app.Nodes,
                n => n.Ref.Key.EndsWith("/Protos/*.proto", StringComparison.Ordinal) && n.IsUnresolved == true);
            Assert.Equal([
                    "file:R/App.slnx -references-> solution-project:R/App.csproj @2",
                    "file:R/App.slnx -references-> solution-project:R/gone/Gone.csproj @4",
                    "file:R/App.slnx -references-> test-project:R/tests/T/T.csproj @3"
                ],
                new SlnxParser(setup).Parse(new ParseInput(repo + "/App.slnx",
                        File.ReadAllText(Path.Combine(root, "App.slnx")), 1, RepoPath: repo)).Edges
                    .Select(e => Rel($"{e.From.Kind}:{e.From.Key} -{e.Kind}-> {e.To.Kind}:{e.To.Key} @{e.Line}"))
                    .Order(StringComparer.Ordinal), StringComparer.Ordinal);
            // the two partial halves: one verb node, implemented by each file
            var verbs = new CliVerbsParser(setup);
            foreach (var half in (string[])["Verbs/A.cs", "Verbs/B.cs"])
                Assert.Equal(["cli-verb:R@App Verbs.Add 'App add (Verbs.Add)'"],
                    verbs.Parse(new ParseInput(repo + "/" + half, File.ReadAllText(Path.Combine(root, half)), 1,
                        RepoPath: repo)).Nodes.Select(n => Rel($"{n.Ref.Kind}:{n.Ref.Key} '{n.Label}'")), StringComparer.Ordinal);
            Assert.Equal(
                [
                    "file:R/Hooks/H.cs -implements-> hook-verb:R@App hook pong @3",
                    "hook-verb:R@App hook pong -references-> rpc:R@Api.Get @3"
                ],
                new HookVerbsParser(setup).Parse(new ParseInput(repo + "/Hooks/H.cs",
                        File.ReadAllText(Path.Combine(root, "Hooks/H.cs")), 1, RepoPath: repo)).Edges
                    .Select(e => Rel($"{e.From.Kind}:{e.From.Key} -{e.Kind}-> {e.To.Kind}:{e.To.Key} @{e.Line}"))
                    .Order(StringComparer.Ordinal), StringComparer.Ordinal);
            // a commented attribute is none; the one read is
            Assert.Equal(["table:R@entity:F -references-> table:R@log_Change @4"],
                new LogEntitiesParser(setup).Parse(new ParseInput(repo + "/Domain/E.cs",
                        File.ReadAllText(Path.Combine(root, "Domain/E.cs")), 1, RepoPath: repo)).Edges
                    .Select(e => Rel($"{e.From.Kind}:{e.From.Key} -{e.Kind}-> {e.To.Kind}:{e.To.Key} @{e.Line}")), StringComparer.Ordinal);
            // a path the snapshot holds is keyed under the index root's own spelling
            Assert.Equal("/elsewhere/app/App.csproj", f.Spell(repo + "/App.csproj", "/elsewhere/app"));
            Assert.Equal(repo + "/Nope.csproj",
                f.Spell(repo + "/Nope.csproj", "/elsewhere/app")); // no such file: as given
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public void Catalog_UnparseableSolution_IsAProblem()
    {
        var root = Directory.CreateTempSubdirectory("aghub-project-sln-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "Bad.slnx"), "<Solution><Project Path=\"a\"></Solution>");
            var f = ProjectCatalog.Read(OptionsFor(root)).For(root);
            Assert.Contains(f.Problems, p => p.Contains("Bad.slnx: not valid XML", StringComparison.Ordinal));
            Assert.Empty(f.Projects); // the solution lists nothing that can be read: no project is guessed
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    /// <summary>On Windows a stated path differs in case from the disk; it must meet the project's own node.</summary>
    [Fact]
    public void Csproj_StatedPathInAnotherCase_MeetsTheProject()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "paths differ only in case on Windows; on Linux they are two files");
        var r = ByName("csproj").Parse(new ParseInput(Repo + "/src/Cafe.Menu/Cafe.Menu.csproj",
            "<Project><ItemGroup><ProjectReference Include=\"..\\cafe.core\\cafe.core.csproj\" /></ItemGroup></Project>",
            1, RepoPath: Repo));
        Assert.Contains($"solution-project:R/src/Cafe.Menu/Cafe.Menu.csproj -references-> {Core} @1", Edges(r), StringComparer.Ordinal);
    }
}
