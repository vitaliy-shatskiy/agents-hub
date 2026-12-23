using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.TextRefs;

/// <summary>
/// task-ids: ids whose key is one of the input's project keys, as cites edges. Code is read too.
/// </summary>
public sealed partial class TaskIdParser : IFileOnlyParser
{
    public string Name => "task-ids";

    public bool Accepts(string path)
    {
        return TextRefScan.IsText(path);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.ProjectKeys is not { Count: > 0 } keys)
            return ParseResult.Empty;
        return TextRefScan.Collect(TextRefScan.SourceOf(input), EdgeKinds.Cites,
            from l in TextRefScan.Lines(input.Text)
            from Match m in TaskId().Matches(l.Text)
            where keys.Contains(m.Groups["key"].Value) && m.Groups["n"].Value.TrimStart('0').Length > 0
            let id = $"{m.Groups["key"].Value}-{m.Groups["n"].Value.TrimStart('0')}"
            select (new NodeDraft(new NodeRef(NodeKinds.Task, id), id), l.Line));
    }

    [GeneratedRegex(@"\b(?<key>[A-Z][A-Z0-9]{1,9})-(?<n>[0-9]+)\b", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex TaskId();
}