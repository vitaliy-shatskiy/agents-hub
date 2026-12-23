namespace AgentsHub.Memory.Cards;

/// <summary>
///     The line ending a card file uses throughout; <see cref="Mixed" /> cannot be reproduced and is reported by the
///     round trip.
/// </summary>
public enum LineEnding
{
    Lf,
    CrLf,
    Mixed
}

/// <summary>What a body block is. Paragraphs, list items, tables and fenced code become facts (D91); the rest is layout.</summary>
public enum BlockKind
{
    Paragraph,
    ListItem,

    /// <summary>A markdown table, header and separator rows included; one fact, never split.</summary>
    Table,

    /// <summary>A fenced code block, fences included; one fact, never split; its lines are never parsed as markdown.</summary>
    Code,

    Why,

    HowToApply,

    Heading,
    Blank,

    Rule
}

/// <summary>A card file as read.</summary>
/// <param name="Path">The path it was read through, for messages; identity is the real path.</param>
public sealed record CardSource(string Path, string Text, bool HasBom);

/// <summary>A parsed card: the frontmatter and the body blocks with their 1-based inclusive source lines.</summary>
/// <param name="Lines">Every line without its ending.</param>
public sealed record CardDocument(
    Frontmatter? Frontmatter,
    IReadOnlyList<CardBlock> Blocks,
    IReadOnlyList<string> Lines,
    LineEnding LineEnding,
    bool HasBom,
    bool EndsWithNewline);

/// <summary>The YAML frontmatter. Unknown keys stay in <c>Raw</c> and are listed in <c>OtherKeys</c>.</summary>
/// <param name="Raw">The lines from the opening <c>---</c> to the closing one, joined with <c>\n</c>.</param>
public sealed record Frontmatter(
    string Raw,
    string? Name,
    string? Description,
    string? Type,
    IReadOnlyList<string> OtherKeys,
    int FirstLine,
    int LastLine);

/// <summary>One body block and its exact source text.</summary>
/// <param name="Text">The block's lines exactly as read, joined with <c>\n</c>.</param>
/// <param name="Depth">List nesting depth from 0; 0 for every other kind.</param>
public sealed record CardBlock(BlockKind Kind, int FirstLine, int LastLine, string Text, int Depth = 0);

/// <summary>Parses a card file into blocks (D91). No IO.</summary>
public interface ICardParser
{
    /// <summary>Never throws on content: a card that is not valid markdown still yields blocks that cover every line.</summary>
    CardDocument Parse(CardSource source);
}