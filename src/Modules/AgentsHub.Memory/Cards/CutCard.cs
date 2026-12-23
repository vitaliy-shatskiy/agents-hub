namespace AgentsHub.Memory.Cards;

/// <summary>How a fact's lines looked in its card, enough to write them back byte for byte (D93).</summary>
/// <param name="Lead">Everything before the text on the first line.</param>
/// <param name="Continuation">The common indentation of later lines; empty when none, and they are kept raw in the text.</param>
/// <param name="WhyLead">The <c>**Why:**</c> line's text before the reason.</param>
/// <param name="HowLead">The <c>**How to apply:**</c> line's text before the instruction.</param>
public sealed record FactLayout(
    BlockKind Kind,
    string Lead,
    string Continuation,
    string? WhyLead = null,
    string? HowLead = null);

/// <summary>A fact cut from a card (D91).</summary>
/// <param name="Ordinal">Position among the card's facts, from 0.</param>
/// <param name="SourceLines">1-based, why and how lines included.</param>
/// <param name="IsLong">More than 3 text lines: a candidate for <c>IFactSplitter</c>.</param>
public sealed record CutFact(
    int Ordinal,
    string Text,
    string? Why,
    string? HowToApply,
    FactLayout Layout,
    IReadOnlyList<int> SourceLines,
    bool IsLong);

public enum SegmentKind
{
    /// <summary>Lines that are not a fact (heading, blank, rule), written back as they were.</summary>
    Literal,

    FactText,
    FactWhy,
    FactHow
}

/// <summary>One step of writing a card back: a literal line (no ending) or one part of the fact with ordinal <c>Fact</c>.</summary>
public sealed record CardSegment(SegmentKind Kind, int? Fact, string? Literal);

public enum LineUse
{
    Frontmatter,
    Fact,
    Literal,

    /// <summary>A line that landed nowhere: the cut is wrong and the import refuses the card.</summary>
    Lost
}

/// <summary>Line coverage of a cut (D91: code checks that every source line landed in a fact).</summary>
/// <param name="Uses">One entry per source line, in order.</param>
/// <param name="LostLines">1-based numbers of <see cref="LineUse.Lost" /> lines; empty for a good cut.</param>
public sealed record CoverageReport(IReadOnlyList<LineUse> Uses, IReadOnlyList<int> LostLines)
{
    public bool IsComplete => LostLines.Count == 0;
}

/// <summary>A card cut into facts plus the plan to write it back.</summary>
public sealed record CutCard(
    CardDocument Document,
    IReadOnlyList<CutFact> Facts,
    IReadOnlyList<CardSegment> Segments,
    CoverageReport Coverage);

/// <summary>Cuts a parsed card into facts (D91). Deterministic.</summary>
public interface IFactCutter
{
    CutCard Cut(CardDocument document);
}

/// <summary>Proposes where a long fact splits (D91). The caller checks that the pieces are exactly the original text. No implementation ships yet.</summary>
public interface IFactSplitter
{
    /// <summary>Line indexes (from 1, within <paramref name="text" />'s lines) where a new fact starts; empty = keep whole.</summary>
    Task<IReadOnlyList<int>> SplitPointsAsync(string text, CancellationToken ct);
}