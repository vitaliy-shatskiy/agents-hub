namespace AgentsHub.Graph;

/// <summary>What a set of files cites: the file count, the first cited nodes and how many there are in all.</summary>
public sealed record CitationPage(int Files, IReadOnlyList<CitedNode> Cited, int Total);
