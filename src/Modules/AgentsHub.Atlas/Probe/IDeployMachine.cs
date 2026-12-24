namespace AgentsHub.Atlas.Probe;

/// <summary>What the probe reads of a machine. Every member only reads; one that cannot answer returns null.</summary>
public interface IDeployMachine
{
    /// <summary>The machine's name: the probe's source path is probe:&lt;name&gt;.</summary>
    string Name { get; }

    string Expand(string path);

    /// <summary>The service's registered values and state; null = not installed or not read.</summary>
    Task<ProbedService?> ServiceAsync(string name, CancellationToken ct);

    /// <summary>The recovery settings as sc.exe qfailure prints them; null = not read.</summary>
    Task<string?> FailureAsync(string name, CancellationToken ct);

    ProbedPath? Path(string path);

    /// <summary>The pipe is served; null = not read.</summary>
    bool? Pipe(string name);

    ProbedAccount? Account(string name);

    /// <summary>The version directories under the publish directory; null = not read.</summary>
    IReadOnlyList<string>? Versions(string directory);
}
