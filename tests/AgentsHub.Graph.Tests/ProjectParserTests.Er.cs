using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Graph.Tests;

/// <summary>The data model parsers over the cafe: tables, keys, indexes, references, modules.</summary>
public sealed partial class ProjectParserTests
{
    [Fact]
    public void Er_ColumnsKeysIndexes_FromTheSnapshot()
    {
        var r = Parse("ef-model", Snapshot);
        // a column without HasColumnType is typed by its CLR type; the key first, then the foreign keys, then the rest, each by name
        SameJson("""
                 {"module":"Cafe.Core","prefix":"ord_","migration":"20260101000000_Initial","checks":[],"indexes":[],
                  "columns":[{"name":"Id","type":"long","key":"pk","nullable":false},{"name":"Note","type":"string","nullable":true}]}
                 """, AttrOf(r, "table:R@ord_Order").Json);
        Assert.Equal(16, AttrOf(r, "table:R@ord_Order").Line);
        SameJson("""
                 {"module":"Cafe.Core","prefix":"ord_","migration":"20260101000000_Initial","checks":[],
                  "indexes":[{"columns":["Email"],"unique":true,"filter":"Email IS NOT NULL"}],
                  "columns":[{"name":"Id","type":"INTEGER","key":"pk","nullable":false},{"name":"Email","type":"TEXT","nullable":true},
                             {"name":"Name","type":"TEXT","nullable":false}]}
                 """,
            AttrOf(r, "table:R@ord_Customer")
                .Json); // a string is nullable unless required; the first migration that created it
        SameJson("""
                 {"module":"Cafe.Core","prefix":"ord_","migration":"20260201000000_Lines","checks":[{"name":"CK_ord_Line_Qty","sql":"Qty > 0"}],
                  "indexes":[{"columns":["OrderId"],"unique":false}],
                  "columns":[{"name":"Id","type":"INTEGER","key":"pk","nullable":false},
                             {"name":"CustomerId","type":"INTEGER","key":"fk","nullable":false},{"name":"GiftOrderId","type":"INTEGER","key":"fk","nullable":true},
                             {"name":"OrderId","type":"INTEGER","key":"fk","nullable":false},
                             {"name":"DrinkId","type":"INTEGER","nullable":false},{"name":"ExternalId","type":"INTEGER","nullable":false},
                             {"name":"Qty","type":"INTEGER","nullable":false}]}
                 """, AttrOf(r, "table:R@ord_Line").Json); // the second block of Line (its relationships) is merged in
        SameJson(
            """{"module":"Cafe.Core","prefix":"log_","migration":"20260101000000_Initial","checks":[],"indexes":[],"columns":[{"name":"Id","type":"long","nullable":false}]}""",
            AttrOf(r, "table:R@log_Change").Json); // no HasKey: no key column
        // a virtual table outside the EF model: its indexed columns, nothing derived about their types
        SameJson(
            """{"module":"Cafe.Core","prefix":"ord_","migration":null,"checks":[],"indexes":[],"columns":[{"name":"drink","type":"","nullable":null}]}""",
            AttrOf(Parse("ef-model", "src/Cafe.Core/Search/Fts.cs"), "table:R@ord_Fts").Json);
    }

    [Fact]
    public void Er_ForeignKey_IsAReference_WithItsColumn()
    {
        var r = Parse("ef-model", Snapshot);
        SameJson("""{"refs":[{"column":"CustomerId","soft":false}]}""",
            RefsOf(r, "table:R@ord_Line", "table:R@ord_Customer"));
        Assert.Equal(94,
            r.Edges.Single(e => string.Equals(Show(e.To), "table:R@ord_Customer", StringComparison.Ordinal) && string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal)).Line);
        // a relationship without a foreign key (Order -> LogRow) is no reference; nothing references the referenced tables back
        Assert.DoesNotContain(r.Edges, e => string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal) && !string.Equals(Show(e.From), "table:R@ord_Line", StringComparison.Ordinal));
    }

    [Fact]
    public void Er_TwoForeignKeysToOneTable_OneEdgeTwoRefs()
    {
        var r = Parse("ef-model", Snapshot);
        SameJson("""{"refs":[{"column":"OrderId","soft":false},{"column":"GiftOrderId","soft":false}]}""",
            RefsOf(r, "table:R@ord_Line", "table:R@ord_Order"));
        Assert.Equal(88,
            r.Edges.Single(e => string.Equals(Show(e.To), "table:R@ord_Order", StringComparison.Ordinal) && string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal))
                .Line); // the first one's line
    }

    [Fact]
    public void Er_SoftReference_Marked()
    {
        var r = Parse("ef-model", Snapshot);
        // DrinkId names the key of Drink, an entity of the menu's context (another module, another file) with no constraint: a soft
        // reference; ExternalId names no entity, OrderId is a foreign key already - neither is soft
        SameJson("""{"refs":[{"column":"DrinkId","soft":true}]}""",
            RefsOf(r, "table:R@ord_Line", "table:R@menu_Drink"));
        Assert.Equal(67, r.Edges.Single(e => string.Equals(Show(e.To), "table:R@menu_Drink", StringComparison.Ordinal)).Line);
        Assert.Contains("table:R@menu_Drink 'menu_Drink (no migration yet)'",
            Nodes(r), StringComparer.Ordinal); // labelled as the catalog labels it
        Assert.Equal(3, r.Edges.Count(e => string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal)));
    }

    [Fact]
    public void Er_TableCount_EqualsSnapshotToTables()
    {
        var text = File.ReadAllText(Path.Combine(Repo, Snapshot));
        var named = Regex.Matches(text, @"\bToTable\(""(?<table>\w+)""", RegexOptions.NonBacktracking).Select(m => "table:R@" + m.Groups["table"].Value).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToList();
        Assert.Equal(4, named.Count);
        var r = Parse("ef-model", Snapshot);
        Assert.Equal(named, r.Attrs!.Select(a => Show(a.Node)).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(named,
            r.Edges.Where(e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal)).Select(e => Show(e.To)).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public void ParseSnapshot_ColumnsWithTypeAndNullability_KeyIndexesUniquePartial_ChecksForeignKeys()
    {
        var entities = EfModelParser.ParseSnapshot(UbtSnapshot, "UbtDbContextModelSnapshot.cs");
        Assert.Equal(new[] { "ubt_Project", "ubt_Task", null }, entities.Select(e => e.Table), StringComparer.Ordinal);
        var (project, task) = (entities[0], entities[1]);
        Assert.Equal(new[] { "Id" }, project.Key, StringComparer.Ordinal);

        static EfModelParser.ErColumn Col(EfModelParser.ErEntity e, string n)
        {
            return e.Columns.Single(c => string.Equals(c.Name, n, StringComparison.Ordinal));
        }

        Assert.Equal(new bool?[] { false, true },
            new[]
            {
                Col(project, "Key").Nullable, Col(project, "Colour").Nullable
            }); // a string is nullable unless required
        Assert.Equal((true, "long?", false),
            (Col(task, "DueAt").Nullable!.Value, Col(task, "DueAt").Clr, Col(task, "ProjectId").Nullable!.Value));
        Assert.True(Col(task, "Id").Generated);
        Assert.True(Col(task, "Revision").Concurrency);
        Assert.Equal(40, Col(task, "ExternalId").MaxLength);
        Assert.Equal(new[] { "ProjectId|False|", "ExternalId|True|ExternalId IS NOT NULL" },
            task.Indexes.Select(i => $"{string.Join(',', i.Columns)}|{i.Unique}|{i.Filter}"), StringComparer.Ordinal);
        Assert.Equal(new[] { new EfModelParser.ErCheck("CK_ubt_Task_Title", "length(Title) > 0") }, task.Checks);
        var fk = Assert.Single(task.Fks); // the relationship block of the same entity is merged in
        Assert.Equal(new[] { "ProjectId" }, fk.Columns);
        Assert.Equal(("Hub.Ubt.Domain.Project", "Restrict", true), (fk.Principal, fk.OnDelete, fk.Required));
        Assert.True(Col(task, "Title").Line > task.Line);
    }

    [Fact]
    public void ParseSnapshot_AStringColumnOfTheKeyIsNotNull_ThoughEfWritesNoIsRequired()
    {
        var text = string.Join('\n', "    [DbContext(typeof(EmbDbContext))]",
            "    partial class EmbDbContextModelSnapshot : ModelSnapshot", "    {",
            "        protected override void BuildModel(ModelBuilder modelBuilder)", "        {",
            "            modelBuilder.Entity(\"N.Embedding\", b =>", "                {",
            "                    b.Property<long>(\"FactId\")", "                        .HasColumnType(\"INTEGER\");",
            "",
            "                    b.Property<string>(\"Model\")", "                        .HasColumnType(\"TEXT\");",
            "",
            "                    b.Property<string>(\"Note\")", "                        .HasColumnType(\"TEXT\");", "",
            "                    b.HasKey(\"FactId\", \"Model\");", "",
            "                    b.ToTable(\"x_Embedding\", (string)null);", "                });", "        }",
            "    }", "");
        var e = Assert.Single(EfModelParser.ParseSnapshot(text, "EmbDbContextModelSnapshot.cs"));
        Assert.Equal(new[] { "FactId:False", "Model:False", "Note:True" },
            e.Columns.Select(c => $"{c.Name}:{c.Nullable}"), StringComparer.Ordinal);
    }

    [Fact]
    public void ParseFts_AVirtualTable_ItsIndexedColumns_ItsContentTable()
    {
        var f = Assert.Single(EfModelParser.ParseFts(UbtFts));
        Assert.Equal(("ubt_TaskFts", "fts5", "ubt_Task"), (f.Table, f.Module, f.Content));
        Assert.Equal(new[] { "Title", "Description" }, f.Columns);
        Assert.Equal(new[] { "ubt_Project", "ubt_Task" }, EfModelParser.MigrationTables(UbtMigration));
    }

    [Fact]
    public void TheView_OneBoxPerTable_ColumnsAndIndexesAsRows_AForeignKeyAsAnEdgeToTheKeyItReferences()
    {
        var b = new RepoFacts.Builder();
        foreach (var t in EfModelParser.MigrationTables(UbtMigration))
            b.TableMigrations.TryAdd(t, "20261006032851_Initial");
        var file = new NodeRef(NodeKinds.File, "R/src/Hub.Ubt/Migrations/UbtDbContextModelSnapshot.cs");
        var r = EfModelParser.SnapshotResult(UbtSnapshot, "R/src/Hub.Ubt/Migrations/UbtDbContextModelSnapshot.cs", file,
            "R", new RepoFacts("R", b));
        // one box per table: the entity without a table is no box (an unresolved node, as before)
        Assert.Equal(new[] { "table:R@ubt_Project", "table:R@ubt_Task" },
            r.Attrs!.Select(a => Show(a.Node)).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        SameJson("""
                 {"module":null,"prefix":"ubt_","migration":"20261006032851_Initial","checks":[{"name":"CK_ubt_Task_Title","sql":"length(Title) > 0"}],
                  "indexes":[{"columns":["ProjectId"],"unique":false},{"columns":["ExternalId"],"unique":true,"filter":"ExternalId IS NOT NULL"}],
                  "columns":[{"name":"Id","type":"INTEGER","key":"pk","nullable":false},{"name":"ProjectId","type":"INTEGER","key":"fk","nullable":false},
                             {"name":"DueAt","type":"INTEGER","nullable":true},{"name":"ExternalId","type":"TEXT","nullable":true},
                             {"name":"Revision","type":"INTEGER","nullable":false},{"name":"Title","type":"TEXT","nullable":false}]}
                 """, AttrOf(r, "table:R@ubt_Task").Json);
        var fk = Assert.Single(r.Edges, e => string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal));
        Assert.Equal(("table:R@ubt_Task", "table:R@ubt_Project"), (Show(fk.From), Show(fk.To)));
        SameJson("""{"refs":[{"column":"ProjectId","soft":false}]}""", fk.Attrs);
        Assert.Contains(r.Edges,
            e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal) && string.Equals(Show(e.To), "table:R@entity:Orphan", StringComparison.Ordinal)); // counted, not drawn
    }

    [Fact]
    public void TablesOfSeveralModulePrefixes_GetABandEach_FourTablesHighAtMost()
    {
        static string Snap(int i, string table)
        {
            return
                $"modelBuilder.Entity(\"X.E{i}\", b =>\n{{\n    b.Property<long>(\"Id\").HasColumnType(\"INTEGER\");\n    b.HasKey(\"Id\");\n    b.ToTable(\"{table}\", (string)null);\n}});\n";
        }

        var text = string.Join('\n',
            new[] { "a_One", "a_Two", "a_Three", "a_Four", "a_Five", "b_One", "plain" }.Select((t, i) => Snap(i, t)));
        var r = EfModelParser.SnapshotResult(text, "s.cs", new NodeRef(NodeKinds.File, "s.cs"), null, RepoFacts.Empty);
        // the prefix is the table name's (the bands themselves are the web's layout)
        Assert.Equal(
            new[] { "(none):plain", "a_:a_Five", "a_:a_Four", "a_:a_One", "a_:a_Three", "a_:a_Two", "b_:b_One" },
            r.Attrs!.Select(a =>
                    $"{JsonElement.Parse(a.Json).GetProperty("prefix").GetString()}:{a.Node.Key}")
                .Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal("sess_", EfModelParser.PrefixOf("sess_Session"));
    }

    /// <summary>A table's module is the project declaring its entity class, else the snapshot's project.</summary>
    [Fact]
    public void Er_Module_IsTheProjectDeclaringTheEntity_ThePrefixApart()
    {
        var b = new RepoFacts.Builder();
        b.Projects.Add(new RepoProject("R/src/AgentsHub.Core/AgentsHub.Core.csproj", "R/src/AgentsHub.Core",
            "AgentsHub.Core", null));
        b.ProjectDirs.Add("R/src/AgentsHub.Core");
        b.EntityProjects["AgentsHub.Memory.Domain.Fact"] = "AgentsHub.Memory";
        const string text = """
                            modelBuilder.Entity("AgentsHub.Memory.Domain.Fact", b =>
                                {
                                    b.Property<long>("Id").HasColumnType("INTEGER");
                                    b.HasKey("Id");
                                    b.ToTable("mem_Fact", (string)null);
                                });
                            modelBuilder.Entity("AgentsHub.Core.Gone", b =>
                                {
                                    b.Property<long>("Id").HasColumnType("INTEGER");
                                    b.HasKey("Id");
                                    b.ToTable("core_Gone", (string)null);
                                });
                            """;
        const string path = "R/src/AgentsHub.Core/Migrations/HubDbContextModelSnapshot.cs";
        var r = EfModelParser.SnapshotResult(text, path, new NodeRef(NodeKinds.File, path), "R", new RepoFacts("R", b));

        string? Field(string node, string name)
        {
            using var doc = JsonDocument.Parse(AttrOf(r, node).Json);
            return doc.RootElement.TryGetProperty(name, out var v) ? v.GetString() : null;
        }

        Assert.Equal(("AgentsHub.Memory", "mem_"),
            (Field("table:R@mem_Fact", "module"), Field("table:R@mem_Fact", "prefix")));
        Assert.Equal(("AgentsHub.Core", "core_"),
            (Field("table:R@core_Gone", "module"), Field("table:R@core_Gone", "prefix")));
        // the catalog resolves an entity class the code declares, by its namespace and name, to its project; one it does not declare is absent
        var facts = Setup.Catalog.For(Repo);
        Assert.Equal("Cafe.Core", facts.EntityProjects.GetValueOrDefault("Cafe.Core.Domain.Order"));
        Assert.False(facts.EntityProjects.ContainsKey("Cafe.Core.Domain.Customer"));
    }

    /// <summary>
    ///     Columns after the keys are in JavaScript's <c>localeCompare</c> order, never ordinal
    ///     (<c>_Raw ab Ab Email ETag name0 Name1</c>).
    /// </summary>
    [Fact]
    public void Er_ColumnOrder_AsLocaleCompare_NotOrdinal()
    {
        var props = string.Concat(new[] { "Name1", "ETag", "Ab", "Email", "name0", "_Raw", "ab", "Id" }
            .Select(p => $"        b.Property<long>(\"{p}\").HasColumnType(\"INTEGER\");\n"));
        var text =
            $"modelBuilder.Entity(\"X.T\", b =>\n    {{\n{props}        b.HasKey(\"Id\");\n        b.ToTable(\"t_T\", (string)null);\n    }});\n";
        var r = EfModelParser.SnapshotResult(text, "s.cs", new NodeRef(NodeKinds.File, "s.cs"), null, RepoFacts.Empty);
        using var doc = JsonDocument.Parse(Assert.Single(r.Attrs!).Json);
        Assert.Equal(new[] { "Id", "_Raw", "ab", "Ab", "Email", "ETag", "name0", "Name1" },
            doc.RootElement.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("name").GetString()), StringComparer.Ordinal);
    }

    /// <summary>A column with a foreign key is no soft reference, whatever entity its name suggests.</summary>
    [Fact]
    public void Er_SoftReference_NotOnAForeignKeyColumn()
    {
        const string text = """
                            modelBuilder.Entity("X.Customer", b => { b.Property<long>("Id"); b.HasKey("Id"); b.ToTable("t_Customer"); });
                            modelBuilder.Entity("X.Order", b => { b.Property<long>("Id"); b.HasKey("Id"); b.ToTable("t_Order"); });
                            modelBuilder.Entity("X.Line", b =>
                                {
                                    b.Property<long>("Id");
                                    b.Property<long>("CustomerId");
                                    b.HasKey("Id");
                                    b.ToTable("t_Line");
                                });
                            modelBuilder.Entity("X.Line", b =>
                                {
                                    b.HasOne("X.Order", null).WithMany().HasForeignKey("CustomerId");
                                });
                            """;
        var r = EfModelParser.SnapshotResult(text, "s.cs", new NodeRef(NodeKinds.File, "s.cs"), null, RepoFacts.Empty);
        var refs = r.Edges.Where(e => string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "table:t_Line -> table:t_Order" }, refs.Select(e => $"{e.From} -> {e.To}"), StringComparer.Ordinal);
        SameJson("""{"refs":[{"column":"CustomerId","soft":false}]}""", refs[0].Attrs);
    }

    /// <summary>A foreign key of a table to its own key is an edge to itself; the store takes it.</summary>
    [Fact]
    public async Task Er_SelfReference_IsAnEdgeToItself_TheStoreTakesIt()
    {
        const string text = """
                            modelBuilder.Entity("M.Fact", b =>
                                {
                                    b.Property<long>("Id").HasColumnType("INTEGER");
                                    b.Property<long?>("MergedIntoId").HasColumnType("INTEGER");
                                    b.Property<long?>("SupersedesId").HasColumnType("INTEGER");
                                    b.Property<long?>("FactId").HasColumnType("INTEGER");
                                    b.HasKey("Id");
                                    b.ToTable("mem_Fact", (string)null);
                                });
                            modelBuilder.Entity("M.Fact", b =>
                                {
                                    b.HasOne("M.Fact", null).WithMany().HasForeignKey("MergedIntoId");
                                    b.HasOne("M.Fact", null).WithMany().HasForeignKey("SupersedesId");
                                });
                            """;
        var file = new NodeRef(NodeKinds.File, "R/m.cs");
        var r = EfModelParser.SnapshotResult(text, "R/m.cs", file, "R", RepoFacts.Empty);
        // FactId names the table's own entity: no soft reference to itself
        SameJson("""{"refs":[{"column":"MergedIntoId","soft":false},{"column":"SupersedesId","soft":false}]}""",
            RefsOf(r, "table:R@mem_Fact", "table:R@mem_Fact"));
        Assert.Equal(1, r.Edges.Count(e => string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal)));
        await using var h = await GraphTestHost.CreateAsync();
        var diff = await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:ef-model", "R/m.cs", r.Edges, r.Nodes, r.Attrs,
            ChangeContext.Hub, CancellationToken.None);
        Assert.Equal((2, 0), (diff.Added, diff.Removed)); // the implements edge and the reference to itself
    }

    [Fact]
    public void LogEntities_TheEntitysTableWritesTheChangeLog()
    {
        var r = Parse("log-entities", "src/Cafe.Core/Domain/Order.cs");
        Same([
            "table:R@ord_Order -references-> table:R@log_Change @3",
            "table:R@entity:Receipt -references-> table:R@log_Change @9" // no context maps it: not guessed
        ], Edges(r));
        Assert.Contains("table:R@entity:Receipt 'Receipt (table name not derived: no context maps it)' unresolved",
            Nodes(r), StringComparer.Ordinal);
    }
}
