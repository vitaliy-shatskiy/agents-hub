namespace AgentsHub.Graph.Tests;

/// <summary>The git on PATH, or null. Only fully qualified PATH folders count, never the current folder.</summary>
internal static class GitOnPath
{
    public static readonly string? Value = (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(d => Path.Combine(d.Trim('"'), OperatingSystem.IsWindows() ? "git.exe" : "git"))
        .FirstOrDefault(p => Path.IsPathFullyQualified(p) && File.Exists(p));
}
