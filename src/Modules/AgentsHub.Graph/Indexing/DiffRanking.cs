namespace AgentsHub.Graph.Indexing;

/// <summary>
/// Ranks a unified diff's hunks by a fact's terms (D145); the line cap applies after ranking, so a matching hunk at
/// the end of a long diff is not cut by unrelated ones above it.
/// </summary>
public static class DiffRanking
{
    /// <summary>
    /// Ranks unifiedDiff by terms and keeps at most maxLines hunk lines, context included. A term on a changed line
    /// weighs twice one on context; hunks with no term follow, collapsed, in git's order.
    /// </summary>
    public static (IReadOnlyList<DiffHunk> Hunks, int Lines, int HunksTotal, bool Cut) Rank(string unifiedDiff,
        IReadOnlyList<string> terms, int maxLines)
    {
        ArgumentNullException.ThrowIfNull(unifiedDiff);
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLines);
        var parsed = Split(unifiedDiff);
        var scored = parsed.Select((h, i) => Score(h.Header, h.Lines, terms, i)).ToList();
        var ranked = terms.Count == 0
            ? scored.Select(s => s with { Collapsed = false }).ToList()
            : scored.Where(s => s.Score > 0).OrderByDescending(s => s.Score).ThenBy(s => s.Hunk.Position)
                .Concat(scored.Where(s => s.Score == 0).OrderBy(s => s.Hunk.Position)).ToList();
        var changed = parsed.Sum(h => h.Lines.Count(l => l.Length > 0 && l[0] is '+' or '-'));
        var sent = new List<DiffHunk>();
        var used = 0;
        var cut = false;
        foreach (var (hunk, lines, _, collapsed) in ranked)
        {
            var room = maxLines - used;
            if (room <= 0)
            {
                cut = true;
                break;
            }

            var kept = lines.Count <= room ? lines : lines.Take(room).ToList();
            cut |= kept.Count < lines.Count;
            used += kept.Count;
            sent.Add(hunk with { Text = string.Join('\n', kept), Lines = kept.Count, Collapsed = collapsed });
        }

        return (sent, changed, parsed.Count, cut);
    }

    private static List<(string Header, List<string> Lines)> Split(string diff)
    {
        var hunks = new List<(string Header, List<string> Lines)>();
        List<string>? current = null;
        foreach (var raw in diff.Split('\n'))
        {
            var line = raw.EndsWith('\r', StringComparison.Ordinal) ? raw[..^1] : raw;
            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                current = [];
                hunks.Add((line, current));
            }
            else if (current is not null && (line.Length == 0 || line[0] is ' ' or '+' or '-' or '\\'))
            {
                current.Add(line);
            }
            else
            {
                current = null; // a file header, never a hunk line
            }
        }

        // the empty piece after a final newline is no line of the hunk
        if (hunks.Count > 0 && hunks[^1].Lines is { Count: > 0 } last && last[^1].Length == 0 && diff.EndsWith('\n', StringComparison.Ordinal))
            last.RemoveAt(last.Count - 1);
        return hunks;
    }

    private static Scored Score(string header, List<string> lines, IReadOnlyList<string> terms, int position)
    {
        var matched = new List<string>();
        var score = 0;
        foreach (var term in terms)
        {
            if (string.IsNullOrEmpty(term))
                continue;
            var comparison = FactTerms.IsName(term) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (lines.Any(l => l.Length > 0 && l[0] is '+' or '-' && Holds(l.AsSpan(1), term, comparison)))
                score += 2;
            else if (Holds(header, term, comparison) || lines.Any(l =>
                         (l.Length == 0 || l[0] is ' ' or '\\') &&
                         Holds(l.Length == 0 ? ReadOnlySpan<char>.Empty : l.AsSpan(1), term, comparison)))
                score += 1;
            else
                continue;
            matched.Add(term);
        }

        var hunk = new DiffHunk(header, "", lines.Count, matched, score == 0, position);
        return new Scored(hunk, lines, score, score == 0);
    }

    private static bool Holds(ReadOnlySpan<char> line, string term, StringComparison comparison)
    {
        var from = 0;
        while (from <= line.Length - term.Length)
        {
            var at = line[from..].IndexOf(term, comparison);
            if (at < 0)
                return false;
            at += from;
            var end = at + term.Length;
            var startOk = !IsWord(term[0]) || at == 0 || !IsWord(line[at - 1]);
            var endOk = !IsWord(term[^1]) || end == line.Length || !IsWord(line[end]);
            if (startOk && endOk)
                return true;
            from = at + 1;
        }

        return false;
    }

    private static bool IsWord(char c)
    {
        return char.IsLetterOrDigit(c) || c == '_';
    }

    private sealed record Scored(DiffHunk Hunk, IReadOnlyList<string> Lines, int Score, bool Collapsed);
}

/// <summary>One hunk; Position is its 0-based place in git's output, Lines the lines sent in Text.</summary>
public sealed record DiffHunk(
    string Header,
    string Text,
    int Lines,
    IReadOnlyList<string> Matched,
    bool Collapsed,
    int Position);