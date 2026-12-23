using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.TextRefs;

/// <summary>
/// paths: absolute paths and relative paths with a directory and an extension, as cites edges to file nodes.
/// A relative path is keyed under the input's repository, else dropped, or bare names would merge across projects.
/// Variable-prefixed paths, URLs, versions and dates are not paths.
/// </summary>
public sealed partial class PathParser : IFileOnlyParser
{
    private const string Segment = @"[\w.@+-]+";
    private const string Extension = @"\.(?=[0-9]*[A-Za-z])[A-Za-z0-9]{1,8}";

    public string Name => "paths";

    public bool Accepts(string path)
    {
        return TextRefScan.IsText(path);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var repo = input.RepoPath is null ? null : TextRefScan.NormalizePath(input.RepoPath);
        return TextRefScan.Collect(TextRefScan.SourceOf(input), EdgeKinds.Cites,
            from l in TextRefScan.Lines(input.Text)
            let text = Url().Replace(l.Text, m => new string(' ', m.Length))
            from Match m in PathRef().Matches(text)
            let raw = m.Groups["path"].Value.TrimEnd('.', ',', ';', ':')
            let key = Key(raw, repo)
            where key is not null
            select (new NodeDraft(new NodeRef(NodeKinds.File, key), key[(key.LastIndexOf('/', StringComparison.Ordinal) + 1)..]), l.Line));
    }

    [GeneratedRegex(
        @"(?<![A-Za-z0-9+.-])[A-Za-z][A-Za-z0-9+.-]*://\S+|(?<![\w.@/\\-])(?:www\.[\w-]+(?:\.[\w-]+)*|(?:[A-Za-z0-9-]+\.)+(?:com|org|net|io|dev|app|ai|co|edu|gov|info|me|ru|ua|de|uk|eu))/\S*",
        RegexOptions.IgnoreCase, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex Url();

    [GeneratedRegex(@"(?<![\w/\\.:~%$}-])(?<path>(?:[A-Za-z]:[\\/]" + Segment + @"(?:[\\/]+" + Segment +
                    @")*[\\/]?)|(?:/" + Segment + @"(?:/"
                    + Segment + @")+/?)|(?:(?:\.[\\/]+)*(?=[\w.@+-]*[A-Za-z])" + Segment + @"(?:[\\/]+" + Segment +
                    @")*[\\/]+(?:" + Segment + Extension
                    + @"|\.[\w-]+)))(?![\w\\/-]|\.[\w\\/-])", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex PathRef();

    private static string? Key(string raw, string? repo)
    {
        var p = TextRefScan.NormalizePath(raw);
        if (p is null || p.Split('/').Any(s => s.EndsWith('.', StringComparison.Ordinal) && s is not ("." or "..")))
            return null;
        if (p.StartsWith('/', StringComparison.Ordinal) || (p.Length >= 2 && p[1] == ':'))
            return p;
        return repo is null ? null : TextRefScan.NormalizePath(repo + "/" + p);
    }
}