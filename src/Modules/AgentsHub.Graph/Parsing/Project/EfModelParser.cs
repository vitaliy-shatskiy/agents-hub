using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// ef-model: the tables of the EF Core model. A snapshot implements its tables with columns and references; a
/// context without one implements what it maps; CREATE VIRTUAL TABLE implements its table. An entity without a
/// table name is unresolved, never guessed. Only the first context of a file is read; only code is read. A snapshot
/// block never closed throws FormatException.
/// </summary>
public sealed partial class EfModelParser(ProjectSetup setup) : IGraphParser
{
    public string Name => "ef-model";

    public bool Accepts(string path)
    {
        return path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var repo = ProjectText.RepoOf(input);
        var file = HarnessText.FileOf(input);
        var facts = setup.Catalog.For(repo);
        if (!facts.IsCode(input.Path))
            return ParseResult.Empty;
        if (input.Path.EndsWith("ModelSnapshot.cs", StringComparison.Ordinal))
            return SnapshotResult(text, input.Path, file, repo, facts);
        if (input.Path.Replace('\\', '/').Contains("/Migrations/", StringComparison.Ordinal))
            return ParseResult.Empty;
        var hits = new List<Hit>();
        if (Context(text) is { } c)
        {
            if (facts.Snapshots.TryGetValue(c.Name, out var snapshot))
            {
                hits.Add(new Hit(file,
                    new NodeDraft(new NodeRef(NodeKinds.File, snapshot), HarnessText.FileNameOf(snapshot)),
                    EdgeKinds.References, c.Line));
            }
            else
            {
                var status = Status(facts.Migrations.GetValueOrDefault(c.Name));
                foreach (var (_, table, line) in c.Tables)
                    hits.Add(new Hit(file,
                        Table(repo, table, facts.TableLabels.GetValueOrDefault(table, $"{table} ({status})")),
                        EdgeKinds.Implements, line));
                var mapped = c.Tables.Select(t => t.Entity).ToHashSet(StringComparer.Ordinal);
                foreach (var (entity, line) in c.Entities.Where(e => !mapped.Contains(e.Entity)))
                    hits.Add(new Hit(file, Unmapped(repo, entity, $"no ToTable and {status}", facts),
                        EdgeKinds.Implements, line));
            }
        }

        // a statement in code or a string, never one a comment names
        foreach (Match m in VirtualTable().Matches(ProjectText.BlankComments(text)))
            hits.Add(new Hit(file,
                Table(repo, m.Groups["table"].Value, $"{m.Groups["table"].Value} ({m.Groups["module"].Value})"),
                EdgeKinds.Implements,
                HarnessText.LineOf(text, m.Index)));
        var result = Hits.Collect(hits);
        var attrs = new List<NodeAttrDraft>();
        // a context without a model snapshot: tables read from the context and entity classes
        if (Context(text) is { } ctx && !facts.Snapshots.ContainsKey(ctx.Name))
        {
            var owner = facts.OwnerOf(input.Path);
            var status = Status(facts.Migrations.GetValueOrDefault(ctx.Name));
            var read = ReadContext(text, input.Path, facts.CSharp, owner?.Name, owner?.Nullable)
                .Where(x => x.Entity.Table is not null).ToList();
            var nodes = result.Nodes.ToList();
            var edges = result.Edges.ToList();
            DataModel([.. read.Select(x => x.Entity)], repo, facts,
                e => read.Find(x => ReferenceEquals(x.Entity, e)) is { } x
                    ? TableAttrs(e, facts.TableMigrations.GetValueOrDefault(e.Table!), x.Project ?? owner?.Name, status,
                        x.NotDerived)
                    : TableAttrs(e, null, owner?.Name, status),
                nodes, edges, attrs);
            result = new ParseResult(nodes, edges);
        }

        // a virtual table outside the EF model: its indexed columns
        foreach (var v in ParseFts(text).Where(v => !facts.TableLabels.ContainsKey(v.Table)))
        {
            var node = new NodeRef(NodeKinds.Table, ProjectText.InRepo(repo, v.Table));
            if (result.Nodes.Any(n => n.Ref == node) && !attrs.Any(a => a.Node == node))
                attrs.Add(new NodeAttrDraft(node, VirtualAttrs(v, facts.OwnerOf(input.Path)?.Name), v.Line));
        }

        return result with { Attrs = attrs };
    }

    [GeneratedRegex(@"modelBuilder\.Entity\(""(?<entity>[\w.]+)"",\s*b\s*=>\s*\{")]
    private static partial Regex SnapshotEntity();

    [GeneratedRegex(@"b\.ToTable\(""(?<table>[^""]+)""")]
    private static partial Regex SnapshotTable();

    // DbContext, qualified or not, or a ...DbContext base of its own
    [GeneratedRegex(
        @"class\s+(?<name>\w+)\b(?:<[^>{]*>)?(?:\s*\((?:[^()]|\([^()]*\))*\))?\s*:\s*(?:[\w.<>, ]*?[\s,.])?\w*DbContext\b")]
    private static partial Regex ContextClass();

    [GeneratedRegex(@"Entity<(?:[\w.]+\.)?(?<entity>\w+)>\((?:(?!Entity<)[\s\S])*?ToTable\(""(?<table>[^""]+)""")]
    private static partial Regex ContextTable();

    [GeneratedRegex(@"\bDbSet<\s*(?:[\w.]+\.)?(?<entity>\w+)\s*>|\bEntity<\s*(?:[\w.]+\.)?(?<entity>\w+)\s*>")]
    private static partial Regex ContextEntity();

    [GeneratedRegex(@"CREATE VIRTUAL TABLE (?:IF NOT EXISTS )?(?<table>\w+)\s+USING\s+(?<module>\w+)",
        RegexOptions.IgnoreCase)]
    private static partial Regex VirtualTable();

    private static NodeDraft Table(string? repo, string table, string label)
    {
        return new NodeDraft(new NodeRef(NodeKinds.Table, ProjectText.InRepo(repo, table)), label);
    }

    /// <summary>
    ///     The unresolved node of an entity mapped to no table, labelled the same whichever file wrote it.
    /// </summary>
    private static NodeDraft Unmapped(string? repo, string entity, string why, RepoFacts facts)
    {
        return new NodeDraft(new NodeRef(NodeKinds.Table, ProjectText.InRepo(repo, "entity:" + entity)),
            facts.UnmappedEntities.GetValueOrDefault(entity, UnmappedLabel(entity, why)), true);
    }

    internal static string UnmappedLabel(string entity, string why)
    {
        return $"{entity} (table name not derived: {why})";
    }

    internal static string Status(int migrations)
    {
        return migrations > 0
            ? $"no model snapshot, {migrations} migration{(migrations > 1 ? "s" : "")}"
            : "no migration yet";
    }

    /// <summary>A model snapshot's entities with table (null without ToTable) and line.</summary>
    internal static IReadOnlyList<(string Entity, string? Table, int Line)> SnapshotTables(string text, string path)
    {
        var blanked = ProjectText.Blank(text);
        var result = new List<(string Entity, string? Table, int Line)>();
        foreach (Match m in SnapshotEntity().Matches(text))
        {
            var open = m.Index + m.Length - 1;
            var close = ProjectText.Closing(blanked, open);
            if (close < 0)
                throw new FormatException(
                    $"{path}: line {HarnessText.LineOf(text, m.Index)}: the block of entity {m.Groups["entity"].Value} is never closed");
            var table = SnapshotTable().Match(text, open, close - open);
            var entity = m.Groups["entity"].Value;
            var at = result.FindIndex(e => e.Entity == entity);
            if (at < 0)
                result.Add((entity, table.Success ? table.Groups["table"].Value : null,
                    HarnessText.LineOf(text, table.Success ? table.Index : m.Index)));
            else if (result[at].Table is null && table.Success)
                result[at] = (entity, table.Groups["table"].Value, HarnessText.LineOf(text, table.Index));
        }

        return result;
    }

    /// <summary>The file's DbContext, or null; structure is read from blanked text, names from the original.</summary>
    internal static ContextModel? Context(string text)
    {
        if (!text.Contains("DbContext", StringComparison.Ordinal))
            return null;
        var blanked = ProjectText.Blank(text);
        var cls = ContextClass().Match(blanked);
        if (!cls.Success)
            return null;
        // ToTable("x") is blanked to ToTable(" "): the name is read from the original at the match
        var tables = new List<(string, string, int)>();
        foreach (Match m in ContextTable().Matches(blanked))
        {
            var g = m.Groups["table"];
            tables.Add((m.Groups["entity"].Value, text.Substring(g.Index, g.Length),
                HarnessText.LineOf(text, g.Index)));
        }

        var entities = new List<(string, int)>();
        foreach (Match m in ContextEntity().Matches(blanked))
            if (!entities.Any(e => e.Item1 == m.Groups["entity"].Value))
                entities.Add((m.Groups["entity"].Value, HarnessText.LineOf(text, m.Index)));
        return new ContextModel(cls.Groups["name"].Value, HarnessText.LineOf(text, cls.Index), tables, entities);
    }

    [GeneratedRegex(@"b\.Property<(?<clr>(?:[^<>]|<[^<>]*>)+)>\(""(?<prop>\w+)""\)(?<chain>[^;]*);")]
    private static partial Regex SnapshotProperty();

    [GeneratedRegex(@"\.HasColumnType\(""(?<v>[^""]+)""\)")]
    private static partial Regex ColumnType();

    [GeneratedRegex(@"\.HasMaxLength\((?<v>\d+)\)")]
    private static partial Regex MaxLength();

    [GeneratedRegex(@"\.HasDefaultValue(?:Sql)?\((?<v>[^)]*)\)")]
    private static partial Regex DefaultValue();

    [GeneratedRegex(@"\.HasColumnName\(""(?<v>[^""]+)""\)")]
    private static partial Regex ColumnName();

    [GeneratedRegex(@"b\.HasKey\((?<v>[^)]*)\)")]
    private static partial Regex SnapshotKey();

    [GeneratedRegex(@"b\.HasIndex\((?<cols>[^)]*)\)(?<chain>[^;]*);")]
    private static partial Regex SnapshotIndex();

    [GeneratedRegex(@"\.HasFilter\(""(?<v>(?:[^""\\]|\\.)*)""\)")]
    private static partial Regex IndexFilter();

    [GeneratedRegex(@"\.HasDatabaseName\(""(?<v>[^""]+)""\)")]
    private static partial Regex IndexName();

    [GeneratedRegex(@"HasCheckConstraint\(""(?<name>[^""]+)"",\s*""(?<sql>(?:[^""\\]|\\.)*)""\)")]
    private static partial Regex CheckConstraint();

    [GeneratedRegex(@"b\.HasOne\(""(?<principal>[\w.]+)""[^)]*\)(?<chain>[^;]*);")]
    private static partial Regex SnapshotHasOne();

    [GeneratedRegex(@"\.HasForeignKey\((?<v>[^)]*)\)")]
    private static partial Regex ForeignKey();

    [GeneratedRegex(@"\.OnDelete\(DeleteBehavior\.(?<v>\w+)\)")]
    private static partial Regex OnDelete();

    [GeneratedRegex(@"""(?<s>(?:[^""\\]|\\.)*)""")]
    private static partial Regex Literal();

    [GeneratedRegex(
        @"CREATE VIRTUAL TABLE (?:IF NOT EXISTS )?(?<table>\w+)\s+USING\s+(?<module>\w+)\s*\((?<body>[\s\S]*?)\)\s*(?:""|;|$)",
        RegexOptions.IgnoreCase)]
    private static partial Regex FtsTable();

    [GeneratedRegex(@"CreateTable\(\s*name:\s*""(?<t>[^""]+)""")]
    private static partial Regex CreateTable();

    [GeneratedRegex(@"^(?<entity>\w+)Id$")]
    private static partial Regex IdColumn();

    private static List<string> Strings(string list)
    {
        return [.. Literal().Matches(list).Select(m => m.Groups["s"].Value)];
    }

    /// <summary>A snapshot's entities, an entity's blocks merged; the first ToTable wins.</summary>
    /// <exception cref="FormatException">A block is never closed.</exception>
    internal static IReadOnlyList<ErEntity> ParseSnapshot(string text, string path)
    {
        var blanked = ProjectText.Blank(text);
        var result = new List<ErEntity>();
        foreach (Match m in SnapshotEntity().Matches(text))
        {
            var open = m.Index + m.Length - 1;
            var close = ProjectText.Closing(blanked, open);
            if (close < 0)
                throw new FormatException(
                    $"{path}: line {HarnessText.LineOf(text, m.Index)}: the block of entity {m.Groups["entity"].Value} is never closed");
            var block = text[open..(close + 1)];

            int LineAt(int i)
            {
                return HarnessText.LineOf(text, open + i);
            }

            var name = m.Groups["entity"].Value;
            var e = result.Find(x => x.Entity == name);
            if (e is null)
                result.Add(e = new ErEntity(name, LineAt(0)));
            foreach (Match p in SnapshotProperty().Matches(block))
            {
                var (clr, chain) = (p.Groups["clr"].Value.Trim(), p.Groups["chain"].Value);
                var nullable = clr.EndsWith('?', StringComparison.Ordinal) || (clr is "string" or "byte[]" &&
                                                     !chain.Contains(".IsRequired()", StringComparison.Ordinal));
                var (type, max, def, col) = (ColumnType().Match(chain), MaxLength().Match(chain),
                    DefaultValue().Match(chain), ColumnName().Match(chain));
                e.Columns.Add(new ErColumn(col.Success ? col.Groups["v"].Value : p.Groups["prop"].Value,
                    p.Groups["prop"].Value, clr,
                    type.Success ? type.Groups["v"].Value : "", nullable,
                    chain.Contains(".ValueGeneratedOnAdd()", StringComparison.Ordinal),
                    chain.Contains(".IsConcurrencyToken()", StringComparison.Ordinal),
                    max.Success ? int.Parse(max.Groups["v"].Value, CultureInfo.InvariantCulture) : null,
                    def.Success ? def.Groups["v"].Value.Trim() : null, LineAt(p.Index)));
            }

            var key = SnapshotKey().Match(block);
            if (key.Success)
                e.Key = Strings(key.Groups["v"].Value);
            // a key column is never null: EF writes no IsRequired() for it
            for (var i = 0; i < e.Columns.Count; i++)
                if (e.Key.Contains(e.Columns[i].Property))
                    e.Columns[i] = e.Columns[i] with { Nullable = false };
            foreach (Match x in SnapshotIndex().Matches(block))
            {
                var (chain, filter, dbName) = (x.Groups["chain"].Value, IndexFilter().Match(x.Groups["chain"].Value),
                    IndexName().Match(x.Groups["chain"].Value));
                e.Indexes.Add(new ErIndex(Strings(x.Groups["cols"].Value),
                    chain.Contains(".IsUnique()", StringComparison.Ordinal),
                    filter.Success ? filter.Groups["v"].Value : null, dbName.Success ? dbName.Groups["v"].Value : null,
                    LineAt(x.Index)));
            }

            var table = SnapshotTable().Match(block);
            if (table.Success && e.Table is null)
                (e.Table, e.TableLine) = (table.Groups["table"].Value, LineAt(table.Index));
            foreach (Match c in CheckConstraint().Matches(block))
                e.Checks.Add(new ErCheck(c.Groups["name"].Value, c.Groups["sql"].Value));
            foreach (Match r in SnapshotHasOne().Matches(block))
            {
                var (chain, fk, del) = (r.Groups["chain"].Value, ForeignKey().Match(r.Groups["chain"].Value),
                    OnDelete().Match(r.Groups["chain"].Value));
                var cols = fk.Success
                    ? Strings(fk.Groups["v"].Value).Where(s => !s.Contains('.', StringComparison.Ordinal)).ToList()
                    : [];
                if (cols.Count > 0)
                    e.Fks.Add(new ErForeignKey(cols, r.Groups["principal"].Value,
                        del.Success ? del.Groups["v"].Value : null,
                        chain.Contains(".IsRequired()", StringComparison.Ordinal),
                        chain.Contains(".WithOne(", StringComparison.Ordinal), LineAt(r.Index)));
            }
        }

        return result;
    }

    /// <summary>The virtual tables of a text, read with comments blanked.</summary>
    internal static IReadOnlyList<ErVirtualTable> ParseFts(string text)
    {
        var result = new List<ErVirtualTable>();
        foreach (Match m in FtsTable().Matches(ProjectText.BlankComments(text)))
        {
            var parts = SplitTop(m.Groups["body"].Value).Select(s =>
                Regex.Replace(s.Trim(), @"\s+", " ", RegexOptions.None, Regex.InfiniteMatchTimeout)).ToList();
            var content = parts.FirstOrDefault(x =>
                Regex.IsMatch(x, @"^content\s*=", RegexOptions.None, Regex.InfiniteMatchTimeout));
            result.Add(new ErVirtualTable(m.Groups["table"].Value, m.Groups["module"].Value,
                [.. parts.Where(x => !x.Contains('=', StringComparison.Ordinal))],
                content is null
                    ? null
                    : Regex.Replace(
                        Regex.Replace(content, "^[^=]+=\\s*", "", RegexOptions.None, Regex.InfiniteMatchTimeout),
                        "^'|'$", "",
                        RegexOptions.None, Regex.InfiniteMatchTimeout), HarnessText.LineOf(text, m.Index)));
        }

        return result;
    }

    /// <summary>Split at top-level commas; an empty last part is dropped.</summary>
    private static List<string> SplitTop(string list)
    {
        var (result, depth, cur) = (new List<string>(), 0, new StringBuilder());
        foreach (var ch in list)
        {
            if (ch is '(' or '<' or '[' or '{')
                depth++;
            else if (ch is ')' or '>' or ']' or '}')
                depth--;
            if (ch == ',' && depth == 0)
            {
                result.Add(cur.ToString());
                cur.Clear();
            }
            else
            {
                cur.Append(ch);
            }
        }

        if (cur.ToString().Trim().Length > 0)
            result.Add(cur.ToString());
        return result;
    }

    internal static IReadOnlyList<string> MigrationTables(string text)
    {
        return [.. CreateTable().Matches(text).Select(m => m.Groups["t"].Value)];
    }

    /// <summary>A table's module: its name through the first _, else (none).</summary>
    internal static string PrefixOf(string table)
    {
        var i = table.IndexOf('_', StringComparison.Ordinal);
        return i > 0 ? table[..(i + 1)] : "(none)";
    }

    /// <summary>
    /// A snapshot's edges plus the data model (D165): table attributes and one references edge per referenced table. An
    /// id column naming another entity without a foreign key is a soft reference.
    /// </summary>
    internal static ParseResult SnapshotResult(string text, string path, NodeRef file, string? repo, RepoFacts facts)
    {
        var collected = Hits.Collect(SnapshotTables(text, path).Select(e => e.Table is { } t
            ? new Hit(file, Table(repo, t, facts.TableLabels.GetValueOrDefault(t, t)), EdgeKinds.Implements, e.Line)
            : new Hit(file,
                Unmapped(repo, e.Entity[(e.Entity.LastIndexOf('.', StringComparison.Ordinal) + 1)..], "no ToTable in the model snapshot", facts),
                EdgeKinds.Implements, e.Line)));
        var entities = ParseSnapshot(text, path).Where(e => e.Table is not null).ToList();
        var nodes = collected.Nodes.ToList();
        var edges = collected.Edges.ToList();
        var attrs = new List<NodeAttrDraft>();
        var own = facts.OwnerOf(path)
            ?.Name; // the module of an entity class the code does not declare
        DataModel(entities, repo, facts,
            e => TableAttrs(e, facts.TableMigrations.GetValueOrDefault(e.Table!),
                facts.EntityProjects.GetValueOrDefault(e.Entity) ?? own),
            nodes, edges, attrs);
        return new ParseResult(nodes, edges, attrs);
    }

    /// <summary>Table attributes and one references edge per referenced table.</summary>
    private static void DataModel(List<ErEntity> entities, string? repo, RepoFacts facts,
        Func<ErEntity, string> attrsOf, List<NodeDraft> nodes,
        List<EdgeDraft> edges, List<NodeAttrDraft> attrs)
    {
        var known = nodes.Select(n => n.Ref).ToHashSet();
        var tables = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in entities)
        {
            var from = Table(repo, e.Table!, facts.TableLabels.GetValueOrDefault(e.Table!, e.Table!));
            if (!tables.Add(e.Table!))
                continue; // a table two entities map takes the first
            attrs.Add(new NodeAttrDraft(from.Ref, attrsOf(e), e.TableLine));
            var refs = new List<(string Target, int Line, List<(string Column, bool Soft)> Columns)>();

            void Add(string target, string column, bool soft, int line)
            {
                var at = refs.FindIndex(r => r.Target == target);
                if (at < 0)
                    refs.Add((target, line, [(column, soft)]));
                else if (!refs[at].Columns.Any(c => c.Column == column))
                    refs[at].Columns.Add((column, soft));
            }

            foreach (var fk in e.Fks)
            {
                if (fk.Columns.Any(c => !e.Columns.Any(x => x.Name == c)))
                    continue;
                var principal = entities.Find(x => x.Entity == fk.Principal);
                var target = principal is not null
                    ? principal.Key.Count > 0 ? principal.Table : null
                    : OneTable(fk.Principal[(fk.Principal.LastIndexOf('.', StringComparison.Ordinal) + 1)..]);
                if (target is null)
                    continue;
                foreach (var c in fk.Columns)
                    Add(target, c, false, fk.Line);
            }

            var fkColumns = e.Fks.SelectMany(f => f.Columns).ToHashSet(StringComparer.Ordinal);
            foreach (var c in e.Columns.Where(c => !fkColumns.Contains(c.Name)))
                if (IdColumn().Match(c.Name) is { Success: true } id && id.Groups["entity"].Value != e.Cls
                                                                     && (entities.Find(x =>
                                                                             x.Cls == id.Groups["entity"].Value)
                                                                         ?.Table ??
                                                                         OneTable(id.Groups["entity"].Value)) is
                                                                     { } target)
                    Add(target, c.Name, true, c.Line);
            foreach (var (target, line, columns) in refs)
            {
                var to = Table(repo, target, facts.TableLabels.GetValueOrDefault(target, target));
                if (known.Add(to.Ref))
                    nodes.Add(to);
                edges.Add(new EdgeDraft(from.Ref, EdgeKinds.References, to.Ref, Line: line, Attrs: RefsAttrs(columns)));
            }
        }

        string? OneTable(string entity)
        {
            return facts.EntityTables.TryGetValue(entity, out var t) && t.Count == 1 ? t.First() : null;
        }
    }

    /// <summary>Canonical table attributes: key columns first, then foreign keys, then the rest, by name.</summary>
    private static string TableAttrs(ErEntity e, string? migration, string? module, string? status = null,
        IReadOnlyList<string>? notDerived = null)
    {
        var fks = e.Fks.SelectMany(f => f.Columns).ToHashSet(StringComparer.Ordinal);
        var columns = e.Columns.Order(Comparer<ErColumn>.Create((a, b) =>
        {
            var byKey = e.Key.Contains(b.Name).CompareTo(e.Key.Contains(a.Name));
            if (byKey != 0)
                return byKey;
            var byFk = fks.Contains(b.Name).CompareTo(fks.Contains(a.Name));
            return byFk != 0 ? byFk : LocaleOrder(a.Name, b.Name);
        }));
        return Json(w =>
        {
            Module(w, module, e.Table!);
            if (migration is null)
                w.WriteNull("migration");
            else
                w.WriteString("migration", migration);
            if (status is not null)
                w.WriteString("status",
                    status); // a context read without a model snapshot
            if (notDerived is { Count: > 0 })
            {
                w.WriteStartArray("notDerived");
                foreach (var n in notDerived)
                    w.WriteStringValue(n);
                w.WriteEndArray();
            }

            w.WriteStartArray("columns");
            foreach (var c in columns)
                Column(w, c.Name, c.Type.Length > 0 ? c.Type : c.Clr,
                    e.Key.Contains(c.Name) ? "pk" : fks.Contains(c.Name) ? "fk" : null, c.Nullable);
            w.WriteEndArray();
            w.WriteStartArray("indexes");
            foreach (var x in e.Indexes)
            {
                w.WriteStartObject();
                w.WriteStartArray("columns");
                foreach (var c in x.Columns)
                    w.WriteStringValue(c);
                w.WriteEndArray();
                w.WriteBoolean("unique", x.Unique);
                if (x.Filter is not null)
                    w.WriteString("filter", x.Filter);
                if (x.Name is not null)
                    w.WriteString("name", x.Name);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartArray("checks");
            foreach (var c in e.Checks)
            {
                w.WriteStartObject();
                w.WriteString("name", c.Name);
                w.WriteString("sql", c.Sql);
                w.WriteEndObject();
            }

            w.WriteEndArray();
        });
    }

    private static string VirtualAttrs(ErVirtualTable v, string? module)
    {
        return Json(w =>
        {
            Module(w, module, v.Table);
            w.WriteNull("migration");
            w.WriteStartArray("columns");
            foreach (var c in v.Columns)
                Column(w, c, "", null, null);
            w.WriteEndArray();
            w.WriteStartArray("indexes");
            w.WriteEndArray();
            w.WriteStartArray("checks");
            w.WriteEndArray();
        });
    }

    /// <summary>The table's module (the declaring project, or null) and its name prefix (D12).</summary>
    private static void Module(Utf8JsonWriter w, string? module, string table)
    {
        if (module is null)
            w.WriteNull("module");
        else
            w.WriteString("module", module);
        w.WriteString("prefix", PrefixOf(table));
    }

    private static void Column(Utf8JsonWriter w, string name, string type, string? key, bool? nullable)
    {
        w.WriteStartObject();
        w.WriteString("name", name);
        w.WriteString("type", type);
        if (key is not null)
            w.WriteString("key", key);
        if (nullable is { } n)
            w.WriteBoolean("nullable", n);
        else
            w.WriteNull("nullable");
        w.WriteEndObject();
    }

    private static string RefsAttrs(List<(string Column, bool Soft)> columns)
    {
        return Json(w =>
        {
            w.WriteStartArray("refs");
            foreach (var (column, soft) in columns)
            {
                w.WriteStartObject();
                w.WriteString("column", column);
                w.WriteBoolean("soft", soft);
                w.WriteEndObject();
            }

            w.WriteEndArray();
        });
    }

    private static string Json(Action<Utf8JsonWriter> body)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer,
                   new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }

        return AttrJson.Canonical(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    /// <summary>
    ///     JavaScript localeCompare order for identifiers without a culture: the CLI runs with invariant globalization.
    /// </summary>
    internal static int LocaleOrder(string a, string b)
    {
        static (int, char) Weight(char c)
        {
            return (char.IsLetter(c) ? 2 : char.IsDigit(c) ? 1 : 0, char.ToLowerInvariant(c));
        }

        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var d = Weight(a[i]).CompareTo(Weight(b[i]));
            if (d != 0)
                return d;
        }

        if (a.Length != b.Length)
            return a.Length.CompareTo(b.Length);
        for (var i = 0; i < a.Length; i++)
            if (a[i] != b[i])
                return char.IsLower(a[i]) ? -1 : 1;
        return 0;
    }

    internal sealed record ContextModel(
        string Name,
        int Line,
        IReadOnlyList<(string Entity, string Table, int Line)> Tables,
        IReadOnlyList<(string Entity, int Line)> Entities);

    internal sealed record ErColumn(
        string Name,
        string Property,
        string Clr,
        string Type,
        bool? Nullable,
        bool Generated,
        bool Concurrency,
        int? MaxLength,
        string? Default,
        int Line);

    internal sealed record ErIndex(IReadOnlyList<string> Columns, bool Unique, string? Filter, string? Name, int Line);

    internal sealed record ErCheck(string Name, string Sql);

    internal sealed record ErForeignKey(
        IReadOnlyList<string> Columns,
        string Principal,
        string? OnDelete,
        bool Required,
        bool One,
        int Line);

    internal sealed class ErEntity(string entity, int line)
    {
        public string Entity { get; } = entity;
        public string Cls { get; } = entity[(entity.LastIndexOf('.', StringComparison.Ordinal) + 1)..];
        public string? Table { get; set; }
        public int Line { get; } = line;
        public int? TableLine { get; set; }
        public List<ErColumn> Columns { get; } = [];
        public List<string> Key { get; set; } = [];
        public List<ErIndex> Indexes { get; } = [];
        public List<ErCheck> Checks { get; } = [];
        public List<ErForeignKey> Fks { get; } = [];
    }

    internal sealed record ErVirtualTable(
        string Table,
        string Module,
        IReadOnlyList<string> Columns,
        string? Content,
        int Line);
}