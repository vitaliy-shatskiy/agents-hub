using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>A project of a solution; a null AssemblyName means the project's name.</summary>
/// <param name="IsExe">OutputType is Exe or WinExe.</param>
/// <param name="Sdk">The root's Sdk attribute.</param>
/// <param name="Nullable">Its or Directory.Build.props's Nullable; none = null.</param>
public sealed record RepoProject(
    string Csproj,
    string Dir,
    string Name,
    string? Assembly,
    bool IsExe = false,
    string? Sdk = null,
    bool? Nullable = null);

public sealed record RpcRef(string Key, string Label);

/// <summary>
/// What a parser of one file needs from the rest of its repository, read once per snapshot and immutable. Code is
/// that of the projects the solutions list, outside test folders. What cannot be derived is listed in Problems.
/// </summary>
public sealed class RepoFacts
{
    private readonly FrozenSet<string> _listedProjects;
    private readonly FrozenSet<string> _listedProtos;
    private readonly IReadOnlyList<string> _projectDirs;
    private readonly FrozenDictionary<string, string> _spelling;
    private readonly IReadOnlyList<string> _testsDirs;

    internal RepoFacts(string? key, Builder b)
    {
        Key = key;
        Projects = [.. b.Projects];
        Rpcs = b.Rpcs.ToFrozenDictionary(p => p.Key, p => (IReadOnlyList<RpcRef>)[.. p.Value], StringComparer.Ordinal);
        OwnMembers = b.OwnMembers.ToFrozenDictionary(p => p.Key,
            p => (IReadOnlySet<string>)p.Value.ToFrozenSet(StringComparer.Ordinal), StringComparer.Ordinal);
        Snapshots = b.Snapshots.ToFrozenDictionary(StringComparer.Ordinal);
        Migrations = b.Migrations.ToFrozenDictionary(StringComparer.Ordinal);
        EntityTables = b.EntityTables.ToFrozenDictionary(p => p.Key,
            p => (IReadOnlySet<string>)p.Value.ToFrozenSet(StringComparer.Ordinal), StringComparer.Ordinal);
        TableLabels = b.TableLabels.ToFrozenDictionary(StringComparer.Ordinal);
        UnmappedEntities = b.Unmapped.ToFrozenDictionary(StringComparer.Ordinal);
        TableMigrations = b.TableMigrations.ToFrozenDictionary(StringComparer.Ordinal);
        EntityProjects = b.EntityProjects.ToFrozenDictionary(StringComparer.Ordinal);
        Scripts = b.Scripts.ToFrozenDictionary(HarnessText.PathComparer);
        HookVerbs = b.HookVerbs.ToFrozenSet(StringComparer.Ordinal);
        CSharp = b.CSharp;
        DbSets = b.DbSets.ToFrozenDictionary(StringComparer.Ordinal);
        Decisions = b.Decisions?.ToFrozenSet();
        Problems = [.. b.Problems];
        _spelling = b.Spelling.ToFrozenDictionary(HarnessText.PathComparer);
        _listedProjects = b.ListedProjects.ToFrozenSet(HarnessText.PathComparer);
        _listedProtos = b.ListedProtos.ToFrozenSet(HarnessText.PathComparer);
        _projectDirs = [.. b.ProjectDirs];
        _testsDirs = [.. b.TestsDirs];
    }

    public static RepoFacts Empty { get; } = new(null, new Builder());

    public string? Key { get; }

    /// <summary>Each project of the solutions outside the tests folders.</summary>
    public IReadOnlyList<RepoProject> Projects { get; }

    /// <summary>Rpcs by name, one per declaring service.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<RpcRef>> Rpcs { get; }

    /// <summary>Rpc name to the repository's types declaring a member of that name plus Async.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>> OwnMembers { get; }

    /// <summary>DbContext class name to its model snapshot's path.</summary>
    public IReadOnlyDictionary<string, string> Snapshots { get; }

    /// <summary>DbContext class name to how many migrations name it.</summary>
    public IReadOnlyDictionary<string, int> Migrations { get; }

    /// <summary>Entity class name to the tables mapped to it.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>> EntityTables { get; }

    /// <summary>Table name to the one label every parser writes for it.</summary>
    public IReadOnlyDictionary<string, string> TableLabels { get; }

    /// <summary>The unresolved node label of an entity mapped to no table.</summary>
    public IReadOnlyDictionary<string, string> UnmappedEntities { get; }

    /// <summary>Table name to the migration that first created it.</summary>
    public IReadOnlyDictionary<string, string> TableMigrations { get; }

    /// <summary>Entity class full name to the declaring project: a table's module.</summary>
    public IReadOnlyDictionary<string, string> EntityProjects { get; }

    /// <summary>PowerShell script texts, read when an install script is declared.</summary>
    public IReadOnlyDictionary<string, string> Scripts { get; }

    /// <summary>The keys of the hook verbs the code declares, as hook-verbs keys them.</summary>
    public IReadOnlySet<string> HookVerbs { get; }

    internal CSharpIndex CSharp { get; }

    /// <summary>DbSet property name to its entity's table.</summary>
    public IReadOnlyDictionary<string, string> DbSets { get; }

    /// <summary>Decision numbers the declared spec holds; null when no spec is declared.</summary>
    public IReadOnlySet<int>? Decisions { get; }

    public IReadOnlyList<string> Problems { get; }

    internal IEnumerable<string> Files => _spelling.Values;

    /// <summary>The deepest project folder holding the file is a listed project's, outside any tests folder.</summary>
    public bool IsCode(string file)
    {
        return OwnerOf(file) is not null;
    }

    public RepoProject? OwnerOf(string file)
    {
        if (_testsDirs.Any(d => HarnessText.IsUnder(file, d)))
            return null;
        var dir = _projectDirs.Where(d => HarnessText.IsUnder(file, d)).MaxBy(d => d.Length);
        return dir is null ? null : Projects.FirstOrDefault(p => string.Equals(p.Dir, dir, HarnessText.PathComparison));
    }

    /// <summary>A project the solutions list (every one without a solution).</summary>
    public bool IsListedProject(string csproj)
    {
        return _listedProjects.Contains(HarnessText.Norm(csproj));
    }

    public bool IsListedProto(string proto)
    {
        return _listedProtos.Contains(HarnessText.Norm(proto));
    }

    /// <summary>
    ///     The path in the disk's casing under the index root's spelling, to meet the Indexer's file node.
    /// </summary>
    public string Spell(string path, string? indexRepo)
    {
        ArgumentNullException.ThrowIfNull(path);
        var p = HarnessText.Norm(path);
        if (Key is null || !_spelling.TryGetValue(p, out var stored))
            return p;
        return indexRepo is null ? stored : HarnessText.Norm(indexRepo) + stored[Key.Length..];
    }

    internal sealed class Builder
    {
        public List<RepoProject> Projects { get; } = [];
        public Dictionary<string, List<RpcRef>> Rpcs { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, HashSet<string>> OwnMembers { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Snapshots { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> Migrations { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, HashSet<string>> EntityTables { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> TableLabels { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Unmapped { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> TableMigrations { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> EntityProjects { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Scripts { get; } = new(HarnessText.PathComparer);
        public HashSet<string> HookVerbs { get; } = new(StringComparer.Ordinal);
        public CSharpIndex CSharp { get; set; } = CSharpIndex.Empty;
        public Dictionary<string, string> DbSets { get; } = new(StringComparer.Ordinal);
        public HashSet<int>? Decisions { get; set; }
        public List<string> Problems { get; } = [];
        public Dictionary<string, string> Spelling { get; } = new(HarnessText.PathComparer);
        public HashSet<string> ListedProjects { get; } = new(HarnessText.PathComparer);
        public HashSet<string> ListedProtos { get; } = new(HarnessText.PathComparer);
        public List<string> ProjectDirs { get; } = [];
        public List<string> TestsDirs { get; } = [];
    }
}

/// <summary>
/// The facts of every configured repository. A file of no configured repository gets empty facts, and the miss is told.
/// </summary>
public sealed partial class ProjectCatalog
{
    private static readonly string[] SkippedDirectories = ["bin", "obj", "node_modules", ".git", ".vs", ".idea"];
    private readonly ConcurrentDictionary<string, byte> _misses = new(HarnessText.PathComparer);

    private readonly Dictionary<string, RepoFacts> _repos;

    private ProjectCatalog(Dictionary<string, RepoFacts> repos)
    {
        _repos = repos;
    }

    public IReadOnlyCollection<string> Repos => _repos.Keys;

    [GeneratedRegex(@"\[DbContext\(typeof\((?:[\w.]+\.)?(?<ctx>\w+)\)\)\]")]
    private static partial Regex DbContextAttribute();

    [GeneratedRegex(@"\bclass\s+(?<ctx>\w+)ModelSnapshot\b")]
    private static partial Regex SnapshotClass();

    [GeneratedRegex(@"\d{8,}_\w+\.Designer\.cs$")]
    private static partial Regex MigrationDesigner();

    [GeneratedRegex(@"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline)]
    private static partial Regex FileNamespace();

    [GeneratedRegex(@"/Migrations/\d{8,}_\w+\.cs$")]
    private static partial Regex MigrationFile();

    [GeneratedRegex(@"\b(?:class|record|interface|struct)\s+(\w+)")]
    private static partial Regex TypeName();

    [GeneratedRegex(@"DbSet<(\w+)>\s+(\w+)")]
    private static partial Regex DbSetProperty();

    [GeneratedRegex(@"Task\w*(?:<[^>]*>)?\s+\w+Async\(\s*(?<type>[\w.]+)\b")]
    private static partial Regex AnyAsyncHandler();

    /// <summary>Repositories asked for and not held since the last call.</summary>
    public IReadOnlyList<string> TakeMisses()
    {
        var misses = _misses.Keys.Order(StringComparer.Ordinal).ToList();
        foreach (var m in misses)
            _misses.TryRemove(m, out _);
        return misses;
    }

    /// <summary>The facts at repo, empty when not configured, which is recorded as a miss.</summary>
    public RepoFacts For(string? repo)
    {
        if (repo is null)
            return RepoFacts.Empty;
        if (_repos.TryGetValue(HarnessText.Norm(repo), out var f))
            return f;
        _misses.TryAdd(HarnessText.Norm(repo), 0);
        return RepoFacts.Empty;
    }

    /// <summary>
    /// Reads every configured repository within the Indexer's size cap. With a listing no ignored file is read.
    /// </summary>
    public static ProjectCatalog Read(ProjectOptions options, IRepoFiles? listing = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var repos = new Dictionary<string, RepoFacts>(HarnessText.PathComparer);
        foreach (var root in options.Repos ?? [])
        {
            var full = Path.GetFullPath(root);
            var repo = HarnessText.Norm(full);
            var b = new RepoFacts.Builder();
            if (!Directory.Exists(full))
            {
                b.Problems.Add($"{root}: repository missing");
                repos[repo] = new RepoFacts(repo, b);
                continue;
            }

            ReadRepo(options, full, repo, b, listing);
            repos[repo] = new RepoFacts(repo, b);
        }

        var catalog = new ProjectCatalog(repos);
        // a declared root that is no configured repository: the miss is told in the run's notes
        if (options.Root is { } root0)
            _ = catalog.For(Path.GetFullPath(root0));
        return catalog;
    }

    private static void ReadRepo(ProjectOptions options, string full, string repo, RepoFacts.Builder b,
        IRepoFiles? listing)
    {
        var files = Files(full, b.Problems, listing).Select(f => HarnessText.Norm(f)).ToList();
        foreach (var f in files)
            b.Spelling.TryAdd(f, f);
        b.TestsDirs.AddRange((options.TestsDirs ?? []).Select(d => HarnessText.Combine(repo, d)));
        var underTests = (string f) => b.TestsDirs.Any(d => HarnessText.IsUnder(f, d));
        var csprojs = files.Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToList();
        b.ProjectDirs.AddRange(csprojs.Select(HarnessText.DirectoryOf).Distinct(HarnessText.PathComparer));
        var listed = Listed(repo, files, b);
        foreach (var f in listed is null ? csprojs : csprojs.Where(listed.Contains))
            b.ListedProjects.Add(f);
        var buildProps = Read(HarnessText.Combine(repo, "Directory.Build.props"), []) is { } bp ? TryXml(bp) : null;
        foreach (var f in b.ListedProjects.Where(f => !underTests(f)).Order(StringComparer.Ordinal))
        {
            if (Read(f, b.Problems) is not { } t)
                continue;
            try
            {
                var doc = ProjectText.Xml(t, f, "Project");
                foreach (var (proto, _) in ProjectText.Items(doc, "Protobuf", "Include"))
                {
                    var path = ProjectText.PathFrom(HarnessText.DirectoryOf(f), proto);
                    if (proto.IndexOfAny(['*', '?']) >= 0)
                        b.Problems.Add(
                            $"{f}: lists the proto glob {proto}, which a parser does not expand: its rpcs are not derived");
                    else if (b.Spelling.TryGetValue(path, out var spelled))
                        b.ListedProtos.Add(spelled);
                    else
                        b.Problems.Add($"{f}: lists the proto {proto}, which is missing: its rpcs are not derived");
                }

                var assembly = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "AssemblyName")?.Value.Trim();
                var output = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "OutputType")?.Value.Trim();
                var name = HarnessText.FileNameOf(f)[..^".csproj".Length];
                b.Projects.Add(new RepoProject(f, HarnessText.DirectoryOf(f), name,
                    string.IsNullOrEmpty(assembly) ? null : assembly,
                    output is "Exe" or "WinExe", doc.Root?.Attribute("Sdk")?.Value,
                    NullableOf(doc) ?? NullableOf(buildProps)));
            }
            catch (FormatException ex)
            {
                b.Problems.Add(ex.Message);
            }
        }

        foreach (var proto in b.ListedProtos.Order(StringComparer.Ordinal))
        {
            if (Read(proto, b.Problems) is not { } t)
                continue;
            try
            {
                foreach (var r in ProtoParser.Rpcs(t, proto, repo))
                {
                    if (!b.Rpcs.TryGetValue(r.Name, out var refs))
                        b.Rpcs[r.Name] = refs = [];
                    if (!refs.Any(x => x.Key == r.Key))
                        refs.Add(new RpcRef(r.Key, r.Label));
                }
            }
            catch (FormatException ex)
            {
                b.Problems.Add(ex.Message);
            }
        }

        var facts = new RepoFacts(repo, b); // the code's extent, for IsCode
        var code = new List<(string Path, string Text, string Blank)>();
        foreach (var f in files.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && facts.IsCode(f)))
            if (Read(f, b.Problems) is { } t)
                code.Add((f, t, ProjectText.Blank(t)));
        // snapshots and migrations first: a context's status depends on them
        var snapshotEntities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (f, t, _) in code)
            if (f.EndsWith("ModelSnapshot.cs", StringComparison.Ordinal))
            {
                var ctx = DbContextAttribute().Match(t) is { Success: true } a ? a : SnapshotClass().Match(t);
                if (ctx.Success)
                    b.Snapshots.TryAdd(ctx.Groups["ctx"].Value, f);
                try
                {
                    foreach (var e in EfModelParser.SnapshotTables(t, f))
                    {
                        var entity = e.Entity[(e.Entity.LastIndexOf('.', StringComparison.Ordinal) + 1)..];
                        if (e.Table is null)
                        {
                            b.Unmapped.TryAdd(entity,
                                EfModelParser.UnmappedLabel(entity, "no ToTable in the model snapshot"));
                        }
                        else
                        {
                            Add(b.EntityTables, entity, e.Table);
                            b.TableLabels.TryAdd(e.Table, e.Table);
                            snapshotEntities.Add(e.Entity);
                        }
                    }
                }
                catch (FormatException ex)
                {
                    b.Problems.Add(ex.Message);
                }
            }
            else if (MigrationDesigner().IsMatch(f) && DbContextAttribute().Match(t) is { Success: true } a)
            {
                b.Migrations[a.Groups["ctx"].Value] = b.Migrations.GetValueOrDefault(a.Groups["ctx"].Value) + 1;
            }

        // the earliest migration by file name wins; a designer file's name holds a dot and never matches
        foreach (var (f, t, _) in code.Where(x => MigrationFile().IsMatch(x.Path))
                     .OrderBy(x => Path.GetFileName(x.Path), StringComparer.Ordinal)
                     .ThenBy(x => x.Path, StringComparer.Ordinal))
            foreach (var table in EfModelParser.MigrationTables(t))
                b.TableMigrations.TryAdd(table, Path.GetFileNameWithoutExtension(f));
        // the project declaring each entity class: a table's module
        if (snapshotEntities.Count > 0)
            foreach (var (f, _, blank) in code.Where(x => !x.Path.Contains("/Migrations/", StringComparison.Ordinal)))
            {
                var ns = FileNamespace().Match(blank);
                if (!ns.Success || facts.OwnerOf(f) is not { } owner)
                    continue;
                foreach (Match m in TypeName().Matches(blank))
                    if (snapshotEntities.Contains(ns.Groups[1].Value + "." + m.Groups[1].Value))
                        b.EntityProjects.TryAdd(ns.Groups[1].Value + "." + m.Groups[1].Value, owner.Name);
            }

        foreach (var (f, t, _) in code.Where(x => !x.Path.Contains("/Migrations/", StringComparison.Ordinal)))
        {
            if (EfModelParser.Context(t) is not { } c)
                continue;
            var status = b.Snapshots.ContainsKey(c.Name)
                ? null
                : EfModelParser.Status(b.Migrations.GetValueOrDefault(c.Name));
            foreach (var (entity, table, _) in c.Tables)
            {
                Add(b.EntityTables, entity, table);
                b.TableLabels.TryAdd(table, status is null ? table : $"{table} ({status})");
            }

            if (status is not null)
                foreach (var (entity, _) in c.Entities.Where(e => !c.Tables.Any(x => x.Entity == e.Entity)))
                    b.Unmapped.TryAdd(entity, EfModelParser.UnmappedLabel(entity, $"no ToTable and {status}"));
        }

        foreach (var entity in b.EntityTables.Keys)
            b.Unmapped.Remove(entity); // mapped by another context or the snapshot
        // the C# of the code and the DbSet properties of its contexts
        b.CSharp = CSharpIndex.Build(code.Select(x => new CsSource(x.Path, x.Text, facts.OwnerOf(x.Path)?.Name ?? "")));
        foreach (var (_, _, blank) in code)
            foreach (Match m in DbSetProperty().Matches(blank))
                if (b.EntityTables.TryGetValue(m.Groups[1].Value, out var tables))
                    b.DbSets.TryAdd(m.Groups[2].Value, tables.Order(StringComparer.Ordinal).First());
        // declared markers name code of the declared root only
        if (options.Root is not { } own || string.Equals(HarnessText.Norm(Path.GetFullPath(own)).TrimEnd('/'),
                repo.TrimEnd('/'), HarnessText.PathComparison))
            Checks(options, repo, code, b);
        // what a citation may name
        if (options.SpecFile is { } spec)
            b.Decisions = DecisionCitationsParser.Held(Read(HarnessText.Combine(repo, spec), []) ?? "",
                options.DecisionHeading);
        // for the install script's dot-sourcing
        if (options.InstallScript is not null)
            foreach (var f in files.Where(f => f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)))
                if (Read(f, b.Problems) is { } t)
                    b.Scripts[f] = t;
        if (b.Rpcs.Count > 0)
        {
            var decl = RpcMemberDeclaration(b.Rpcs.Keys);
            // only a file naming <Rpc>Async gets the declaration pattern
            var named = new Regex(@"\b(?:" + string.Join('|', b.Rpcs.Keys.Select(Regex.Escape)) + @")Async\b",
                RegexOptions.NonBacktracking);
            foreach (var (_, _, blank) in code)
            {
                if (!named.IsMatch(blank))
                    continue;
                var found = decl.Matches(blank).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)
                    .ToList();
                if (found.Count == 0)
                    continue;
                var types = TypeName().Matches(blank).Select(m => m.Groups[1].Value).ToList();
                foreach (var n in found)
                    foreach (var ty in types)
                        Add(b.OwnMembers, n, ty);
            }
        }

        Duplicates(options, repo, code, b);
    }

    /// <summary>Non-backtracking on purpose: the backtracking engine spent seconds on runs of blanked text.</summary>
    internal static Regex RpcMemberDeclaration(IEnumerable<string> rpcs)
    {
        return new Regex(
            @"^[ \t]+(?:(?:public|internal|private|protected|static|async|override|virtual|sealed)\s+)*[\w<>\[\],.? ]+\s+("
            + string.Join('|', rpcs.Select(Regex.Escape)) + @")Async\s*(?:<[^>]*>)?\(",
            RegexOptions.Multiline | RegexOptions.NonBacktracking);
    }

    // a declared name no code holds, or one a parser cannot read where it stands, is reported
    private static void Checks(ProjectOptions options, string repo, List<(string Path, string Text, string Blank)> code,
        RepoFacts.Builder b)
    {
        if (options.LogEntityAttribute is { } attribute)
        {
            var read = LogEntitiesParser.AttributeRegex(attribute);
            var any = false;
            foreach (var (f, _, blank) in code)
            {
                var matched = read.Matches(blank).Select(m => m.Index).ToHashSet();
                for (var i = blank.IndexOf("[" + attribute + "(", StringComparison.Ordinal);
                     i >= 0;
                     i = blank.IndexOf("[" + attribute + "(", i + 1, StringComparison.Ordinal))
                {
                    any = true;
                    if (!matched.Contains(i))
                        b.Problems.Add(
                            $"{f}: line {HarnessText.LineOf(blank, i)}: [{attribute}(...)] is not read (log-entities reads [{attribute}(\"name\")] on a class or record): its table does not read as logged");
                }
            }

            if (!any)
                b.Problems.Add(
                    $"{repo}: no entity carries the declared attribute [{attribute}(...)]: no table reads as logged");
        }

        if (options.HookRunType is { } run)
        {
            var read = HookVerbsParser.MemberRegex(run);
            var any = false;
            foreach (var (f, _, blank) in code)
            {
                var matched = read.Matches(blank).Select(m => HarnessText.LineOf(blank, m.Index)).ToHashSet();
                foreach (Match m in AnyAsyncHandler().Matches(blank))
                {
                    if (m.Groups["type"].Value != run)
                        continue;
                    var line = HarnessText.LineOf(blank, m.Index);
                    if (matched.Contains(line))
                        any = true;
                    else
                        b.Problems.Add(
                            $"{f}: line {line}: a handler taking {run} is not read as a hook verb (hook-verbs reads 'static async Task XAsync({run}' at the start of a line)");
                }
            }

            if (!any)
                b.Problems.Add($"{repo}: no hook verb takes the declared type {run}: no hook verb is derived");
        }
    }

    // one node implemented by both files
    private static void Duplicates(ProjectOptions options, string repo,
        List<(string Path, string Text, string Blank)> code, RepoFacts.Builder b)
    {
        var facts = new RepoFacts(repo, b);
        var where = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (f, t, _) in code)
        {
            var input = new ParseInput(f, t, 0, RepoPath: repo);
            var hookKeys = options.HookRunType is { } run
                ? CliVerbsParser.VerbKeys(input, t, facts, HookVerbsParser.MemberRegex(run), "hook ").ToList()
                : [];
            b.HookVerbs.UnionWith(hookKeys);
            var keys = CliVerbsParser.VerbKeys(input, t, facts).Concat(hookKeys);
            foreach (var key in keys.Distinct(StringComparer.Ordinal))
            {
                if (!where.TryGetValue(key, out var list))
                    where[key] = list = [];
                list.Add(f);
            }
        }

        foreach (var (key, list) in where.Where(p => p.Value.Count > 1).OrderBy(p => p.Key, StringComparer.Ordinal))
            b.Problems.Add(
                $"{key[(repo.Length + 1)..]}: verb declared in {list.Count} files ({string.Join(", ", list)}): one node, implemented by each");
    }

    private static XDocument? TryXml(string text)
    {
        try
        {
            return XDocument.Parse(text);
        }
        catch (XmlException)
        {
            return null; // an unreadable props file states no nullable setting
        }
    }

    private static bool? NullableOf(XDocument? doc)
    {
        return doc?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Nullable")?.Value.Trim() switch
        {
            "enable" => true,
            "disable" => false,
            _ => null
        };
    }

    /// <summary>
    ///     Projects the root solutions list, or null without a solution; unreadable or missing ones are problems.
    /// </summary>
    private static HashSet<string>? Listed(string repo, List<string> files, RepoFacts.Builder b)
    {
        var solutions = files.Where(f =>
            f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) && HarnessText.IsDirectChildOf(f, repo)).ToList();
        if (solutions.Count == 0)
            return null;
        var listed = new HashSet<string>(HarnessText.PathComparer);
        foreach (var sln in solutions)
        {
            if (Read(sln, b.Problems) is not { } t)
                continue;
            try
            {
                foreach (var (path, line) in ProjectText.Items(ProjectText.Xml(t, sln, "Solution"), "Project", "Path"))
                {
                    var p = ProjectText.PathFrom(repo, path);
                    if (b.Spelling.TryGetValue(p, out var spelled))
                        listed.Add(spelled);
                    else
                        b.Problems.Add($"{sln}: line {line}: lists the project {path}, which is missing");
                }
            }
            catch (FormatException ex)
            {
                b.Problems.Add(ex.Message);
            }
        }

        return listed;
    }

    /// <summary>The file's text, or null with a problem (unreadable or over the cap).</summary>
    private static string? Read(string file, List<string> problems)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Length > Indexer.MaxFileBytes)
            {
                problems.Add($"{file}: {info.Length} bytes, over the {Indexer.MaxFileBytes} byte cap: not read");
                return null;
            }

            return File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add($"{file}: {ex.Message}");
            return null;
        }
    }

    private static void Add(Dictionary<string, HashSet<string>> map, string key, string value)
    {
        if (!map.TryGetValue(key, out var set))
            map[key] = set = new HashSet<string>(StringComparer.Ordinal);
        set.Add(value);
    }

    /// <summary>A failed or empty listing falls back to the walk with a problem: never an empty repository.</summary>
    private static List<string> Files(string root, List<string> problems, IRepoFiles? listing)
    {
        if (listing is null)
            return Walk(root, problems);
        try
        {
            if (listing.List(root) is not { } listed)
                return Walk(root, problems); // no work tree: the walk
            if (listed.Files.Count > 0 || Walk(root, []).Count == 0)
            {
                problems.AddRange(listed.Problems);
                // git lists a tracked file deleted on disk: keep only existing ones
                return [.. Indexer.Listed(root, listed.Files, f => !Skipped(root, f))];
            }

            problems.Add(
                $"{root}: git lists no file of a tree that holds files: the tree is walked, ignored files included");
        }
        catch (InvalidOperationException ex)
        {
            problems.Add($"{root}: {ex.Message}: the tree is walked, ignored files included");
        }

        return Walk(root, problems);
    }

    private static bool Skipped(string root, string file)
    {
        return Path.GetRelativePath(root, file).Replace('\\', '/').Split('/').SkipLast(1)
            .Any(d => SkippedDirectories.Contains(d, StringComparer.OrdinalIgnoreCase));
    }

    private static List<string> Walk(string root, List<string> problems)
    {
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
            };
            return
            [
                .. Directory.EnumerateFiles(root, "*", options).Where(f => !Skipped(root, f))
                    .Order(StringComparer.Ordinal)
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add($"{root}: {ex.Message}");
            return [];
        }
    }
}

/// <summary>The project parsers' options and catalog, one per hub; listing null = walk the tree.</summary>
public sealed class ProjectSetup(ProjectOptions options, ProjectCatalog? catalog = null, IRepoFiles? listing = null)
    : IParserSnapshot
{
    private readonly ConcurrentDictionary<string, int> _unheld = new(HarnessText.PathComparer);
    private ProjectCatalog? _catalog = catalog;

    public ProjectOptions Options { get; } = options ?? throw new ArgumentNullException(nameof(options));

    /// <exception cref="InvalidOperationException">No snapshot was taken: a parser reads no disk.</exception>
    public ProjectCatalog Catalog => Volatile.Read(ref _catalog)
                                     ?? throw new InvalidOperationException(
                                         "the project catalog was never read: the Indexer refreshes it before a run (ProjectSetup.Refresh)");

    public string Name => "project catalog";

    public bool IsRead => Volatile.Read(ref _catalog) is not null;

    public IReadOnlyList<string> Refresh()
    {
        var fresh = ProjectCatalog.Read(Options, listing);
        Volatile.Write(ref _catalog, fresh);
        return [.. fresh.Repos.SelectMany(r => fresh.For(r).Problems)];
    }

    /// <summary>Changes to other C# wait for the next full run.</summary>
    public bool Covers(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!(Options.Repos ?? []).Any(r =>
                HarnessText.IsUnder(path, Path.GetFullPath(r)) || HarnessText.IsOneOf(path, [Path.GetFullPath(r)])))
            return false;
        var name = HarnessText.FileNameOf(path);
        return Directory.Exists(path) || !Path.HasExtension(name)
                                      || name.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) ||
                                      name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                                      || name.EndsWith(".proto", StringComparison.OrdinalIgnoreCase) ||
                                      name.EndsWith("ModelSnapshot.cs", StringComparison.Ordinal)
                                      || name.EndsWith(".Designer.cs", StringComparison.Ordinal) ||
                                      name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                                      || (Options.SpecFile is { } spec && HarnessText.IsOneOf(path,
                                          (Options.Repos ?? []).Select(r =>
                                              HarnessText.Combine(Path.GetFullPath(r), spec))));
    }

    /// <summary>Unconfigured repositories asked for, and citations of decisions a spec does not hold.</summary>
    public IReadOnlyList<string> TakeRunNotes()
    {
        var notes = _catalog is { } c
            ? c.TakeMisses().Select(r => $"{r}: not a configured repository: its project files and code derive nothing")
                .ToList()
            : [];
        foreach (var repo in _unheld.Keys.Order(StringComparer.Ordinal))
            if (_unheld.TryRemove(repo, out var count))
                notes.Add(
                    $"{repo}: {count} citations of decisions the spec does not hold: no decision node is made for them");
        return notes;
    }

    /// <summary>Counts citations of numbers the repository's spec does not hold, for the run's notes.</summary>
    internal void CitedUnheld(string repo, int count)
    {
        _unheld.AddOrUpdate(HarnessText.Norm(repo), count, (_, n) => n + count);
    }
}