using System.Globalization;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     The project parsers over the invented repository under <c>Fixtures/project/repo</c>, then over this repository. The
///     fixture's decision letter is <c>Q</c>, so it adds no citation of this repository's spec. Keys print the fixture as
///     <c>R</c>.
/// </summary>
public sealed partial class ProjectParserTests(ProjectCafeRead cafe) : IClassFixture<ProjectCafeRead>
{
    private const string Contracts = "solution-project:R/src/Cafe.Contracts/Cafe.Contracts.csproj";
    private const string Core = "solution-project:R/src/Cafe.Core/Cafe.Core.csproj";

    // ------------------------------------------------------------------------------------------------ the data model

    private const string Snapshot = "src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs";

    // ------------------------------------------------------------------------------------------------ data model cases

    /// <summary>An EF model snapshot.</summary>
    private const string UbtSnapshot = """
                                       partial class UbtDbContextModelSnapshot
                                       {
                                           protected override void BuildModel(ModelBuilder modelBuilder)
                                           {
                                                   modelBuilder.Entity("Hub.Ubt.Domain.Project", b =>
                                                       {
                                                           b.Property<long>("Id")
                                                               .ValueGeneratedOnAdd()
                                                               .HasColumnType("INTEGER");

                                                           b.Property<string>("Key")
                                                               .IsRequired()
                                                               .HasColumnType("TEXT");

                                                           b.Property<string>("Colour")
                                                               .HasColumnType("TEXT");

                                                           b.HasKey("Id");

                                                           b.HasIndex("Key")
                                                               .IsUnique();

                                                           b.ToTable("ubt_Project", (string)null);
                                                       });

                                                   modelBuilder.Entity("Hub.Ubt.Domain.TaskItem", b =>
                                                       {
                                                           b.Property<long>("Id")
                                                               .ValueGeneratedOnAdd()
                                                               .HasColumnType("INTEGER");

                                                           b.Property<long?>("DueAt")
                                                               .HasColumnType("INTEGER");

                                                           b.Property<string>("ExternalId")
                                                               .HasMaxLength(40)
                                                               .HasColumnType("TEXT");

                                                           b.Property<long>("ProjectId")
                                                               .HasColumnType("INTEGER");

                                                           b.Property<long>("Revision")
                                                               .IsConcurrencyToken()
                                                               .HasColumnType("INTEGER");

                                                           b.Property<string>("Title")
                                                               .IsRequired()
                                                               .HasColumnType("TEXT");

                                                           b.HasKey("Id");

                                                           b.HasIndex("ProjectId");

                                                           b.HasIndex("ExternalId")
                                                               .IsUnique()
                                                               .HasFilter("ExternalId IS NOT NULL");

                                                           b.ToTable("ubt_Task", null, t =>
                                                               {
                                                                   t.HasCheckConstraint("CK_ubt_Task_Title", "length(Title) > 0");
                                                               });
                                                       });

                                                   modelBuilder.Entity("Hub.Ubt.Domain.Orphan", b =>
                                                       {
                                                           b.Property<long>("Id")
                                                               .HasColumnType("INTEGER");
                                                       });

                                                   modelBuilder.Entity("Hub.Ubt.Domain.TaskItem", b =>
                                                       {
                                                           b.HasOne("Hub.Ubt.Domain.Project", null)
                                                               .WithMany()
                                                               .HasForeignKey("ProjectId")
                                                               .OnDelete(DeleteBehavior.Restrict)
                                                               .IsRequired();
                                                       });
                                           }
                                       }
                                       """;

    private const string UbtFts = """"
                                  namespace Hub.Ubt.Persistence;

                                  public static class FtsSchema
                                  {
                                      const string Create = """
                                          CREATE VIRTUAL TABLE IF NOT EXISTS ubt_TaskFts USING fts5(Title, Description,
                                              content='ubt_Task', content_rowid='Id', tokenize='unicode61 remove_diacritics 2')
                                          """;
                                      const string Trigger = """
                                          CREATE TRIGGER ubt_task_fts_ai AFTER INSERT ON ubt_Task BEGIN
                                              INSERT INTO ubt_TaskFts(rowid, Title) VALUES (new.Id, new.Title);
                                          END
                                          """;
                                  }
                                  """";

    private const string UbtMigration = """
                                        public partial class Initial
                                        {
                                            void Up(MigrationBuilder migrationBuilder)
                                            {
                                                migrationBuilder.CreateTable(
                                                    name: "ubt_Project",
                                                    columns: table => new { });
                                                migrationBuilder.CreateTable(
                                                    name: "ubt_Task",
                                                    columns: table => new { });
                                            }
                                        }
                                        """;

    private static readonly string Repo =
        TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "project", "repo"))!;

    internal static readonly ProjectSetup Setup = Read(new ProjectSetup(OptionsFor(Repo)));

    private static ProjectOptions OptionsFor(string repo, string letter = "Q", string spec = "docs/spec.md")
    {
        return new ProjectOptions(
            [repo], ["tests"], "LogEntity", "log_Change", "HookRun",
            letter, spec, "Decisions");
    }

    /// <summary>With the first snapshot taken, as the Indexer does before a run.</summary>
    private static ProjectSetup Read(ProjectSetup setup)
    {
        _ = setup.Refresh();
        return setup;
    }

    internal static ProjectSetup RelativeSetup()
    {
        return Read(new ProjectSetup(OptionsFor(Path.GetRelativePath(Environment.CurrentDirectory, Repo))));
    }

    internal static ProjectSetup BareSetup()
    {
        return Read(new ProjectSetup(new ProjectOptions([Repo], ["tests"])));
    }

    private static IGraphParser[] All(ProjectSetup s)
    {
        return
        [
            new SlnxParser(s), new CsprojParser(s), new ProtoParser(s), new EfModelParser(s), new LogEntitiesParser(s),
            new CliVerbsParser(s),
            new HookVerbsParser(s), new DecisionCitationsParser(s)
        ];
    }

    private static IGraphParser ByName(string name)
    {
        return All(Setup).Single(p => string.Equals(p.Name, name, StringComparison.Ordinal));
    }

    private static string Show(NodeRef r)
    {
        return $"{r.Kind}:{r.Key.Replace(Repo, "R", StringComparison.Ordinal)}";
    }

    private static ParseResult Parse(string parser, string relative)
    {
        var p = ByName(parser);
        var path = Repo + "/" + relative;
        Assert.True(p.Accepts(path), $"{parser} accepts {path}");
        return p.Parse(new ParseInput(path, File.ReadAllText(Path.Combine(Repo, relative)), 1, RepoPath: Repo));
    }

    private static string[] Edges(ParseResult r)
    {
        return
        [
            .. r.Edges.Select(e => $"{Show(e.From)} -{e.Kind}-> {Show(e.To)} @{e.Line}"
                                   + (e.Confidence < 1
                                       ? " x" + e.Confidence.ToString(CultureInfo.InvariantCulture)
                                       : "")).Order(StringComparer.Ordinal)
        ];
    }

    private static string[] Nodes(ParseResult r)
    {
        return
        [
            .. r.Nodes.Select(n =>
                    $"{Show(n.Ref)} '{n.Label.Replace(Repo, "R", StringComparison.Ordinal)}'{(n.IsUnresolved == true ? " unresolved" : "")}")
                .Order(StringComparer.Ordinal)
        ];
    }

    private static void Same(string[] expected, string[] actual)
    {
        Assert.True(expected.Order(StringComparer.Ordinal).SequenceEqual(actual, StringComparer.Ordinal),
            "actual:\n" + string.Join('\n', actual));
    }

    // ------------------------------------------------------------------------------------------------ one fixture per parser

    [Fact]
    public void Slnx_ListsItsProjects_TestsUnderTheTestsFolder()
    {
        Same([
            $"file:R/Cafe.slnx -references-> {Contracts} @3",
            $"file:R/Cafe.slnx -references-> {Core} @4", // a backslash path
            "file:R/Cafe.slnx -references-> solution-project:R/src/Cafe.Menu/Cafe.Menu.csproj @5",
            "file:R/Cafe.slnx -references-> solution-project:R/src/Cafe.Cli/Cafe.Cli.csproj @6",
            "file:R/Cafe.slnx -references-> test-project:R/tests/Cafe.Tests/Cafe.Tests.csproj @9"
        ], Edges(Parse("slnx", "Cafe.slnx")));
    }

    [Fact]
    public void Csproj_ReferencesPackagesAndProtos()
    {
        var contracts = Parse("csproj", "src/Cafe.Contracts/Cafe.Contracts.csproj");
        Same([
            $"{Contracts} -references-> package:Grpc.AspNetCore @3",
            $"{Contracts} -references-> file:R/src/Cafe.Contracts/Protos/orders.proto @6",
            $"{Contracts} -references-> file:R/src/Cafe.Contracts/Protos/menu.proto @7" // every proto it lists
        ], Edges(contracts));
        Assert.Contains($"{Contracts} 'Cafe.Contracts'", Nodes(contracts), StringComparer.Ordinal);
        Same(
            [
                $"{Core} -references-> package:Microsoft.EntityFrameworkCore.Sqlite @3",
                $"{Core} -references-> {Contracts} @6"
            ],
            Edges(Parse("csproj", "src/Cafe.Core/Cafe.Core.csproj")));
        Same(
            [
                $"solution-project:R/src/Cafe.Menu/Cafe.Menu.csproj -references-> {Core} @3"
            ], // build order only is a reference too
            Edges(Parse("csproj", "src/Cafe.Menu/Cafe.Menu.csproj")));
        Same([
            "test-project:R/tests/Cafe.Tests/Cafe.Tests.csproj -references-> package:xunit.v3 @3",
            $"test-project:R/tests/Cafe.Tests/Cafe.Tests.csproj -references-> {Core} @4"
        ], Edges(Parse("csproj", "tests/Cafe.Tests/Cafe.Tests.csproj")));
        Same([
            "file:R/Directory.Packages.props -references-> package:Grpc.AspNetCore @3",
            "file:R/Directory.Packages.props -references-> package:Microsoft.EntityFrameworkCore.Sqlite @4"
        ], Edges(Parse("csproj", "Directory.Packages.props")));
    }

    [Fact]
    public void Proto_RpcsKeyedByPackageAndService()
    {
        var orders = Parse("proto", "src/Cafe.Contracts/Protos/orders.proto");
        Same([ // the commented rpc is none
            "file:R/src/Cafe.Contracts/Protos/orders.proto -implements-> rpc:R@cafe.Orders.Place @6",
            "file:R/src/Cafe.Contracts/Protos/orders.proto -implements-> rpc:R@cafe.Orders.Find @8"
        ], Edges(orders));
        Assert.Contains("rpc:R@cafe.Orders.Find 'Orders.Find'", Nodes(orders), StringComparer.Ordinal);
        Same([
            "file:R/src/Cafe.Contracts/Protos/menu.proto -implements-> rpc:R@cafe.menu.Menu.List @5",
            "file:R/src/Cafe.Contracts/Protos/menu.proto -implements-> rpc:R@cafe.menu.Menu.Find @6" // Find of another service: its own node
        ], Edges(Parse("proto", "src/Cafe.Contracts/Protos/menu.proto")));
    }

    [Fact]
    public void EfModel_SnapshotWhenThereIsOne_ElseTheContextSaysNoMigrationYet()
    {
        var snapshot = Parse("ef-model", "src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs");
        Same([ // a brace inside a string closes no block; the second block of Order adds no table
            "file:R/src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs -implements-> table:R@ord_Order @16",
            "file:R/src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs -implements-> table:R@log_Change @22",
            "file:R/src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs -implements-> table:R@ord_Customer @50",
            "file:R/src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs -implements-> table:R@ord_Line @80",
            "table:R@ord_Line -references-> table:R@ord_Order @88", // the data model's references
            "table:R@ord_Line -references-> table:R@ord_Customer @94",
            "table:R@ord_Line -references-> table:R@menu_Drink @67"
        ], Edges(snapshot));
        Assert.Contains("table:R@ord_Order 'ord_Order'", Nodes(snapshot), StringComparer.Ordinal);
        Same(
            [
                "file:R/src/Cafe.Core/Data/CafeDbContext.cs -references-> file:R/src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs @6"
            ],
            Edges(Parse("ef-model", "src/Cafe.Core/Data/CafeDbContext.cs"))); // the snapshot holds the model
        var menu = Parse("ef-model", "src/Cafe.Menu/MenuDbContext.cs");
        Same([ // the commented Ghost is none
            "file:R/src/Cafe.Menu/MenuDbContext.cs -implements-> table:R@menu_Drink @16",
            "file:R/src/Cafe.Menu/MenuDbContext.cs -implements-> table:R@entity:Price @8"
        ], Edges(menu));
        Same([
            "table:R@entity:Price 'Price (table name not derived: no ToTable and no migration yet)' unresolved",
            "table:R@menu_Drink 'menu_Drink (no migration yet)'"
        ], Nodes(menu));
        Same(["file:R/src/Cafe.Core/Search/Fts.cs -implements-> table:R@ord_Fts @5"],
            Edges(Parse("ef-model", "src/Cafe.Core/Search/Fts.cs")));
        Assert.Empty(Parse("ef-model", "tests/Cafe.Tests/FakeContext.cs").Edges); // a test's context
        Assert.Empty(Parse("ef-model", "spikes/Old/OldContext.cs").Edges); // a project the solution does not list
        Assert.Empty(Parse("ef-model", "src/Cafe.Core/Data/Migrations/20260101000000_Initial.Designer.cs").Edges);
    }

    /// <summary>The attribute JSON the parse gives <paramref name="node" /> (as <see cref="Show" /> prints it), and its line.</summary>
    private static (string Json, int? Line) AttrOf(ParseResult r, string node)
    {
        Assert.NotNull(r.Attrs);
        var a = Assert.Single(r.Attrs, a => string.Equals(Show(a.Node), node, StringComparison.Ordinal));
        return (a.Json, a.Line);
    }

    private static string? RefsOf(ParseResult r, string from, string to)
    {
        return Assert.Single(r.Edges, e => string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal) && string.Equals(Show(e.From), from, StringComparison.Ordinal) && string.Equals(Show(e.To), to, StringComparison.Ordinal))
            .Attrs;
    }

    private static void SameJson(string expected, string? actual)
    {
        Assert.Equal(AttrJson.Canonical(expected), actual);
    }
}
