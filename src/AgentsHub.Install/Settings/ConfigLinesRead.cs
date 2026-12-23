namespace AgentsHub.Install.Settings;

/// <summary>In the file's order.</summary>
public sealed record ConfigLinesRead(IReadOnlyList<string> Lines) : ConfigFileLines;