namespace AgentsHub.Install.Settings;

/// <summary>The file sets a key the installer owns, or is no JSON object.</summary>
public sealed record ConfigLinesRefused(string Reason) : ConfigFileLines;