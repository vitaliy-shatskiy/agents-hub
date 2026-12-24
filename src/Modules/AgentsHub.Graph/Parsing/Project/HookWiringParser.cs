using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// hook-wiring: a settings hook that runs a repository's assembly with "hook verb", or its program "{assembly}-hook" with the
/// verb alone, runs that hook-verb node (D84).
/// Several declaring repositories share the confidence; an undeclared verb is an unresolved node. The real settings
/// files are read: what is wired is what Claude Code runs.
/// </summary>
public sealed class HookWiringParser(HarnessSetup harness, ProjectSetup project) : IGraphParser
{
    private const string HookWord = "hook";
    private const string HookProgram = "-hook";

    private readonly SettingsHooksParser _settings = new(harness);

    public string Name => "hook-wiring";

    public bool Accepts(string path)
    {
        return HarnessText.IsOneOf(path, harness.Options.SettingsFiles);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var entries = _settings.Wired(input);
        var catalog = project.Catalog;
        var repos = catalog.Repos.Order(StringComparer.Ordinal).Select(catalog.For).ToList();
        var hits = new List<Hit>();
        foreach (var entry in entries)
        {
            var (exe, rest) = Executable(entry.Command);
            var words = rest.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Concat(entry.Args)
                .ToList();
            var at = words.IndexOf(HookWord);
            if (at < 0 && exe.EndsWith(HookProgram, StringComparison.OrdinalIgnoreCase))
                exe = exe[..^HookProgram.Length];
            else if (at < 0)
                continue;
            if (exe.Length == 0 || at + 1 >= words.Count)
                continue;
            var verb = words[at + 1];
            var stated = new List<(string Key, string Label)>();
            var declared = new List<(string Key, string Label)>();
            foreach (var facts in repos)
                foreach (var assembly in facts.Projects.Select(p => p.Assembly ?? p.Name).Distinct(StringComparer.Ordinal)
                             .Where(a => string.Equals(a, exe, StringComparison.OrdinalIgnoreCase)))
                {
                    var label = $"{assembly} {HookWord} {verb}";
                    var key = ProjectText.InRepo(facts.Key, label);
                    stated.Add((key, label));
                    if (facts.HookVerbs.Contains(key))
                        declared.Add((key, label));
                }

            var targets = declared.Count > 0 ? declared : stated;
            foreach (var hook in entry.Hooks)
                foreach (var (key, label) in targets)
                    hits.Add(new Hit(hook.Ref,
                        new NodeDraft(new NodeRef(NodeKinds.HookVerb, key), label, declared.Count == 0), EdgeKinds.Runs,
                        entry.Line,
                        1.0 / targets.Count));
        }

        return Hits.Collect(hits);
    }

    /// <summary>The command's executable without folder and .exe, and the rest.</summary>
    private static (string Exe, string Tail) Executable(string command)
    {
        string first, rest;
        if (command.Length > 1 && command[0] is '"' or '\'' && command.IndexOf(command[0], 1, StringComparison.Ordinal) is var close and > 0)
        {
            (first, rest) = (command[1..close], command[(close + 1)..]);
        }
        else
        {
            var space = command.IndexOfAny([' ', '\t']);
            (first, rest) = space < 0 ? (command, "") : (command[..space], command[space..]);
        }

        var exe = first.Split('/', '\\')[^1];
        return (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe, rest);
    }
}