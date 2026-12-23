using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>Served pipes in memory; one served without facts exists but answers no probe.</summary>
internal sealed class FakePipes(CallLog log) : IPipes
{
    private readonly Dictionary<string, PipeServerFacts?> _pipes = new(StringComparer.OrdinalIgnoreCase);

    public bool Exists(string name)
    {
        log.Read($"pipe exists {name}");
        return _pipes.ContainsKey(name);
    }

    public Task<PipeServerFacts?> ProbeAsync(string name, TimeSpan connectTimeout, CancellationToken ct)
    {
        log.Read($"pipe probe {name}");
        return Task.FromResult(_pipes.GetValueOrDefault(name));
    }

    /// <summary>Null facts = no connection within the timeout.</summary>
    public void Serve(string name, PipeServerFacts? server)
    {
        _pipes[name] = server;
    }

    public void Close(string name)
    {
        _pipes.Remove(name);
    }
}
