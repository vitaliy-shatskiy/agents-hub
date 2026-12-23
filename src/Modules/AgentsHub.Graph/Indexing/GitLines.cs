namespace AgentsHub.Graph.Indexing;

/// <summary>What a line-capped git run read; Code is 0 when git was stopped at the cap.</summary>
public sealed record GitLines(int Code, IReadOnlyList<string> Lines, bool Stopped, string Error);
