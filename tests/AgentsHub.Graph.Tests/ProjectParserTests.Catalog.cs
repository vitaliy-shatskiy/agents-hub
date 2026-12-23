using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Graph.Tests;

/// <summary>The CLI and hook verb parsers, the decision citations, the catalog and the Indexer over the cafe.</summary>
public sealed partial class ProjectParserTests
{
    [Fact]
    public void CliVerbs_VerbsAndTheRpcsTheyCall()
    {
        Same([
            "file:R/src/Cafe.Cli/Verbs/OrderVerbs.cs -implements-> cli-verb:R@cafe OrderVerbs.Place @8", // keyed where it is declared
            "cli-verb:R@cafe OrderVerbs.Place -references-> rpc:R@cafe.Orders.Place @11",
            "file:R/src/Cafe.Cli/Verbs/OrderVerbs.cs -implements-> cli-verb:R@cafe OrderVerbs.FindOrder @15",
            // store.FindAsync is the repository's own IOrderStore; Client.FindAsync is an rpc two services declare: both, at half
            "cli-verb:R@cafe OrderVerbs.FindOrder -references-> rpc:R@cafe.Orders.Find @19 x0.5",
            "cli-verb:R@cafe OrderVerbs.FindOrder -references-> rpc:R@cafe.menu.Menu.Find @19 x0.5"
        ], Edges(Parse("cli-verbs", "src/Cafe.Cli/Verbs/OrderVerbs.cs"))); // Helper creates no command and calls no rpc
        Same([ // labelled with what a user types: the literal command name, and where it stands
            "cli-verb:R@cafe OrderVerbs.FindOrder 'cafe find (OrderVerbs.FindOrder)'",
            "cli-verb:R@cafe OrderVerbs.Place 'cafe place (OrderVerbs.Place)'",
            "rpc:R@cafe.Orders.Find 'Orders.Find'", "rpc:R@cafe.Orders.Place 'Orders.Place'",
            "rpc:R@cafe.menu.Menu.Find 'Menu.Find'"
        ], Nodes(Parse("cli-verbs", "src/Cafe.Cli/Verbs/OrderVerbs.cs")));
    }

    [Fact]
    public void HookVerbs_HandlersOfTheDeclaredType()
    {
        Same([
            "file:R/src/Cafe.Cli/Hooks/HookCommand.cs -implements-> hook-verb:R@cafe hook session-start @5",
            "hook-verb:R@cafe hook session-start -references-> rpc:R@cafe.menu.Menu.List @7",
            "file:R/src/Cafe.Cli/Hooks/HookCommand.cs -implements-> hook-verb:R@cafe hook end @11" // OtherAsync takes no HookRun
        ], Edges(Parse("hook-verbs", "src/Cafe.Cli/Hooks/HookCommand.cs")));
    }

    [Fact]
    public void DecisionCitations_SpecDefines_TextsCite()
    {
        Same([ // not the item under another heading, not the "amended by" in an item
            "file:R/docs/spec.md -implements-> decision:R@Q1 @5",
            "file:R/docs/spec.md -implements-> decision:R@Q2 @6",
            "file:R/docs/spec.md -implements-> decision:R@Q3 @7"
        ], Edges(Parse("decision-citations", "docs/spec.md")));
        Same(
        [ // a range of at most six numbers expanded; never inside a word; Q10 and Q20, the two ends of a wider range, are no
            // decisions of the spec and make no node
            "file:R/docs/notes.md -cites-> decision:R@Q1 @2", "file:R/docs/notes.md -cites-> decision:R@Q2 @2",
            "file:R/docs/notes.md -cites-> decision:R@Q3 @2"
        ], Edges(Parse("decision-citations", "docs/notes.md")));
        Same(["file:R/src/Cafe.Contracts/Protos/orders.proto -cites-> decision:R@Q1 @4"],
            Edges(Parse("decision-citations",
                "src/Cafe.Contracts/Protos/orders.proto"))); // in a comment of any text file
        Assert.False(ByName("decision-citations").Accepts(Repo + "/logo.png"));
        Assert.False(ByName("decision-citations")
            .Accepts(Repo + "/src/Cafe.Core/packages.lock.json")); // hashes, no text
    }

    [Fact]
    public void Catalog_ReadsTheRepository()
    {
        var f = Setup.Catalog.For(Repo);
        Assert.Empty(f.Problems);
        Assert.Equal([Repo + "@cafe.menu.Menu.Find", Repo + "@cafe.Orders.Find"],
            f.Rpcs["Find"].Select(r => r.Key), StringComparer.Ordinal); // in file order; not the spike's
        Assert.True(f.IsListedProto(Repo + "/src/Cafe.Contracts/Protos/menu.proto"));
        Assert.False(f.IsListedProto(Repo + "/spikes/Old/Protos/old.proto")); // a project no solution lists
        Assert.Empty(Parse("proto", "spikes/Old/Protos/old.proto").Edges);
        Assert.Equal("menu_Drink (no migration yet)", f.TableLabels["menu_Drink"]);
        Assert.Equal("ord_Order", f.TableLabels["ord_Order"]);
        Assert.Equal("Price (table name not derived: no ToTable and no migration yet)", f.UnmappedEntities["Price"]);
        Assert.Equal(["IOrderStore", "SqlOrderStore"],
            f.OwnMembers["Find"], StringComparer.Ordinal); // the store's interface and its implementation
        Assert.Equal((Repo + "/src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs", 1),
            (f.Snapshots["CafeDbContext"], f.Migrations["CafeDbContext"]));
        Assert.Equal(["ord_Order"], f.EntityTables["Order"], StringComparer.Ordinal);
        Assert.False(f.EntityTables.ContainsKey("Fake")); // the tests folder's context
        Assert.Equal(["ord_Order"], f.EntityTables["Order"], StringComparer.Ordinal); // not the spike's "Orders"
        Assert.Equal(["Cafe.Cli", "Cafe.Contracts", "Cafe.Core", "Cafe.Menu"],
            f.Projects.Select(p => p.Name).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(("Cafe.Cli", "cafe"),
            f.OwnerOf(Repo + "/src/Cafe.Cli/Verbs/OrderVerbs.cs") is { } o ? (o.Name, o.Assembly) : default);
    }

    [Fact]
    public void Catalog_SaysWhatItCannotDerive()
    {
        var root = Directory.CreateTempSubdirectory("aghub-project-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src", "A"));
            File.WriteAllText(Path.Combine(root, "src", "A", "A.csproj"),
                "<Project><ItemGroup><Protobuf Include=\"gone.proto\" /></ItemGroup></Project>");
            File.WriteAllText(Path.Combine(root, "src", "A", "A.cs"), "class A {}");
            var f = ProjectCatalog.Read(OptionsFor(root) with { Repos = [root, Path.Combine(root, "missing")] });
            Assert.Equal(3, f.For(root).Problems.Count);
            Assert.Contains(f.For(root).Problems,
                p => p.Contains("gone.proto, which is missing", StringComparison.Ordinal));
            Assert.Contains(f.For(root).Problems, p => p.Contains("[LogEntity(...)]", StringComparison.Ordinal));
            Assert.Contains(f.For(root).Problems, p => p.Contains("declared type HookRun", StringComparison.Ordinal));
            Assert.Contains("repository missing", Assert.Single(f.For(Path.Combine(root, "missing")).Problems),
                StringComparison.Ordinal);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public void Catalog_DeclaredMarkers_CheckedOnlyInTheDeclaredRoot()
    {
        var own = Directory.CreateTempSubdirectory("aghub-own-").FullName;
        var other = Directory.CreateTempSubdirectory("aghub-other-").FullName;
        try
        {
            foreach (var repo in new[] { own, other })
            {
                Directory.CreateDirectory(Path.Combine(repo, "src", "A"));
                File.WriteAllText(Path.Combine(repo, "src", "A", "A.csproj"), "<Project />");
                File.WriteAllText(Path.Combine(repo, "src", "A", "A.cs"), "class A {}");
            }

            var f = ProjectCatalog.Read(OptionsFor(own) with { Repos = [own, other], Root = own });
            Assert.Contains(f.For(own).Problems, p => p.Contains("[LogEntity(...)]", StringComparison.Ordinal));
            Assert.Contains(f.For(own).Problems, p => p.Contains("declared type HookRun", StringComparison.Ordinal));
            Assert.Empty(f.For(other).Problems); // the hub's markers say nothing about another indexed repository
            Assert.Empty(f.TakeMisses());
            // a declared root the hub does not index: its markers are checked nowhere, and the run's notes say so
            var gone = ProjectCatalog.Read(OptionsFor(other) with { Repos = [other], Root = own });
            Assert.Equal([HarnessText.Norm(own)], gone.TakeMisses());
        }
        finally
        {
            TempDirs.DeleteTree(own);
            TempDirs.DeleteTree(other);
        }
    }

    [Theory]
    [InlineData("slnx", "Cafe.slnx", "<Solution><Project Path=\"a\"></Solution>", "not valid XML")]
    [InlineData("csproj", "src/Cafe.Core/Cafe.Core.csproj", "<Solution />", "not <Project>")]
    [InlineData("proto", "src/Cafe.Contracts/Protos/orders.proto", "service Orders {\n  rpc Place (A) returns (B);\n",
        "never closed")]
    [InlineData("ef-model", "src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs",
        "modelBuilder.Entity(\"X\", b =>\n{\n b.ToTable(\"x\");\n", "never closed")]
    public void Unparseable_File_ReportsError_Continues(string parser, string relative, string text, string reason)
    {
        var p = ByName(parser);
        var path = Repo + "/" + relative;
        var ex = Assert.Throws<FormatException>(() => p.Parse(new ParseInput(path, text, 1, RepoPath: Repo)));
        Assert.Contains(path, ex.Message, StringComparison.Ordinal);
        Assert.Contains(reason, ex.Message, StringComparison.Ordinal);
        Assert.NotEmpty(Parse(parser, relative).Edges); // the next file reads as before
    }

    // ------------------------------------------------------------------------------------------------ through the Indexer

    /// <summary>A project listing two protos reaches the rpcs of both.</summary>
    [Fact]
    public async Task TwoProtosInOneProject_BothRead()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var setup = new ProjectSetup(OptionsFor(Repo));
        var run = await new Indexer(h.Graph, h.Ubt, [new CsprojParser(setup), new ProtoParser(setup)], [], [], [setup])
            .IndexAsync(
                new IndexRequest([new IndexRoot(Repo, h.Personal)]), ChangeContext.Hub, CancellationToken.None);
        Assert.Empty(run.Errors);
        var reach = await h.Graph.NeighborsAsync(
            new NodeRef(NodeKinds.SolutionProject, Repo + "/src/Cafe.Contracts/Cafe.Contracts.csproj"), 2,
            [EdgeKinds.References, EdgeKinds.Implements], 50, CancellationToken.None);
        Assert.Equal(["cafe.Orders.Find", "cafe.Orders.Place", "cafe.menu.Menu.Find", "cafe.menu.Menu.List"],
            reach.Where(n => string.Equals(n.Node.Ref.Kind, NodeKinds.Rpc, StringComparison.Ordinal)).Select(n => n.Node.Ref.Key[(Repo.Length + 1)..])
                .Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }
}
