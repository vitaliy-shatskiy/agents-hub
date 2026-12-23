using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>Event sources in memory.</summary>
internal sealed class FakeEventLog(CallLog calls) : IEventLog
{
    private readonly Dictionary<string, string> _sources = new(StringComparer.OrdinalIgnoreCase);

    public bool SourceExists(string source)
    {
        calls.Read($"eventlog exists {source}");
        return _sources.ContainsKey(source);
    }

    public void CreateSource(string source, string log)
    {
        calls.Write($"eventlog create {source} {log}");
        if (!_sources.TryAdd(source, log))
            throw new InvalidOperationException($"the source {source} exists");
    }

    public void DeleteSource(string source)
    {
        calls.Write($"eventlog delete {source}");
        if (!_sources.Remove(source))
            throw new InvalidOperationException($"the source {source} does not exist");
    }

    /// <summary>Arranges without a recorded call.</summary>
    public void Add(string source, string log)
    {
        _sources[source] = log;
    }
}
