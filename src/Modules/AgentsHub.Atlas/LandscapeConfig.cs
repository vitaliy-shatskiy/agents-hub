using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas;

/// <summary>
///     The landscape configuration read as the Atlas's options; Problems is what could not be read, with reasons.
/// </summary>
public sealed record LandscapeMapping(
    HarnessOptions Harness,
    ProjectOptions Project,
    IReadOnlyList<string> Repos,
    IReadOnlyList<string> Problems,
    bool Probe = true);

/// <summary>
/// Maps the landscape configuration file and planned/roles.json to HarnessOptions and ProjectOptions.
/// Paths expand %VAR% and ~, and are relative to the configuration's folder. A key set to false means none; one left
/// out means its default, or none without one.
/// </summary>
public static partial class LandscapeConfig
{
    private static readonly JsonDocumentOptions Lenient = new()
    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    [GeneratedRegex("%([A-Za-z0-9_]+)%")]
    private static partial Regex EnvVariable();

    /// <summary>Reads configFile and rolesFile (null = planned/roles.json beside the configuration).</summary>
    /// <param name="home">What ~ stands for, and HarnessOptions.Home.</param>
    /// <param name="environment">An environment variable's value, null when unset.</param>
    /// <exception cref="FormatException">The configuration is missing or is no JSON object.</exception>
    public static LandscapeMapping Read(string configFile, string? rolesFile, string home,
        Func<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(home);
        ArgumentNullException.ThrowIfNull(environment);
        var configDir = Path.GetDirectoryName(Path.GetFullPath(configFile)) ?? ".";
        var problems = new List<string>();
        using var config = Load(configFile) ??
                           throw new FormatException($"{configFile}: the landscape configuration is missing");
        var root = config.RootElement;

        string? Expand(string? p)
        {
            return p is null ? null : ExpandPath(p, configDir, home, environment);
        }

        var sources = Obj(root, "sources");
        var hooks = Obj(sources, "hooks");
        var host = Obj(hooks, "host");
        var tools = Obj(sources, "tools");
        var plugins = ReadPlugins(Expand(Str(Obj(sources, "plugins"), "installedFile")), problems, configDir, home,
            environment);
        var skills = Obj(sources, "skills");
        var agents = Obj(sources, "agents");
        var rules = Obj(sources, "rules");
        var mcp = Obj(sources, "mcp");
        var toolsRoot = Expand(Str(tools, "root"));
        var harness = new HarnessOptions(
            home,
            toolsRoot,
            toolsRoot is null || IsFalse(tools, "sharedTier") ? null : Str(tools, "sharedTier") ?? "shared",
            List(Expand(
                IsFalse(hooks, "settings") ? null : Str(hooks, "settings") ?? Str(Obj(root, "core"), "settings"))),
            List(Expand(Str(hooks, "manifest"))),
            host is { } h
                ? new HookHostShape(Str(h, "run"), Str(h, "event"), Str(h, "member"), Str(h, "exe"),
                    Strings(h, "wrappers"))
                : null,
            [],
            [.. Dirs(skills, Expand), .. PluginDirs(skills, plugins, "skills")],
            [.. Dirs(agents, Expand), .. PluginDirs(agents, plugins, "agents")],
            Strings(agents, "kindWords"),
            Dirs(rules, Expand),
            Expand(Str(rules, "registry")),
            List(Expand(Str(mcp, "claudeJson"))),
            Plugins: Flag(mcp, "plugins") ? plugins : []);
        var project = Obj(root, "project");
        var noProject = root.TryGetProperty("project", out var pv) && pv.ValueKind == JsonValueKind.False;
        var rolesPath = rolesFile is not null ? Path.GetFullPath(rolesFile)
            : noProject || (project is { } p0 && p0.TryGetProperty("roles", out var rv) &&
                            rv.ValueKind == JsonValueKind.False) ? null
            : Expand(Str(project, "roles")) ?? Path.Combine(configDir, "planned", "roles.json");
        var projectOptions = new ProjectOptions();
        if (rolesPath is not null)
        {
            using var roles = Load(rolesPath, problems);
            if (roles is not null)
            {
                var r = roles.RootElement;
                projectOptions = new ProjectOptions(
                    TestsDirs: List(Str(Obj(r, "dirs"), "tests")),
                    LogEntityAttribute: Str(Obj(r, "markers"), "logEntityAttribute"),
                    ChangeLogTable: Str(Obj(r, "markers"), "changeLogTable"),
                    HookRunType: Str(Obj(r, "markers"), "hookRunType"),
                    DecisionLetter: Str(Obj(r, "spec"), "citation"),
                    SpecFile: Str(Obj(r, "files"), "spec"),
                    DecisionHeading: Str(Obj(r, "spec"), "heading"),
                    DecisionSuperseded: Strings(Obj(r, "spec"), "superseded"),
                    DecisionAmended: Strings(Obj(r, "spec"), "amended"),
                    InstallScript: Str(Obj(r, "files"), "install"),
                    PipeSetting: Str(Obj(r, "deploy"), "pipeSetting"),
                    Stores: r.TryGetProperty("stores", out var st) && st.ValueKind == JsonValueKind.Array
                        ?
                        [
                            .. st.EnumerateArray().Where(s => Str(s, "id") is not null)
                                .Select(s => new DeclaredStore(Str(s, "id")!, Str(s, "label") ?? Str(s, "id")!,
                                    Str(s, "sub"), Strings(s, "classes") ?? [], Strings(s, "fileUsers")))
                        ]
                        : null,
                    Access: r.TryGetProperty("access", out var ac) && ac.ValueKind == JsonValueKind.Array
                        ?
                        [
                            .. ac.EnumerateArray().Where(a => Str(a, "class") is not null && Str(a, "kind") is not null)
                                .Select(a => new DeclaredAccess(Str(a, "class")!, Str(a, "kind")!))
                        ]
                        : null);
            }
        }

        // project.scenarios defaults to planned/scenarios.json beside the configuration; false = none
        if (!noProject)
        {
            var scenarios = project is { } p1 && p1.TryGetProperty("scenarios", out var sv) &&
                            sv.ValueKind == JsonValueKind.False
                ? null
                : Expand(Str(project, "scenarios")) ??
                  (File.Exists(Path.Combine(configDir, "planned", "scenarios.json"))
                      ? Path.Combine(configDir, "planned", "scenarios.json")
                      : null);
            // project.sessions: full-path globs of past sessions' texts, expanded as paths are
            projectOptions = projectOptions with
            {
                PlannedFile = Expand(Str(project, "planned")),
                ScenariosFile = scenarios,
                SessionSources = Strings(project, "sessions") is { } sessions
                    ? [.. sessions.Select(s => Expand(s)!)]
                    : null
            };
        }

        IReadOnlyList<string> repos = noProject
            ? []
            : [Expand(Str(project, "root")) ?? Path.GetFullPath(Path.Combine(configDir, "..", ".."))];
        // these files describe this repository alone; only project.probe: false turns the deployment probe off
        return new LandscapeMapping(harness, repos.Count > 0 ? projectOptions with { Root = repos[0] } : projectOptions,
            repos, problems,
            !IsFalse(project, "probe"));
    }

    /// <summary>Expands %VAR% (left as written when unset) and ~; a relative path is relative to configDir.</summary>
    public static string ExpandPath(string path, string configDir, string home, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(environment);
        var s = EnvVariable().Replace(path, m => environment(m.Groups[1].Value) ?? m.Value);
        if (Path.DirectorySeparatorChar == '/')
            s = s.Replace('\\', '/'); // the example configuration is written for Windows
        if (s == "~" || s.StartsWith("~/", StringComparison.Ordinal) || s.StartsWith("~\\", StringComparison.Ordinal))
            s = Path.Join(home, s.Length > 2 ? s[2..] : "");
        return Path.GetFullPath(Path.Combine(configDir, s));
    }

    // {"plugins": {"name@market": [{"installPath": ...}]}} or the map itself; an entry without an install path is
    // skipped and said
    private static List<HarnessPlugin> ReadPlugins(string? file, List<string> problems, string configDir, string home,
        Func<string, string?> environment)
    {
        if (file is null)
            return [];
        using var doc = Load(file, problems);
        if (doc is null)
            return [];
        var map = doc.RootElement.TryGetProperty("plugins", out var p) && p.ValueKind == JsonValueKind.Object
            ? p
            : doc.RootElement;
        var result = new List<HarnessPlugin>();
        foreach (var entry in map.EnumerateObject())
        {
            var e = entry.Value.ValueKind == JsonValueKind.Array
                ? entry.Value.EnumerateArray().FirstOrDefault()
                : entry.Value;
            if (e.ValueKind == JsonValueKind.Object && Str(e, "installPath") is { Length: > 0 } dir)
                result.Add(new HarnessPlugin(entry.Name.Split('@')[0],
                    ExpandPath(dir, Path.GetDirectoryName(file) ?? configDir, home, environment)));
            else
                problems.Add(
                    $"{file}: plugin {entry.Name} has no installPath: its servers, skills and agents are not read");
        }

        return result;
    }

    private static IEnumerable<string> PluginDirs(JsonElement? section, List<HarnessPlugin> plugins, string folder)
    {
        return Flag(section, "plugins") ? plugins.Select(p => Path.Combine(p.Dir, folder)).Where(Directory.Exists) : [];
    }

    private static List<string> Dirs(JsonElement? section, Func<string?, string?> expand)
    {
        return section is { } s && s.TryGetProperty("dirs", out var dirs) && dirs.ValueKind == JsonValueKind.Array
            ?
            [
                .. dirs.EnumerateArray().Select(d => d.ValueKind == JsonValueKind.Object ? Str(d, "path") : null)
                    .Select(expand).OfType<string>()
            ]
            : [];
    }

    private static bool IsFalse(JsonElement? e, string name)
    {
        return e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) &&
               v.ValueKind == JsonValueKind.False;
    }

    // anything but false is on
    private static bool Flag(JsonElement? section, string name)
    {
        return section is not { } s || !s.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.False;
    }

    private static JsonElement? Obj(JsonElement? e, string name)
    {
        return e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) &&
               v.ValueKind == JsonValueKind.Object
            ? v
            : null;
    }

    private static string? Str(JsonElement? e, string name)
    {
        return e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) &&
               v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s
            ? s
            : null;
    }

    private static List<string>? Strings(JsonElement? e, string name)
    {
        return e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) &&
               v.ValueKind == JsonValueKind.Array
            ? [.. v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)]
            : null;
    }

    private static List<string>? List(string? one)
    {
        return one is null ? null : [one];
    }

    private static JsonDocument? Load(string file, List<string>? problems = null)
    {
        try
        {
            var doc = JsonDocument.Parse(File.ReadAllText(file), Lenient);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                return doc;
            doc.Dispose();
            return Fail($"{file}: the JSON is no object");
        }
        catch (FileNotFoundException)
        {
            return problems is null ? null : Fail($"{file}: missing");
        }
        catch (DirectoryNotFoundException)
        {
            return problems is null ? null : Fail($"{file}: missing");
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return Fail($"{file}: {ex.Message}");
        }

        JsonDocument? Fail(string problem)
        {
            if (problems is null)
                throw new FormatException(problem);
            problems.Add(problem);
            return null;
        }
    }
}