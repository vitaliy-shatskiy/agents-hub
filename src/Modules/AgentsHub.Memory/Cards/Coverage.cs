namespace AgentsHub.Memory.Cards;

/// <summary>
/// Line coverage of a cut (D91), computed independently of the cutter: walking the segments in order, a body line is covered only when
/// the segment at that place writes exactly it. A dropped, duplicated or misplaced line shows as lost.
/// </summary>
public static class Coverage
{
    /// <remarks>Ordinals must be unique: call it on a cut, not on split pieces before they are renumbered.</remarks>
    public static CoverageReport Of(CardDocument document, IReadOnlyList<CutFact> facts,
        IReadOnlyList<CardSegment> segments)
    {
        var lines = document.Lines;
        var uses = Enumerable.Repeat(LineUse.Lost, lines.Count).ToArray();
        var extraLost = new SortedSet<int>();
        var cursor = 0;
        if (document.Frontmatter is { } fm)
        {
            var raw = fm.Raw.Split('\n');
            for (var i = fm.FirstLine - 1; i < fm.LastLine && i < lines.Count; i++)
                if (i - (fm.FirstLine - 1) < raw.Length && raw[i - (fm.FirstLine - 1)] == lines[i] &&
                    raw.Length == fm.LastLine - fm.FirstLine + 1)
                    uses[i] = LineUse.Frontmatter;
            cursor = fm.LastLine;
        }

        var byOrdinal = facts.ToDictionary(f => f.Ordinal);
        var covered = facts.ToDictionary(f => f.Ordinal, _ => new List<int>());
        var parts = new HashSet<(int Fact, SegmentKind Kind)>();
        var bad = new HashSet<int>(); // facts written twice or by a segment of a field they lack
        foreach (var s in segments)
        {
            IReadOnlyList<string> written;
            var use = LineUse.Fact;
            CutFact? fact = null;
            if (s.Kind == SegmentKind.Literal)
            {
                (written, use) = ([s.Literal ?? ""], LineUse.Literal);
            }
            else if (s.Fact is { } o && byOrdinal.TryGetValue(o, out fact))
            {
                written = Written(fact, s.Kind);
                if (!parts.Add((o, s.Kind)) || written.Count == 0)
                    bad.Add(o);
            }
            else
            {
                written = [];
            }

            foreach (var line in written)
            {
                if (cursor < lines.Count && lines[cursor] == line)
                {
                    uses[cursor] = use;
                    if (fact is not null)
                        covered[fact.Ordinal].Add(cursor + 1);
                }
                else if (cursor >= lines.Count)
                {
                    extraLost.Add(lines.Count + 1);
                }

                cursor++;
            }
        }

        foreach (var f in facts)
            // a fact no segment writes, a fact written twice or through a missing field, or one whose source lines are not the
            // lines it covered: its lines are not trusted
            if (!parts.Contains((f.Ordinal, SegmentKind.FactText)) || bad.Contains(f.Ordinal) ||
                !f.SourceLines.SequenceEqual(covered[f.Ordinal]))
                foreach (var n in f.SourceLines.Concat(covered[f.Ordinal]))
                    if (n >= 1 && n <= lines.Count)
                        uses[n - 1] = LineUse.Lost;
        var lost = uses.Select((u, i) => (u, i)).Where(x => x.u == LineUse.Lost).Select(x => x.i + 1).Concat(extraLost)
            .ToList();
        return new CoverageReport(uses, lost);
    }

    public static IReadOnlyList<string> Written(CutFact f, SegmentKind part)
    {
        ArgumentNullException.ThrowIfNull(f);
        return Written(f.Layout, f.Text, f.Why, f.HowToApply, part);
    }

    public static IReadOnlyList<string> Written(FactLayout layout, string text, string? why, string? how,
        SegmentKind part)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return part switch
        {
            SegmentKind.FactText => Lay(layout.Lead, layout.Continuation, text),
            SegmentKind.FactWhy when why is not null => Lay(layout.WhyLead ?? "", "", why),
            SegmentKind.FactHow when how is not null => Lay(layout.HowLead ?? "", "", how),
            _ => []
        };
    }

    private static IReadOnlyList<string> Lay(string lead, string continuation, string text)
    {
        var parts = text.Split('\n');
        return parts.Select((p, i) => (i == 0 ? lead : continuation) + p).ToList();
    }
}