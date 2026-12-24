using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// proto: the file implements each rpc node, keyed by repository, package, service and rpc. Only a proto a project
/// of the code lists is read. A service block never closed throws FormatException.
/// </summary>
public sealed partial class ProtoParser(ProjectSetup setup) : IGraphParser
{
    public string Name => "proto";

    public bool Accepts(string path)
    {
        return path.EndsWith(".proto", StringComparison.OrdinalIgnoreCase);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var repo = ProjectText.RepoOf(input);
        if (!setup.Catalog.For(repo).IsListedProto(input.Path))
            return ParseResult.Empty;
        var file = HarnessText.FileOf(input);
        return Hits.Collect(Rpcs(text, input.Path, repo)
            .Select(r => new Hit(file, new NodeDraft(new NodeRef(NodeKinds.Rpc, r.Key), r.Label), EdgeKinds.Implements,
                r.Line)));
    }

    [GeneratedRegex(@"^\s*package\s+([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex Package();

    [GeneratedRegex(@"\bservice\s+(?<name>\w+)\s*\{")]
    private static partial Regex ServiceStart();

    [GeneratedRegex(@"\brpc\s+(?<name>\w+)\s*\(\s*(stream\s+)?[\w.]+\s*\)\s*returns\s*\(\s*(stream\s+)?[\w.]+\s*\)")]
    private static partial Regex Rpc();

    internal static IEnumerable<(string Name, string Key, string Label, int Line)> Rpcs(string text, string path,
        string? repo)
    {
        // same-length blanks keep offsets and lines
        var src = ProjectText.Blank(text);
        var pkg = Package().Match(src) is { Success: true } p ? p.Groups[1].Value + "." : "";
        var result = new List<(string, string, string, int)>();
        foreach (Match s in ServiceStart().Matches(src))
        {
            var open = s.Index + s.Length - 1;
            var close = ProjectText.Closing(src, open);
            if (close < 0)
                throw new FormatException(
                    $"{path}: line {HarnessText.LineOf(src, s.Index)}: a service block is never closed (no matching '}}')");
            for (var r = Rpc().Match(src, open, close - open); r.Success; r = r.NextMatch())
            {
                var name = r.Groups["name"].Value;
                var label = $"{s.Groups["name"].Value}.{name}";
                result.Add((name, ProjectText.InRepo(repo, pkg + label), label, HarnessText.LineOf(src, r.Index)));
            }
        }

        return result;
    }
}