namespace AgentsHub.Install.Machine;

/// <summary>Named pipes, probed with an Identification-level client so the server cannot act as the caller.</summary>
public interface IPipes
{
    bool Exists(string name);

    /// <summary>Null when no connection is made within <paramref name="connectTimeout" />.</summary>
    Task<PipeServerFacts?> ProbeAsync(string name, TimeSpan connectTimeout, CancellationToken ct);
}
