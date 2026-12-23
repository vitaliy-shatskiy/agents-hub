using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.TextRefs;

/// <summary>
/// commits: a 7-40 character hex hash in a git context (after "commit" or the repository's name) as a cites edge.
/// An all-digit candidate counts only where the context leaves no doubt. Without a repository nothing is a commit.
/// Patterns are linear and bounded by ParseLimits.MatchTimeout.
/// </summary>
public sealed partial class CommitParser : IFileOnlyParser
{
    /// <summary>One or more hashes separated by ",", "and" or "&amp;".</summary>
    private const string HashList =
        @"`?(?<hash>[0-9a-fA-F]{7,40})(?![0-9A-Za-z_]|\.\w)`?(?:(?:\s*,\s*(?:and\s+)?|\s+and\s+|\s*&\s*)`?(?<hash>[0-9a-fA-F]{7,40})(?![0-9A-Za-z_]|\.\w)`?)*";

    private static readonly ConcurrentDictionary<string, Regex> RepoContexts = new(StringComparer.Ordinal);

    public string Name => "commits";

    public bool Accepts(string path)
    {
        return TextRefScan.IsText(path);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var repo = input.RepoPath is null ? null : TextRefScan.NormalizePath(input.RepoPath);
        if (repo is null)
            return ParseResult.Empty;
        var repoContext = RepoContext(repo);
        return TextRefScan.Collect(TextRefScan.SourceOf(input), EdgeKinds.Cites,
            from l in TextRefScan.Lines(input.Text)
            from m in Keyword().Matches(l.Text).Concat(repoContext.Matches(l.Text)).OrderBy(m => m.Index)
            from hash in Hashes(l.Text, m)
            select (new NodeDraft(new NodeRef(NodeKinds.Commit, $"{repo}@{hash}"), hash[..7]), l.Line));
    }

    [GeneratedRegex(@"\b(?<keyword>(?i:commits?))(?:\s*:\s*|\s+|/)" + HashList, RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex Keyword();

    private static IEnumerable<string> Hashes(string line, Match m)
    {
        var captures = m.Groups["hash"].Captures;
        var sure = m.Groups["keyword"].Length == "commit".Length || captures.Any(c => c.Value.Any(char.IsAsciiLetter));
        foreach (Capture c in captures)
            if (sure || c.Value.Any(char.IsAsciiLetter) || (c.Index > 0 && line[c.Index - 1] == '`'))
                yield return new string([
                    .. c.Value.Select(ch => ch is >= 'A' and <= 'F' ? (char)(ch + ('a' - 'A')) : ch)
                ]);
    }

    // one regex per repository, built once; the cache is cleared past a few hundred
    private static Regex RepoContext(string repo)
    {
        if (RepoContexts.TryGetValue(repo, out var cached))
            return cached;
        if (RepoContexts.Count >= 256)
            RepoContexts.Clear();
        var name = Regex.Escape(repo[(repo.LastIndexOf('/', StringComparison.Ordinal) + 1)..]);
        var path = string.Join(@"[\\/]+", repo.Split('/').Select(Regex.Escape));
        var regex = new Regex(@"(?<![\w./\\:-])(?:" + path + "|" + name + @")(?:@|\s*:\s*|\s+)" + HashList,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, ParseLimits.MatchTimeout);
        return RepoContexts.GetOrAdd(repo, regex);
    }
}