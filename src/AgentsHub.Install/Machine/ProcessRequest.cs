namespace AgentsHub.Install.Machine;

/// <summary>A child process to run.</summary>
/// <param name="FileName">A full path: a child is never found by PATH.</param>
/// <param name="Environment">Variables set for the child; a null value removes the variable.</param>
/// <param name="RemovedPrefixes">Every inherited variable that starts with one of these (<c>DOTNET_</c>, <c>COMPlus_</c>) is removed.</param>
/// <param name="Timeout">The tree is killed after it; null waits as long as it takes.</param>
public sealed record ProcessRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory,
    IReadOnlyDictionary<string, string?> Environment,
    IReadOnlyList<string> RemovedPrefixes,
    TimeSpan? Timeout);
