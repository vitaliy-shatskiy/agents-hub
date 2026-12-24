using System.Text.Json;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>The context reader: a table read from a context says so in its <c>status</c> attribute.</summary>
public sealed partial class ProjectParserTests
{
    // ------------------------------------------------------------------------------------------------ a module whose context has no snapshot

    private static readonly Dictionary<string, string> Sched = new(StringComparer.Ordinal)
    {
        ["Sched.slnx"] = "<Solution>\n<Project Path=\"src/Hub.Sched/Hub.Sched.csproj\" />\n</Solution>\n",
        ["Directory.Build.props"] =
            "<Project>\n  <PropertyGroup>\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>\n",
        ["src/Hub.Sched/Hub.Sched.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk\">\n</Project>\n",
        ["src/Hub.Sched/Persistence/SchedDbContext.cs"] = string.Join('\n',
            "using Hub.Sched.Domain;", "", "namespace Hub.Sched.Persistence;", "",
            "public sealed class SchedDbContext(DbContextOptions<SchedDbContext> options) : DbContext(options)", "{",
            "    public DbSet<Job> Jobs => Set<Job>();", "    public DbSet<Run> Runs => Set<Run>();",
            "    public DbSet<Note> Notes => Set<Note>();", "",
            "    protected override void OnModelCreating(ModelBuilder modelBuilder)", "    {",
            "        modelBuilder.Entity<Job>().ToTable(\"sched_Job\");",
            "        modelBuilder.Entity<Job>().HasIndex(x => x.Name).IsUnique();",
            "        modelBuilder.Entity<Run>(e =>", "        {",
            "            e.ToTable(\"sched_Run\", t => t.HasCheckConstraint(\"CK_sched_Run_Outcome\", \"length(Outcome) > 0\"));",
            "            e.HasKey(x => new { x.JobId, x.At });",
            "            e.HasIndex(x => new { x.JobId, x.Outcome }).HasFilter(\"Outcome IS NOT NULL\").HasDatabaseName(\"IX_sched_Run_Outcome\");",
            "            e.Property(x => x.Outcome).HasColumnName(\"Result\").HasMaxLength(200);",
            "            e.HasOne<Job>().WithMany(x => x.Runs).HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);",
            "        });", "    }", "}", ""),
        ["src/Hub.Sched/Domain/Job.cs"] =
            "namespace Hub.Sched.Domain;\n\npublic sealed class Job : Stamped, ILogged\n{\n    public long Id { get; set; }\n    public string Name { get; set; } = \"\";\n"
            + "    public string? ArgsJson { get; set; }\n    public bool Enabled { get; set; } = true;\n    public DateTimeOffset? LastRunAt { get; set; }\n    [NotMapped]\n    public string Scratch { get; set; } = \"\";\n"
            + "    public string Display => Name;\n    public List<Run> Runs { get; set; } = [];\n    public static int Count { get; set; }\n}\n\npublic abstract class Stamped\n{\n    public long Revision { get; set; }\n}\n",
        ["src/Hub.Sched/Domain/Run.cs"] =
            "namespace Hub.Sched.Domain;\n\npublic sealed class Run\n{\n    public long JobId { get; set; }\n    public DateTimeOffset At { get; set; }\n    public string? Outcome { get; set; }\n"
            + "    public Job Job { get; set; } = null!;\n}\n",
        ["src/Hub.Sched/Domain/Note.cs"] =
            "namespace Hub.Sched.Domain;\n\npublic sealed class Note\n{\n    public long Id { get; set; }\n    public string Text { get; set; } = \"\";\n}\n"
    };

    private static List<EfModelParser.ContextRead> ReadModel(string ctx, Dictionary<string, string> files,
        bool? nullable)
    {
        return EfModelParser.ReadContext(ctx, "Ctx.cs",
            CSharpIndex.Build(files.Select(f => new CsSource(f.Key, f.Value, "P"))), "P", nullable);
    }

    private static string CtxOf(string body)
    {
        return
            $"public sealed class Ctx(DbContextOptions<Ctx> o) : DbContext(o)\n{{\n    protected override void OnModelCreating(ModelBuilder mb)\n    {{\n{body}\n    }}\n}}\n";
    }

    private static string[] Cols(EfModelParser.ErEntity e)
    {
        return [.. e.Columns.Select(c => $"{c.Name}:{NullableText(c.Nullable)}")];
    }

    private static string NullableText(bool? nullable)
    {
        return nullable switch { true => "true", false => "false", null => "null" };
    }

    [Fact]
    public void ContextReader_ABodyLessRecord_ItsPositionalParametersAreItsColumns_NoneOfTheTypeAfterIt()
    {
        var r = ReadModel(CtxOf("        mb.Entity<Tag>().ToTable(\"t_Tag\");"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Tag.cs"] =
                    "namespace N;\n\npublic sealed record Tag(long Id, string Name);\n\npublic class Other\n{\n    public long Secret { get; set; }\n}\n"
            }, true);
        // EF maps a record's positional parameters (log_Change and sys_Idempotency of this repository are such records)
        Assert.Equal(["Id:false", "Name:false"], Cols(r[0].Entity));
        Assert.DoesNotContain(r[0].NotDerived,
            x => x.Contains("no public read-write property", StringComparison.Ordinal));
    }

    [Fact]
    public void
        ContextReader_ValueTypesAreNeverNull_AStringIsNullWhenNullableReferenceTypesAreOff_AndNotDerivedWhenUnknown()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["E.cs"] =
                "namespace N;\n\npublic enum Kind { A }\n\npublic class E\n{\n    public long Id { get; set; }\n    public int Count { get; set; }\n    public Kind Kind { get; set; }\n"
                + "    public string Name { get; set; }\n    public DateTimeOffset At { get; set; }\n}\n"
        };
        var ctx = CtxOf("        mb.Entity<E>().ToTable(\"t_E\");");
        Assert.Equal(["Id:false", "Count:false", "Kind:false", "Name:null", "At:null"],
            Cols(ReadModel(ctx, files, null)[0].Entity));
        Assert.Equal(["Id:false", "Count:false", "Kind:false", "Name:true", "At:null"],
            Cols(ReadModel(ctx, files, false)[0].Entity));
        Assert.Equal(["Id:false", "Count:false", "Kind:false", "Name:false", "At:false"],
            Cols(ReadModel(ctx, files, true)[0].Entity));
    }

    [Fact]
    public void ContextReader_KeyOnTheLineOfTheProperty_AccessorBodies_APartialClassInTwoFiles()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["J1.cs"] =
                "namespace N;\n\npublic partial class Job\n{\n    [Key] public long Code { get; set; }\n    string _n = \"\";\n    public string Name { get => _n; set => _n = value; }\n}\n",
            ["J2.cs"] = "namespace N;\n\npublic partial class Job\n{\n    public bool Enabled { get; init; }\n}\n"
        };
        var e = ReadModel(CtxOf("        mb.Entity<Job>().ToTable(\"t_Job\");"), files, true)[0].Entity;
        Assert.Equal(["Code", "Name", "Enabled"], e.Columns.Select(c => c.Name), StringComparer.Ordinal);
        Assert.Equal(["Code"], e.Key);
    }

    [Fact]
    public void ContextReader_WhereAForeignKeyLies_HasManyHasForeignKeyDependent_OwnedTypesAndAnUnreadBaseAreSaid()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["M.cs"] =
                "namespace N;\n\npublic class Job : IdentityThing\n{\n    public long Id { get; set; }\n    public List<Run> Runs { get; set; } = [];\n    public Address Address { get; set; } = new();\n}\n\n"
                + "public class Run\n{\n    public long Id { get; set; }\n    public long JobId { get; set; }\n    public Job Job { get; set; } = null!;\n}\n\npublic class A\n{\n    public long Id { get; set; }\n"
                + "    public B B { get; set; } = null!;\n}\n\npublic class B\n{\n    public long Id { get; set; }\n}\n\npublic class Address\n{\n    public string Street { get; set; } = \"\";\n}\n"
        };
        var ctx = CtxOf(string.Join('\n',
            "        mb.Entity<Job>(e => { e.ToTable(\"t_Job\"); e.HasMany(j => j.Runs).WithOne(r => r.Job).HasForeignKey(r => r.JobId).OnDelete(DeleteBehavior.Cascade); e.OwnsOne(j => j.Address); });",
            "        mb.Entity<Run>().ToTable(\"t_Run\");", "        mb.Entity<A>().ToTable(\"t_A\");",
            "        mb.Entity<A>().HasOne(a => a.B).WithOne().HasForeignKey<B>(b => b.Id);",
            "        mb.Entity<B>().ToTable(\"t_B\");"));
        var r = ReadModel(ctx, files, true);

        EfModelParser.ContextRead By(string n)
        {
            return r.Single(x => string.Equals(x.Entity.Cls, n, StringComparison.Ordinal));
        }

        Assert.Equal(["JobId -> N.Job Cascade"],
            By("Run").Entity.Fks
                .Select(f =>
                    $"{string.Join(',', f.Columns)} -> {f.Principal} {f.OnDelete}"), StringComparer.Ordinal); // HasMany: the key on the other
        Assert.Empty(By("Job").Entity.Fks);
        Assert.Equal(["Id -> N.A"],
            By("B").Entity.Fks
                .Select(f => $"{string.Join(',', f.Columns)} -> {f.Principal}"), StringComparer.Ordinal); // HasForeignKey<B>: the key on B
        Assert.Empty(By("A").Entity.Fks);
        Assert.Equal(["Id"], By("Job").Entity.Columns.Select(c => c.Name), StringComparer.Ordinal); // an owned type is no column
        Assert.Contains(By("Job").NotDerived, x => x.StartsWith("an owned type at Ctx.cs:", StringComparison.Ordinal));
        Assert.Contains(By("Job").NotDerived,
            x => x.StartsWith("property Address: its type Address is a class of the code", StringComparison.Ordinal));
        Assert.Contains(By("Job").NotDerived,
            x => x.Contains("IdentityThing, if it is a class: IdentityThing is not in the code",
                StringComparison.Ordinal));
    }

    /// <summary>The Sched files in a temp repository; a null override leaves a file out.</summary>
    private static void WithSched(Dictionary<string, string?> overrides, Action<ParseResult, string> check)
    {
        var root = Directory.CreateTempSubdirectory("aghub-sched-").FullName;
        try
        {
            foreach (var (rel, text) in Sched.Select(p => (p.Key, (string?)p.Value))
                         .Concat(overrides.Select(p => (p.Key, p.Value))).GroupBy(p => p.Item1, StringComparer.Ordinal).Select(g => g.Last()))
            {
                if (text is null)
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, rel))!);
                File.WriteAllText(Path.Combine(root, rel), text);
            }

            var repo = TextRefScan.NormalizePath(root)!;
            var setup = Read(new ProjectSetup(OptionsFor(repo)));
            var path = repo + "/src/Hub.Sched/Persistence/SchedDbContext.cs";
            check(
                new EfModelParser(setup).Parse(new ParseInput(path, File.ReadAllText(path), 1, RepoPath: repo)), repo);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    private static JsonElement SchedAttr(ParseResult r, string table)
    {
        return JsonElement.Parse(r.Attrs!.Single(a => a.Node.Key.EndsWith("@" + table, StringComparison.Ordinal)).Json);
    }

    private static string[] ColumnsOf(JsonElement a)
    {
        return
        [
            .. a.GetProperty("columns").EnumerateArray().Select(c => string.Join(":", c.GetProperty("name").GetString(),
                c.GetProperty("type").GetString(), c.TryGetProperty("key", out var k) ? k.GetString() : "",
                NullableJson(c.GetProperty("nullable"))))
        ];
    }

    private static string NullableJson(JsonElement nullable)
    {
        if (nullable.ValueKind == JsonValueKind.Null)
            return "null";
        return nullable.GetBoolean() ? "True" : "False";
    }

    [Fact]
    public void Parse_AVirtualTableNamedOnlyInAComment_IsNoTable_OneInAString_IsATable()
    {
        const string context = "src/Hub.Sched/Persistence/SchedDbContext.cs";
        // a parser's own doc comment once named "t USING m" a table of the data model
        var text =
            Sched
                [context] + "\n/// <summary>A <c>CREATE VIRTUAL TABLE t USING m</c> is read.</summary>\n// CREATE VIRTUAL TABLE c_Line USING fts5(Text)\n"
                          + "/* CREATE VIRTUAL TABLE c_Block USING fts5(Text) */\n"
                          + "public static class SchedFts { public const string Sql = \"CREATE VIRTUAL TABLE IF NOT EXISTS sched_JobFts USING fts5(Name, content='sched_Job')\"; }\n";
        WithSched(new Dictionary<string, string?>(StringComparer.Ordinal) { [context] = text }, (r, _) =>
        {
            var tables = r.Nodes.Where(n => string.Equals(n.Ref.Kind, NodeKinds.Table, StringComparison.Ordinal))
                .Select(n => n.Ref.Key[(n.Ref.Key.LastIndexOf('@') + 1)..]).ToList();
            Assert.Contains("sched_JobFts", tables, StringComparer.Ordinal);
            Assert.DoesNotContain("t", tables, StringComparer.Ordinal);
            Assert.DoesNotContain("c_Line", tables, StringComparer.Ordinal);
            Assert.DoesNotContain("c_Block", tables, StringComparer.Ordinal);
            Assert.Equal(["Name"], ColumnsOf(SchedAttr(r, "sched_JobFts")).Select(c => c.Split(':')[0]), StringComparer.Ordinal);
        });
    }

    [Fact]
    public void AContextWithNoSnapshot_ItsTablesAreReadFromTheDbContextAndTheEntityClasses_MarkedNoMigrationYet()
    {
        WithSched([], (r, repo) =>
        {
            var job = SchedAttr(r, "sched_Job");
            // the base class's column too; a [NotMapped], a get-only, a static property and a navigation are no columns; the key by EF's convention
            Assert.Equal(
                [
                    "Id:long:pk:False", "ArgsJson:string?::True", "Enabled:bool::False",
                    "LastRunAt:DateTimeOffset?::True", "Name:string::False", "Revision:long::False"
                ],
                ColumnsOf(job));
            Assert.Equal("no migration yet", job.GetProperty("status").GetString());
            Assert.Equal("Hub.Sched", job.GetProperty("module").GetString());
            Assert.Contains(job.GetProperty("notDerived").EnumerateArray(),
                x => x.GetString()!.StartsWith("column types", StringComparison.Ordinal));
            Assert.Equal(["Name unique"],
                job.GetProperty("indexes").EnumerateArray().Select(i =>
                    $"{string.Join(',', i.GetProperty("columns").EnumerateArray().Select(c => c.GetString()))}{(i.GetProperty("unique").GetBoolean() ? " unique" : "")}"), StringComparer.Ordinal);
            var run = SchedAttr(r, "sched_Run");
            Assert.Equal(["JobId:long:pk:False", "At:DateTimeOffset:pk:False", "Result:string?::True"],
                ColumnsOf(run)); // the key, its foreign-key column first
            Assert.Equal("CK_sched_Run_Outcome length(Outcome) > 0",
                string.Join(' ', run.GetProperty("checks")[0].GetProperty("name").GetString(),
                    run.GetProperty("checks")[0].GetProperty("sql").GetString()));
            Assert.Equal("Outcome IS NOT NULL", run.GetProperty("indexes")[0].GetProperty("filter").GetString());
            // the foreign key: one references edge sched_Run -> sched_Job with its column
            var fk = r.Edges.Single(e =>
                string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal) && e.From.Key.EndsWith("@sched_Run", StringComparison.Ordinal));
            Assert.EndsWith("@sched_Job", fk.To.Key, StringComparison.Ordinal);
            Assert.Equal("{\"refs\":[{\"column\":\"JobId\",\"soft\":false}]}", AttrJson.Canonical(fk.Attrs!));
            // an entity with no ToTable: no table attributes, never a name guessed by convention
            Assert.DoesNotContain(r.Attrs!, a => a.Node.Key.Contains("Note", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void ATableOfAContextWithNoMigrationYetStartsCollapsed_EveryTableOfASnapshotStartsOpen()
    {
        // the attribute part: a table read from a context says where it is read from (`status`); a snapshot's table says nothing of it
        WithSched([], (r, _) => Assert.All(r.Attrs!,
            a => Assert.Equal("no migration yet", JsonElement.Parse(a.Json).GetProperty("status").GetString())));
        Assert.All(Parse("ef-model", "src/Cafe.Core/Data/Migrations/CafeDbContextModelSnapshot.cs").Attrs!,
            a => Assert.False(JsonElement.Parse(a.Json).TryGetProperty("status", out _)));
    }

    [Fact]
    public void AContextWithASnapshotIsReadFromTheSnapshotAsBefore_TheModuleBesideItChangesNoneOfItsTables()
    {
        // the Cafe context has a snapshot: it references it and writes no table attribute of its own
        var r = Parse("ef-model", "src/Cafe.Core/Data/CafeDbContext.cs");
        Assert.Empty(r.Attrs ?? []);
        Assert.Single(r.Edges);
    }

    [Fact]
    public void
        NoNullableSetting_AndAnEntityClassAbsent_NullabilityAndColumnsAreNotDerived_NothingInvented_TheGapIsSaid()
    {
        WithSched(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            { ["Directory.Build.props"] = null, ["src/Hub.Sched/Domain/Run.cs"] = null }, (r, _) =>
        {
            Assert.Contains("Name:string::null", ColumnsOf(SchedAttr(r, "sched_Job")), StringComparer.Ordinal);
            var run = SchedAttr(r, "sched_Run");
            Assert.Empty(run.GetProperty("columns").EnumerateArray());
            Assert.StartsWith("columns: the class Run is not in the code",
                run.GetProperty("notDerived")[0].GetString(), StringComparison.Ordinal);
            Assert.Equal(1, run.GetProperty("indexes").GetArrayLength()); // what the context itself says stays
            Assert.DoesNotContain(r.Edges,
                e => string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal) &&
                     e.From.Key.EndsWith("@sched_Run",
                         StringComparison.Ordinal)); // no edge from a column not derived
        });
    }

    [Fact]
    public void MigrationsInAnAssemblyOfTheirOwnAndNoSnapshot_TheTablesSaySo_NotNoMigrationYet()
    {
        WithSched(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Sched.slnx"] =
                "<Solution>\n<Project Path=\"src/Hub.Sched/Hub.Sched.csproj\" />\n<Project Path=\"src/Hub.Sched.Migrations/Hub.Sched.Migrations.csproj\" />\n</Solution>\n",
            ["src/Hub.Sched.Migrations/Hub.Sched.Migrations.csproj"] =
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n</Project>\n",
            ["src/Hub.Sched.Migrations/Migrations/20261007000000_Initial.Designer.cs"] =
                "[DbContext(typeof(SchedDbContext))]\n[Migration(\"20261007000000_Initial\")]\npartial class Initial {}\n"
        }, (r, _) => Assert.Equal("no model snapshot, 1 migration",
            SchedAttr(r, "sched_Job").GetProperty("status").GetString()));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void TheRealRepository_EveryDbContextWithASnapshot_ReadingItsSourceInsteadAgreesWithTheSnapshot()
    {
        using var
            casing = PathKeys.CacheDiskCasing(); // as the Indexer parses: each directory's disk casing listed once
        var root = RealRepository.Root;
        var setup = RealRepository.Setup(OptionsFor(root, "D"));
        var facts = setup.Catalog.For(root);
        Assert.NotEmpty(facts.Snapshots);
        var missing = new List<string>();
        foreach (var (ctxName, snapshotPath) in facts.Snapshots)
        {
            var ctxFile = facts.CSharp.Classes.TryGetValue(ctxName, out var c) ? c.File : null;
            Assert.True(ctxFile is not null, ctxName);
            var owner = facts.OwnerOf(ctxFile);
            var read = EfModelParser
                .ReadContext(File.ReadAllText(ctxFile), ctxFile, facts.CSharp, owner?.Name, owner?.Nullable)
                .Where(x => x.Entity.Table is not null).ToList();
            var snap = EfModelParser.ParseSnapshot(File.ReadAllText(snapshotPath), snapshotPath)
                .Where(e => e.Table is not null).ToList();
            Assert.Equal(snap.Select(e => e.Table).Order(StringComparer.Ordinal),
                read.Select(x => x.Entity.Table).Order(StringComparer.Ordinal));
            foreach (var x in read)
            {
                var s = snap.Single(e => string.Equals(e.Table, x.Entity.Table, StringComparison.Ordinal));
                Assert.True(s.Key.SequenceEqual(x.Entity.Key, StringComparer.Ordinal),
                    $"{x.Entity.Table}: key {string.Join(',', x.Entity.Key)} vs {string.Join(',', s.Key)}");
                foreach (var col in x.Entity.Columns)
                {
                    var sc = s.Columns.Find(y => string.Equals(y.Name, col.Name, StringComparison.Ordinal));
                    Assert.True(sc is not null, $"{x.Entity.Table}.{col.Name} is in the snapshot");
                    Assert.True(sc.Nullable == col.Nullable,
                        $"{x.Entity.Table}.{col.Name}: nullable {col.Nullable} vs {sc.Nullable}");
                }

                foreach (var ix in x.Entity.Indexes)
                    Assert.True(s.Indexes.Exists(y => y.Columns.SequenceEqual(ix.Columns, StringComparer.Ordinal) && y.Unique == ix.Unique),
                        $"{x.Entity.Table}: index ({string.Join(',', ix.Columns)})");
                // the other direction: what the snapshot holds and the reader does not
                missing.AddRange(s.Columns.Where(y => !x.Entity.Columns.Exists(c2 => string.Equals(c2.Name, y.Name, StringComparison.Ordinal)))
                    .Select(y => $"column {x.Entity.Table}.{y.Name}"));
                missing.AddRange(s.Indexes
                    .Where(y => !x.Entity.Indexes.Exists(i2 =>
                        i2.Columns.SequenceEqual(y.Columns, StringComparer.Ordinal) && i2.Unique == y.Unique))
                    .Select(y => $"index {x.Entity.Table}({string.Join(',', y.Columns)})"));
            }
        }

        // added by EF's convention: the index on a foreign-key column no declared index leads with; the reader does not invent it
        string[] conventionForeignKeyIndexes =
        [
            "index ubt_Link(OrgId)", "index ubt_Link(ProjectId)", "index ubt_Link(ToTaskId)",
            "index ubt_Project(OrgId)", "index ubt_Repo(OrgId)",
            "index ubt_Repo(ProjectId)", "index ubt_Task(OrgId)", "index ubt_TaskLabel(LabelId)",
            "index ubt_TaskLabel(OrgId)", "index ubt_TaskLabel(ProjectId)",
            "index ubt_TaskNote(OrgId)", "index ubt_TaskNote(ProjectId)", "index ubt_TaskNote(TaskId)"
        ];
        Assert.Equal(conventionForeignKeyIndexes, missing.Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }
}
