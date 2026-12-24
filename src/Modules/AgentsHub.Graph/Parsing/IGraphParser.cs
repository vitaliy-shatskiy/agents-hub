namespace AgentsHub.Graph.Parsing;

/// <summary>One file or fact text for a parser.</summary>
/// <param name="Source">The node the edges start from; null = the file node of Path.</param>
public sealed record ParseInput(
    string Path,
    string Text,
    long OrgId,
    IReadOnlySet<string>? ProjectKeys = null,
    string? RepoPath = null,
    NodeRef? Source = null);

/// <summary>What a parser found. Attrs null = this parser writes no attributes.</summary>
public sealed record ParseResult(
    IReadOnlyList<NodeDraft> Nodes,
    IReadOnlyList<EdgeDraft> Edges,
    IReadOnlyList<NodeAttrDraft>? Attrs = null)
{
    public static ParseResult Empty { get; } = new([], []);
}

/// <summary>
/// Turns a file into nodes and edges. Pure: no IO beyond its input, no network, deterministic (D36).
/// </summary>
public interface IGraphParser
{
    /// <summary>Lower-kebab; part of the edge origin, so renaming a parser re-creates its edges.</summary>
    string Name { get; }

    bool Accepts(string path);

    ParseResult Parse(ParseInput input);
}

/// <summary>Its result depends on its input alone, so a full run may skip an unchanged file.</summary>
public interface IFileOnlyParser : IGraphParser;

/// <summary>
/// A snapshot parsers read besides their file, so none reads the disk for it. The Indexer refreshes it before
/// runs that touch what it covers.
/// </summary>
public interface IParserSnapshot
{
    string Name { get; }

    bool IsRead { get; }

    /// <summary>A change at this full path can change the snapshot.</summary>
    bool Covers(string path);

    /// <summary>Takes a new snapshot; returns what could not be read.</summary>
    IReadOnlyList<string> Refresh();

    /// <summary>What the snapshot could not answer during the run; returned once.</summary>
    IReadOnlyList<string> TakeRunNotes()
    {
        return [];
    }
}