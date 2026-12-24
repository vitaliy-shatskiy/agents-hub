namespace AgentsHub.Memory.Cards;

/// <summary>Checks a split proposal for a long fact (D91): pieces of 1-3 lines that together are exactly the original text, else the fact stays whole.</summary>
public static class SplitCheck
{
    /// <summary>
    /// The pieces of <paramref name="fact"/> cut before each 1-based line in <paramref name="lineStarts"/>, or null when refused (tables,
    /// code and why/how facts are never split). The why and how stay with the last piece; the caller renumbers the ordinals.
    /// </summary>
    public static IReadOnlyList<CutFact>? Apply(CutFact fact, IReadOnlyList<int> lineStarts)
    {
        if (fact.Layout.Kind is not (BlockKind.Paragraph or BlockKind.ListItem))
            return null;
        if (lineStarts.Count == 0)
            return [fact];
        var lines = fact.Text.Split('\n');
        var bounds = new List<int> { 0 };
        bounds.AddRange(lineStarts.Select(s => s - 1));
        bounds.Add(lines.Length);
        var pieces = new List<string[]>();
        for (var k = 0; k + 1 < bounds.Count; k++)
        {
            var (from, to) = (bounds[k], bounds[k + 1]);
            pieces.Add(from >= 0 && to <= lines.Length && from < to ? lines[from..to] : []);
        }

        var texts = pieces.Select(p => string.Join('\n', p)).ToList();
        if (pieces.Any(p => p.Length is < 1 or > 3) || !Accepts(fact.Text, texts))
            return null;
        var result = new List<CutFact>();
        var used = 0;
        for (var k = 0; k < pieces.Count; k++)
        {
            var last = k == pieces.Count - 1;
            var source = last
                ? fact.SourceLines.Skip(used).ToList()
                : fact.SourceLines.Skip(used).Take(pieces[k].Length).ToList();
            used += pieces[k].Length;
            var layout = fact.Layout with
            {
                Lead = k == 0 ? fact.Layout.Lead : fact.Layout.Continuation,
                WhyLead = last ? fact.Layout.WhyLead : null,
                HowLead = last ? fact.Layout.HowLead : null
            };
            result.Add(new CutFact(fact.Ordinal + k, texts[k], last ? fact.Why : null, last ? fact.HowToApply : null,
                layout, source,
                false));
        }

        return result;
    }

    /// <summary>
    ///     True when <paramref name="pieces" /> joined with <c>\n</c> are exactly <paramref name="text" />, byte for byte: no
    ///     trimming, no case or whitespace folding.
    /// </summary>
    public static bool Accepts(string text, IReadOnlyList<string> pieces)
    {
        return pieces.Count > 0 && string.Equals(string.Join('\n', pieces), text, StringComparison.Ordinal);
    }
}