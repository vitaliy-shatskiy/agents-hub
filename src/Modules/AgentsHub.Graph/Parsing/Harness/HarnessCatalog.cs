using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// A snapshot of what the harness roots hold (names, hook commands, script files), so a parser reads one file and
/// stays pure. A missing or unreadable root or file is listed in Problems, never skipped silently.
/// </summary>
public sealed class HarnessCatalog
{
    /// <summary>Folders the listing does not enter: no scripts of the user and possibly very many files.</summary>
    private static readonly string[] SkippedDirectories =
        [".git", "node_modules", ".venv", "venv", "site-packages", "__pycache__"];

    private readonly Dictionary<string, string> _files;
    private readonly Dictionary<string, string> _foreign;
    private readonly Dictionary<string, List<(string Manifest, string Id)>> _manifestHooks;

    private HarnessCatalog(IReadOnlySet<string> skills, IReadOnlySet<string> agents, IReadOnlySet<string> rules,
        IReadOnlySet<string> mcpServers,
        Dictionary<string, string> files, Dictionary<string, string> foreign, IReadOnlyList<string> problems,
        Dictionary<string, List<(string Manifest, string Id)>> manifestHooks)
    {
        _manifestHooks = manifestHooks;
        Skills = skills;
        Agents = agents;
        Rules = rules;
        McpServers = mcpServers;
        _files = files;
        _foreign = foreign;
        Problems = problems;
    }

    public IReadOnlySet<string> Skills { get; }

    public IReadOnlySet<string> Agents { get; }

    public IReadOnlySet<string> Rules { get; }

    /// <summary>
    ///     MCP server keys as their tool ids name them; a plugin's is plugin_&lt;plugin&gt;_&lt;server&gt;.
    /// </summary>
    public IReadOnlySet<string> McpServers { get; }

    public IReadOnlyList<string> Problems { get; }

    public int FileCount => _files.Count;

    public static HarnessCatalog Empty { get; } = new(new HashSet<string>(), new HashSet<string>(),
        new HashSet<string>(), new HashSet<string>(),
        new Dictionary<string, string>(), new Dictionary<string, string>(), [], []);

    /// <summary>The path as the catalog spells it, or null.</summary>
    public string? FileOf(string path)
    {
        return _files.GetValueOrDefault(HarnessText.Norm(path));
    }

    /// <summary>
    ///     The manifest's foreign hook with this command, or null: settings.json wires such a hook by command.
    /// </summary>
    public string? ForeignHookOf(string hookEvent, string command)
    {
        return _foreign.GetValueOrDefault(hookEvent + "\0" + command.Trim());
    }

    /// <summary>
    /// Hook ids the manifests declare for hookEvent in firing order, each once; with before, only from earlier
    /// manifests.
    /// </summary>
    public IReadOnlyList<string> ManifestHookIds(string hookEvent, string? before = null)
    {
        if (!_manifestHooks.TryGetValue(hookEvent, out var list))
            return [];
        IEnumerable<(string Manifest, string Id)> head = list;
        if (before is not null)
            head = list.TakeWhile(x =>
                !string.Equals(x.Manifest, HarnessText.Norm(before), HarnessText.PathComparison));
        return [.. head.Select(x => x.Id)];
    }

    public IReadOnlyList<string> EventsOfManifestHook(string id)
    {
        return [.. _manifestHooks.Where(e => e.Value.Exists(x => x.Id == id)).Select(e => e.Key)];
    }

    public static HarnessCatalog Read(HarnessOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var problems = new List<string>();
        foreach (var (file, what) in (options.SettingsFiles ?? []).Select(f => (f, "settings file"))
                 .Concat((options.HookManifests ?? []).Select(f => (f, "hook manifest")))
                 .Concat(options.RuleRegistry is null ? [] : new[] { (options.RuleRegistry, "rule registry") }))
            if (!File.Exists(file))
                problems.Add($"{file}: {what} missing");
        var skills = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in Existing(options.SkillRoots, "skill root", problems))
            foreach (var dir in Safe(() => Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal).ToList(),
                         root, problems))
            {
                var md = Path.Combine(dir, "SKILL.md");
                if (File.Exists(md) && Name(md, Path.GetFileName(dir), problems) is { } name)
                    skills.Add(name);
            }

        var agents = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in Existing(options.AgentRoots, "agent root", problems))
            foreach (var file in Safe(() => Directory.EnumerateFiles(root, "*.md").Order(StringComparer.Ordinal).ToList(),
                         root, problems))
                if (Name(file, Path.GetFileNameWithoutExtension(file), problems) is { } name)
                    agents.Add(name);
        var rules = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in Existing(options.RuleRoots, "rule root", problems))
            foreach (var file in Safe(() => Directory.EnumerateFiles(root, "*.md").Order(StringComparer.Ordinal).ToList(),
                         root, problems))
                rules.Add(Path.GetFileNameWithoutExtension(file));
        var servers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in options.McpConfigFiles ?? [])
        {
            if (!File.Exists(file))
            {
                problems.Add($"{file}: MCP configuration missing");
                continue;
            }

            if (new FileInfo(file).Length > Indexer.MaxFileBytes)
                problems.Add(
                    $"{file}: over the Indexer's {Indexer.MaxFileBytes} byte cap: its servers are named, but no file implements them");
            AddServers(file, null);
        }

        foreach (var root in Existing(options.ProjectRoots, "project root", problems))
            if (File.Exists(Path.Combine(root, ".mcp.json")))
                AddServers(Path.Combine(root, ".mcp.json"), null);
        foreach (var plugin in options.Plugins ?? [])
            if (!Directory.Exists(plugin.Dir))
                problems.Add($"{plugin.Dir}: plugin {plugin.Name} missing");
            else if (File.Exists(Path.Combine(plugin.Dir, ".mcp.json")))
                AddServers(Path.Combine(plugin.Dir, ".mcp.json"), plugin.Name);
        var foreign = new Dictionary<string, string>(StringComparer.Ordinal);
        var manifestHooks = new Dictionary<string, List<(string Manifest, string Id)>>(StringComparer.Ordinal);
        foreach (var manifest in (options.HookManifests ?? []).Where(File.Exists))
            try
            {
                var text = File.ReadAllText(manifest);
                foreach (var (ev, id, command) in SettingsHooksParser.ForeignHooks(text, HarnessText.Norm(manifest)))
                    foreign.TryAdd(ev + "\0" + command, id);
                foreach (var (ev, id) in SettingsHooksParser.ManifestHooks(text, HarnessText.Norm(manifest)))
                {
                    if (!manifestHooks.TryGetValue(ev, out var list))
                        manifestHooks[ev] = list = [];
                    if (!list.Exists(x => x.Id == id))
                        list.Add((HarnessText.Norm(manifest), id));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                problems.Add($"{manifest}: {ex.Message}");
            }

        var files = new Dictionary<string, string>(HarnessText.PathComparer);
        var walk = new EnumerationOptions
        {
            RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
        };
        var scriptRoots =
            (options.ToolsRoot is null ? [] : new[] { options.ToolsRoot }).Concat(options.ScriptRoots ?? []);
        foreach (var root in Existing([.. scriptRoots], "script root", problems))
            foreach (var file in Safe(() => FilesUnder(root, walk), root, problems))
            {
                if (HookCalleesParser.IsTestFile(Path.GetFileName(file)))
                    continue; // a test names what it exercises
                var key = HarnessText.Norm(Path.GetFullPath(file));
                files.TryAdd(key, key);
            }

        return new HarnessCatalog(skills, agents, rules, servers, files, foreign, problems, manifestHooks);

        void AddServers(string file, string? plugin)
        {
            try
            {
                foreach (var s in McpConfigParser.Servers(File.ReadAllText(file), HarnessText.Norm(file)))
                    servers.Add(plugin is null ? s.Name : McpConfigParser.PluginServer(plugin, s.Name));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                problems.Add($"{file}: {ex.Message}");
            }
        }
    }

    private static List<string> FilesUnder(string root, EnumerationOptions walk)
    {
        var result = new List<string>();
        var pending = new Stack<string>([root]);
        while (pending.TryPop(out var dir))
        {
            result.AddRange(Directory.EnumerateFiles(dir, "*", walk));
            foreach (var sub in Directory.EnumerateDirectories(dir, "*", walk))
                if (!SkippedDirectories.Contains(Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase))
                    pending.Push(sub);
        }

        return result;
    }

    private static IEnumerable<string> Existing(IReadOnlyList<string>? roots, string what, List<string> problems)
    {
        foreach (var root in roots ?? [])
            if (Directory.Exists(root))
                yield return Path.GetFullPath(root);
            else
                problems.Add($"{root}: {what} missing");
    }

    private static List<string> Safe(Func<List<string>> list, string root, List<string> problems)
    {
        try
        {
            return list();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add($"{root}: {ex.Message}");
            return [];
        }
    }

    /// <summary>The front matter's name, else fallback; null and a problem when unreadable.</summary>
    private static string? Name(string file, string fallback, List<string> problems)
    {
        try
        {
            var fm = HarnessText.FrontMatter(File.ReadAllText(file), HarnessText.Norm(file));
            return fm.TryGetValue("name", out var name) && name.Length > 0 ? name : fallback;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            problems.Add($"{file}: {ex.Message}");
            return null;
        }
    }
}

public sealed class HarnessSetup(HarnessOptions options, HarnessCatalog? catalog = null) : IParserSnapshot
{
    private HarnessCatalog? _catalog = catalog;

    public HarnessOptions Options { get; } = options ?? throw new ArgumentNullException(nameof(options));

    /// <exception cref="InvalidOperationException">No snapshot was taken: a parser reads no disk.</exception>
    public HarnessCatalog Catalog => Volatile.Read(ref _catalog)
                                     ?? throw new InvalidOperationException(
                                         "the harness catalog was never read: the Indexer refreshes it before a run (HarnessSetup.Refresh)");

    public string Name => "harness catalog";

    public bool IsRead => Volatile.Read(ref _catalog) is not null;

    public IReadOnlyList<string> Refresh()
    {
        var fresh = HarnessCatalog.Read(Options);
        Volatile.Write(ref _catalog, fresh);
        return fresh.Problems;
    }

    /// <summary>A path under a configured root, a configured file or a project root's .mcp.json.</summary>
    public bool Covers(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var o = Options;
        var roots = (o.ToolsRoot is null ? [] : new[] { o.ToolsRoot }).Concat(o.ScriptRoots ?? [])
            .Concat(o.SkillRoots ?? [])
            .Concat(o.AgentRoots ?? []).Concat(o.RuleRoots ?? []).Concat((o.Plugins ?? []).Select(p => p.Dir));
        var files = (o.SettingsFiles ?? []).Concat(o.HookManifests ?? []).Concat(o.McpConfigFiles ?? [])
            .Concat(o.RuleRegistry is null ? [] : [o.RuleRegistry])
            .Concat((o.ProjectRoots ?? []).Select(r => r + "/.mcp.json"));
        return roots.Any(r => HarnessText.IsUnder(path, r) || HarnessText.IsOneOf(path, [r])) ||
               HarnessText.IsOneOf(path, files);
    }
}