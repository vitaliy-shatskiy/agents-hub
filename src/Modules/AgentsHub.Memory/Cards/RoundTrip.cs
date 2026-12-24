namespace AgentsHub.Memory.Cards;

/// <summary>Writes a card back from its frontmatter, facts and segment plan (D93). No IO.</summary>
public interface ICardRenderer
{
    /// <summary>
    ///     The file's full text: the BOM when the card had one, frontmatter, body, the card's line ending, a final newline
    ///     when
    ///     the source had one.
    /// </summary>
    string Render(RenderCard card);
}

/// <summary>
///     Everything <see cref="ICardRenderer" /> needs; facts are given by their ordinal in <see cref="CardSegment.Fact" />,
///     which is
///     their index in <see cref="Facts" />.
/// </summary>
/// <param name="HasBom">
///     The file starts with a UTF-8 BOM; the renderer writes it, so a writer that writes the rendering
///     keeps it.
/// </param>
public sealed record RenderCard(
    string? FrontmatterRaw,
    IReadOnlyList<RenderFact> Facts,
    IReadOnlyList<CardSegment> Segments,
    LineEnding LineEnding,
    bool EndsWithNewline,
    bool HasBom = false);

public sealed record RenderFact(string Text, string? Why, string? HowToApply, FactLayout Layout);

/// <summary>Where a rendered file first differs from its source.</summary>
/// <param name="Line">1-based line of the first difference.</param>
public sealed record RoundTripDifference(string Path, int Line, string Expected, string Actual, string Reason);

/// <summary>One file's round trip (D92): equal byte for byte, or the first difference.</summary>
public sealed record RoundTripResult(string Path, bool Equal, RoundTripDifference? Difference);

public interface IRoundTripCheck
{
    RoundTripResult Compare(string path, string source, bool sourceHasBom, string rendered);
}