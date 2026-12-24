using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Parsing.Sessions;

/// <summary>
/// session-summary: a past session's text as one node per heading section. Its edges are references, never cites,
/// so no summary makes a source a fingerprinted one (D95). It reads only the files its globs name; no LLM.
/// </summary>
public sealed partial class SessionSummaryParser : IFileOnlyParser
{
    public const string ParserName = "session-summary";

    public const string Origin = "parser:" + ParserName;

    /// <summary>A part's most characters, far below the attribute cap.</summary>
    public const int MaxChunkChars = 4000;

    private const int MaxLabelChars = 160;

    private static readonly TaskIdParser Tasks = new();
    private static readonly PathParser Paths = new();
    private static readonly CommitParser Commits = new();

    private readonly IReadOnlyList<Regex> _globs;

    /// <param name="globs">Full-path globs; null or empty: the parser accepts nothing.</param>
    public SessionSummaryParser(IReadOnlyList<string>? globs)
    {
        _globs = [.. (globs ?? []).Where(g => !string.IsNullOrWhiteSpace(g)).Select(GlobRegex)];
    }

    public string Name => ParserName;

    public bool Accepts(string path)
    {
        return _globs.Count > 0 && TextRefScan.NormalizePath(path) is { } key && _globs.Any(g => g.IsMatch(key));
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var path = TextRefScan.NormalizePath(input.Path) ?? input.Path;
        var lines = input.Text.ReplaceLineEndings("\n").Split('\n');
        var date = DateInPath().Matches(path).LastOrDefault()?.Groups["date"].Value;
        var sections = Sections(lines, out var title);
        title ??= Path.GetFileNameWithoutExtension(path);

        var nodes = new List<NodeDraft>();
        var edges = new List<EdgeDraft>();
        var attrs = new List<NodeAttrDraft>();
        var n = 0;
        foreach (var section in sections)
        {
            var parts = Parts(section.Lines);
            for (var p = 0; p < parts.Count; p++)
            {
                var part = parts[p];
                var text = string.Join('\n', part.Select(l => l.Text)).Trim();
                if (!text.Any(char.IsLetterOrDigit))
                    continue;
                var start = part[0].Line;
                var node = new NodeRef(NodeKinds.SessionSummary, $"{path}#{++n}");
                var heading = section.Level == 1 ? null : section.Heading;
                var label = (heading is null ? title : $"{title} - {heading}") +
                            (parts.Count > 1 ? $" ({p + 1}/{parts.Count})" : "");
                label = label.Length <= MaxLabelChars ? label : label[..(MaxLabelChars - 3)] + "...";
                var refs = Refs(
                    new ParseInput(input.Path, string.Join('\n', part.Select(l => l.Text)), input.OrgId,
                        input.ProjectKeys, input.RepoPath, node),
                    part);
                // a part's line k is the file's line of its k-th entry
                var mine = refs.Edges.Select(e =>
                    e with { Line = e.Line is { } k && k >= 1 && k <= part.Count ? part[k - 1].Line : start }).ToList();
                nodes.Add(new NodeDraft(node, label));
                nodes.AddRange(refs.Nodes);
                edges.AddRange(mine);
                attrs.Add(new NodeAttrDraft(node, JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["source"] = path, ["title"] = title, ["heading"] = heading, ["date"] = date, ["line"] = start,
                    ["text"] = text,
                    ["stamp"] = Stamp(label, heading, date, start, text, mine)
                }), start));
            }
        }

        return new ParseResult(nodes, edges, attrs);
    }

    [GeneratedRegex(@"^(?<level>#{1,3})\s+(?<text>\S.*?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s{0,3}(?<mark>`{3,}|~{3,})")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^\s{0,3}(?:[-*+]\s|\d{1,3}[.)]\s|\|)")]
    private static partial Regex ItemStart();

    [GeneratedRegex(@"(?<![\w-])F-(?<n>[1-9][0-9]{0,17})\b")]
    private static partial Regex FactId();

    [GeneratedRegex(@"(?<!\d)(?<date>20\d\d-[01]\d-[0-3]\d)(?!\d)")]
    private static partial Regex DateInPath();

    /// <summary>A glob as a regex over path keys: **/ any folders, ** anything, * and ? within one segment.</summary>
    private static Regex GlobRegex(string glob)
    {
        var g = glob.Trim().Replace('\\', '/');
        var sb = new StringBuilder("^");
        for (var i = 0; i < g.Length; i++)
            if (g[i] == '*' && i + 1 < g.Length && g[i + 1] == '*')
            {
                var slash = i + 2 < g.Length && g[i + 2] == '/';
                sb.Append(slash ? "(?:.*/)?" : ".*");
                i += slash ? 2 : 1;
            }
            else if (g[i] == '*')
            {
                sb.Append("[^/]*");
            }
            else if (g[i] == '?')
            {
                sb.Append("[^/]");
            }
            else
            {
                sb.Append(Regex.Escape(g[i].ToString()));
            }

        var options = RegexOptions.CultureInvariant | (PathKeys.Comparison == StringComparison.OrdinalIgnoreCase
            ? RegexOptions.IgnoreCase
            : RegexOptions.None);
        return new Regex(sb.Append('$').ToString(), options, Regex.InfiniteMatchTimeout);
    }

    /// <summary>A hash of everything a section writes, so a push sends it only when it changed.</summary>
    private static string Stamp(string label, string? heading, string? date, int line, string text,
        IReadOnlyList<EdgeDraft> edges)
    {
        var all = new StringBuilder().Append(label).Append('\n').Append(heading).Append('\n').Append(date).Append('\n')
            .Append(line.ToString(CultureInfo.InvariantCulture)).Append('\n').Append(text);
        foreach (var e in edges.Select(e => $"{e.Kind} {e.To.Kind} {e.To.Key} {e.Line}").Order(StringComparer.Ordinal))
            all.Append('\n').Append(e);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())), 0, 16);
    }

    /// <summary>
    /// A commit counts only where the text ties its hash to the repository: a ledger names commits of many
    /// repositories.
    /// </summary>
    private static ParseResult Refs(ParseInput part, List<(int Line, string Text)> lines)
    {
        var source = part.Source ?? throw new ArgumentException("a part is parsed with its node", nameof(part));
        var commits = Commits.Parse(part);
        var tied = commits.Edges.Where(e =>
            e.Line is { } k && k >= 1 && k <= lines.Count && TiedToRepo(lines[k - 1].Text, e.To.Key)).ToList();
        commits = new ParseResult([.. commits.Nodes.Where(n => tied.Any(e => e.To == n.Ref))], tied);
        var found = new[] { Tasks.Parse(part), Paths.Parse(part), commits };
        var facts = TextRefScan.Collect(source, EdgeKinds.References,
            from l in TextRefScan.Lines(part.Text)
            from Match m in FactId().Matches(l.Text)
            let id = $"F-{m.Groups["n"].Value}"
            select (new NodeDraft(new NodeRef(NodeKinds.Fact, id), id), l.Line));
        var seen = new HashSet<NodeRef>();
        var edges = found.SelectMany(r => r.Edges).Concat(facts.Edges).Where(e => seen.Add(e.To))
            .Select(e => new EdgeDraft(source, EdgeKinds.References, e.To, Line: e.Line)).ToList();
        return new ParseResult([.. found.SelectMany(r => r.Nodes).Concat(facts.Nodes).DistinctBy(x => x.Ref)], edges);
    }

    // the hash must follow the repository's name or path, as CommitParser reads it
    private static bool TiedToRepo(string line, string commitKey)
    {
        var at = commitKey.LastIndexOf('@', StringComparison.Ordinal);
        if (at <= 0)
            return false;
        var (repo, hash) = (commitKey[..at], commitKey[(at + 1)..]);
        var name = Regex.Escape(repo[(repo.LastIndexOf('/', StringComparison.Ordinal) + 1)..]);
        var path = string.Join(@"[\\/]+", repo.Split('/').Select(Regex.Escape));
        return Regex.IsMatch(line,
            @"(?<![\w./\\:-])(?:" + path + "|" + name + @")(?:@|\s*:\s*|\s+)`?" + Regex.Escape(hash) +
            "(?![0-9A-Za-z_])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    /// <summary>The sections in order; title is the first level-1 heading.</summary>
    private static List<Section> Sections(string[] lines, out string? title)
    {
        title = null;
        var sections = new List<Section> { new("", 1, []) };
        string? fence = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var mark = Fence().Match(line);
            if (fence is not null)
            {
                if (mark.Success && mark.Groups["mark"].Value[0] == fence[0] &&
                    mark.Groups["mark"].Value.Length >= fence.Length
                    && line.Trim().All(c => c == fence[0]))
                    fence = null;
            }
            else if (mark.Success)
            {
                fence = mark.Groups["mark"].Value;
            }
            else if (Heading().Match(line) is { Success: true } h)
            {
                var level = h.Groups["level"].Length;
                var text = h.Groups["text"].Value;
                if (level == 1)
                    title ??= text;
                sections.Add(new Section(text, level, []));
                continue;
            }

            sections[^1].Lines.Add((i + 1, line));
        }

        return sections;
    }

    /// <summary>Parts of at most MaxChunkChars made of whole list items or paragraphs where they fit.</summary>
    private static List<List<(int Line, string Text)>> Parts(List<(int Line, string Text)> lines)
    {
        var units = new List<List<(int Line, string Text)>>();
        foreach (var l in lines)
        {
            if (l.Text.Trim().Length == 0)
            {
                if (units.Count > 0 && units[^1].Count > 0)
                    units.Add([]);
                continue;
            }

            if (units.Count == 0 || (ItemStart().IsMatch(l.Text) && units[^1].Count > 0))
                units.Add([]);
            units[^1].Add(l);
        }

        var parts = new List<List<(int Line, string Text)>>();
        var current = new List<(int Line, string Text)>();
        var size = 0;
        foreach (var piece in units.Where(u => u.Count > 0).SelectMany(Pieces))
        {
            var length = piece.Sum(l => l.Text.Length + 1);
            if (current.Count > 0 && size + length > MaxChunkChars)
            {
                parts.Add(current);
                (current, size) = ([], 0);
            }

            current.AddRange(piece);
            size += length;
        }

        if (current.Count > 0)
            parts.Add(current);
        return parts;
    }

    private static IEnumerable<List<(int Line, string Text)>> Pieces(List<(int Line, string Text)> unit)
    {
        if (unit.Sum(l => l.Text.Length + 1) <= MaxChunkChars)
        {
            yield return unit;
            yield break;
        }

        foreach (var (line, text) in unit)
            for (var at = 0; at < Math.Max(1, text.Length); at += MaxChunkChars - 1)
                yield return [(line, text.Substring(at, Math.Min(MaxChunkChars - 1, text.Length - at)))];
    }

    private sealed record Section(string Heading, int Level, List<(int Line, string Text)> Lines);
}