using System.Globalization;

namespace AgentsHub.Memory.Cards;

/// <summary>Writes a card back from its frontmatter, facts and segment plan (D93). A mixed-ending card is written with <c>\n</c>.</summary>
public sealed class CardRenderer : ICardRenderer
{
    /// <exception cref="ArgumentException">A segment names a fact the card does not have.</exception>
    public string Render(RenderCard card)
    {
        return RenderWithSpans(card).Text;
    }

    /// <summary><see cref="Render"/>, also reporting the 1-based lines each fact is written on.</summary>
    /// <exception cref="ArgumentException">A segment names a fact the card does not have.</exception>
    public static RenderedCard RenderWithSpans(RenderCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var lines = new List<string>();
        if (card.FrontmatterRaw is { } fm)
            lines.AddRange(fm.Split('\n'));
        var spans = new SortedDictionary<int, (int First, int Last)>();
        foreach (var s in card.Segments)
        {
            if (s.Kind == SegmentKind.Literal)
            {
                lines.Add(s.Literal ?? "");
                continue;
            }

            if (s.Fact is not { } o || o < 0 || o >= card.Facts.Count)
                throw new ArgumentException(
                    $"a {s.Kind} segment names fact {s.Fact?.ToString(CultureInfo.InvariantCulture) ?? "none"}; the card has {card.Facts.Count}",
                    nameof(card));
            var f = card.Facts[o];
            var written = Coverage.Written(f.Layout, f.Text, f.Why, f.HowToApply, s.Kind);
            if (written.Count > 0)
            {
                var (first, last) = (lines.Count + 1, lines.Count + written.Count);
                spans[o] = spans.TryGetValue(o, out var had)
                    ? (Math.Min(had.First, first), Math.Max(had.Last, last))
                    : (first, last);
            }

            lines.AddRange(written);
        }

        var eol = card.LineEnding == LineEnding.CrLf ? "\r\n" : "\n";
        var body = string.Join(eol, lines);
        var text = (card.HasBom ? RoundTripCheck.Bom : "") +
                   (card.EndsWithNewline && lines.Count > 0 ? body + eol : body);
        return new RenderedCard(text, [.. spans.Select(x => new RenderSpan(x.Key, x.Value.First, x.Value.Last))]);
    }

    /// <summary>The render input of a fresh cut: its facts by ordinal and its segments.</summary>
    /// <exception cref="ArgumentException">The cut's ordinals are not 0..n-1.</exception>
    public static RenderCard From(CutCard cut)
    {
        ArgumentNullException.ThrowIfNull(cut);
        var facts = cut.Facts.OrderBy(f => f.Ordinal).ToList();
        if (facts.Where((f, i) => f.Ordinal != i).Any())
            throw new ArgumentException("the cut's fact ordinals are not 0..n-1", nameof(cut));
        return new RenderCard(cut.Document.Frontmatter?.Raw,
            facts.Select(f => new RenderFact(f.Text, f.Why, f.HowToApply, f.Layout)).ToList(),
            cut.Segments, cut.Document.LineEnding, cut.Document.EndsWithNewline, cut.Document.HasBom);
    }
}

/// <summary>A rendered card and where each of its facts stands in it.</summary>
/// <param name="Spans">One per fact that writes a line, by its index in <see cref="RenderCard.Facts" />.</param>
public sealed record RenderedCard(string Text, IReadOnlyList<RenderSpan> Spans);

/// <summary>
///     The lines one fact's parts are written on: <paramref name="Fact" /> is its index in
///     <see cref="RenderCard.Facts" />.
/// </summary>
/// <param name="FirstLine">1-based, frontmatter lines counted.</param>
/// <param name="LastLine">1-based, inclusive.</param>
public sealed record RenderSpan(int Fact, int FirstLine, int LastLine);