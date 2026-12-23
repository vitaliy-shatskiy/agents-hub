using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.TextRefs;

/// <summary>
///     What the text-reference parsers share: source node, line numbers, path normalisation and prose regions.
/// </summary>
public static partial class TextRefScan
{
    // copies of the card cutter's fence and table rules: Graph cannot reference Memory, and both must see the same
    // prose
    [GeneratedRegex(@"^[ \t]*(`{3,}|~{3,})", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex Fence();

    [GeneratedRegex(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex TableSeparator();

    [GeneratedRegex(@"^#{1,6}(\s|$)", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex Heading();

    /// <summary>Markdown and plain text files; a fact's text is parsed whatever the path.</summary>
    public static bool IsText(string path)
    {
        return path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
    }

    public static NodeRef SourceOf(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Source ?? new NodeRef(NodeKinds.File, NormalizePath(input.Path) ?? input.Path);
    }

    public static IEnumerable<(int Line, string Text)> Lines(string text)
    {
        return text.Split('\n').Select((l, i) => (i + 1, l.TrimEnd('\r')));
    }

    /// <summary>
    ///     Lines where a card link may stand: fenced code and tables are skipped, code spans blanked in place.
    /// </summary>
    public static IEnumerable<(int Line, string Text)> ProseLines(string text)
    {
        var lines = Lines(text).ToList();
        var paragraph = new List<(int Line, string Text)>();
        string? fence = null;
        var table = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Text;
            if (fence is not null)
            {
                if (IsClosingFence(line, fence))
                    fence = null;
                continue;
            }

            if (table && line.TrimStart().StartsWith('|', StringComparison.Ordinal))
                continue;
            table = false;
            var mark = FenceMark(line);
            var tableStart = mark is null && IsTableStart(lines, i);
            if (mark is not null || tableStart || line.Trim().Length == 0 || Heading().IsMatch(line))
                foreach (var l in Blanked(paragraph))
                    yield return l;
            if (mark is not null)
            {
                fence = mark;
            }
            else if (tableStart)
            {
                table = true;
                i++; // the separator row, whatever it starts with
            }
            else if (Heading().IsMatch(line))
            {
                foreach (var l in Blanked([lines[i]]))
                    yield return l;
            }
            else if (line.Trim().Length > 0)
            {
                paragraph.Add(lines[i]);
            }
        }

        foreach (var l in Blanked(paragraph))
            yield return l;
    }

    private static List<(int Line, string Text)> Blanked(List<(int Line, string Text)> paragraph)
    {
        if (paragraph.Count == 0)
            return [];
        var joined = BlankCodeSpans(string.Join('\n', paragraph.Select(l => l.Text)));
        var result = joined.Split('\n').Select((t, k) => (paragraph[k].Line, t)).ToList();
        paragraph.Clear();
        return result;
    }

    /// <summary>
    ///     Blanks code spans as CommonMark pairs backtick runs; linear, where a backreference regex is not.
    /// </summary>
    private static string BlankCodeSpans(string text)
    {
        var runs = new List<(int Start, int Length)>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '`')
                continue;
            var start = i;
            while (i + 1 < text.Length && text[i + 1] == '`')
                i++;
            runs.Add((start, i - start + 1));
        }

        if (runs.Count < 2)
            return text;
        var nextSame = new int[runs.Count];
        var lastOfLength = new Dictionary<int, int>();
        for (var k = runs.Count - 1; k >= 0; k--)
        {
            nextSame[k] = lastOfLength.GetValueOrDefault(runs[k].Length, -1);
            lastOfLength[runs[k].Length] = k;
        }

        var chars = text.ToCharArray();
        for (var k = 0; k < runs.Count; k++)
        {
            var (start, _) = runs[k];
            if ((start > 0 && text[start - 1] == '\\') || nextSame[k] < 0)
                continue;
            var close = runs[nextSame[k]];
            for (var c = start; c < close.Start + close.Length; c++)
                if (chars[c] != '\n')
                    chars[c] = ' ';
            k = nextSame[k];
        }

        return new string(chars);
    }

    private static string? FenceMark(string line)
    {
        var f = Fence().Match(line);
        if (!f.Success)
            return null;
        var mark = f.Groups[1].Value;
        return mark[0] == '`' && line[(f.Index + f.Length)..].Contains('`', StringComparison.Ordinal) ? null : mark;
    }

    private static bool IsTableStart(List<(int Line, string Text)> lines, int i)
    {
        return lines[i].Text.TrimStart().StartsWith('|', StringComparison.Ordinal) && i + 1 < lines.Count &&
               lines[i + 1].Text.Contains('|', StringComparison.Ordinal)
               && TableSeparator().IsMatch(lines[i + 1].Text);
    }

    private static bool IsClosingFence(string line, string mark)
    {
        var t = line.Trim();
        return t.Length >= mark.Length && t.All(c => c == mark[0]);
    }

    /// <summary>The graph's path key (PathKeys.Canonical); null when nothing is left.</summary>
    public static string? NormalizePath(string path)
    {
        return PathKeys.Canonical(path);
    }

    /// <summary>One edge per target, at the line it is first named.</summary>
    public static ParseResult Collect(NodeRef source, string kind, IEnumerable<(NodeDraft Node, int Line)> hits)
    {
        var nodes = new List<NodeDraft>();
        var edges = new List<EdgeDraft>();
        var seen = new HashSet<NodeRef>();
        foreach (var (node, line) in hits)
        {
            if (!seen.Add(node.Ref))
                continue;
            nodes.Add(node);
            edges.Add(new EdgeDraft(source, kind, node.Ref, Line: line));
        }

        return new ParseResult(nodes, edges);
    }
}