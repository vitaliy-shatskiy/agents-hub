namespace AgentsHub.Memory.Cards;

public sealed record IndexEntry(string Title, string File);

/// <summary>One line of <c>MEMORY.md</c>. A line that does not parse keeps <c>Raw</c>, has no entries and is written back as it was.</summary>
public sealed record IndexLineModel(int Line, string Raw, IReadOnlyList<IndexEntry> Entries, string? Hook);

public sealed record IndexDocument(
    IReadOnlyList<IndexLineModel> Lines,
    LineEnding LineEnding,
    bool HasBom,
    bool EndsWithNewline);

/// <summary>Reads and writes <c>MEMORY.md</c> (D93).</summary>
public interface IMemoryIndexFormat
{
    IndexDocument Parse(CardSource source);

    /// <summary>The file's full text, its BOM included when it had one.</summary>
    string Render(IndexDocument index);
}