using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// cli-verbs: the verbs of a System.CommandLine CLI, keyed by where each is declared, so two classes' Add are two
/// verbs. The file implements the verb, and the verb references each rpc it calls (half confidence when two services
/// declare the name). Only code is read.
/// </summary>
public sealed partial class CliVerbsParser(ProjectSetup setup) : IGraphParser
{
    public string Name => "cli-verbs";

    public bool Accepts(string path)
    {
        return path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        if (!text.Contains("static Command ", StringComparison.Ordinal) ||
            !setup.Catalog.For(ProjectText.RepoOf(input)).IsCode(input.Path))
            return ParseResult.Empty;
        return Collect(input, text, setup.Catalog.For(ProjectText.RepoOf(input)), VerbMember(), NodeKinds.CliVerb,
            null);
    }

    [GeneratedRegex(@"^([ \t]*)(?:(?:public|internal|private)\s+)?static Command (\w+)\(", RegexOptions.Multiline)]
    private static partial Regex VerbMember();

    [GeneratedRegex(@"\bnew Command\(|^[^\n]*\)\s*=>\s*new\s*\(")]
    private static partial Regex CreatesCommand();

    [GeneratedRegex(@"\bnew\s+Command\(\s*""(?<n>[^""]+)""|=>\s*new\s*\(\s*""(?<n>[^""]+)""")]
    private static partial Regex CommandName();

    [GeneratedRegex(@"\b(?:class|record|struct|interface)\s+(\w+)")]
    private static partial Regex TypeName();

    /// <summary>
    ///     The verbs of a file; keyed by class and member when hookInfix is null, else by the kebab name after it.
    /// </summary>
    internal static IEnumerable<Verb> Find(ParseInput input, string text, RepoFacts facts, Regex member,
        string? hookInfix)
    {
        var repo = ProjectText.RepoOf(input);
        var owner = facts.OwnerOf(input.Path);
        var assembly = owner is { } o ? (o.Assembly ?? o.Name) + " " : "";
        var code = ProjectText.Blank(text);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var types = TypeName().Matches(code)
            .ToList(); // a member's class is the last type declared before it
        foreach (var (m, body) in ProjectText.Segments(code, member))
        {
            var rpcs = ProjectText.RpcCalls(body, code, m.Index, facts).ToList();
            if (hookInfix is null && !CreatesCommand().IsMatch(body) && rpcs.Count == 0)
                continue;
            var method = m.Groups[2].Value;
            string key, label;
            if (hookInfix is null)
            {
                var cls = types.LastOrDefault(t => t.Index < m.Index)?.Groups[1].Value;
                var where = cls is null ? method : $"{cls}.{method}";
                var names = CommandName().Matches(text.Substring(m.Index, body.Length)).Select(n => n.Groups["n"].Value)
                    .Distinct(StringComparer.Ordinal).ToList();
                key = ProjectText.InRepo(repo, assembly + where);
                label =
                    $"{assembly}{(names.Count > 0 ? string.Join('/', names) : ProjectText.Kebab(method))} ({where})";
            }
            else
            {
                label = assembly + hookInfix + ProjectText.Kebab(method);
                key = ProjectText.InRepo(repo, label);
            }

            if (seen.Add(key))
                yield return new Verb(key, label, HarnessText.LineOf(text, m.Index + m.Groups[1].Length), rpcs);
        }
    }

    /// <summary>The verb keys a file declares, for the check of verbs declared twice.</summary>
    internal static IEnumerable<string> VerbKeys(ParseInput input, string text, RepoFacts facts, Regex? member = null,
        string? hookInfix = null)
    {
        return Find(input, text, facts, member ?? VerbMember(), hookInfix).Select(v => v.Key);
    }

    internal static ParseResult Collect(ParseInput input, string text, RepoFacts facts, Regex member, string kind,
        string? hookInfix)
    {
        var file = HarnessText.FileOf(input);
        var hits = new List<Hit>();
        foreach (var v in Find(input, text, facts, member, hookInfix))
        {
            var node = new NodeDraft(new NodeRef(kind, v.Key), v.Label);
            hits.Add(new Hit(file, node, EdgeKinds.Implements, v.Line));
            foreach (var (rpc, index) in v.Rpcs)
                foreach (var (target, confidence) in ProjectText.RpcTargets(rpc, facts))
                    hits.Add(new Hit(node.Ref, target, EdgeKinds.References, HarnessText.LineOf(text, index), confidence));
        }

        return Hits.Collect(hits);
    }

    internal sealed record Verb(string Key, string Label, int Line, IReadOnlyList<(string Rpc, int Index)> Rpcs);
}