using System.Collections.Concurrent;

namespace AgentsHub.Core.Graphql;

/// <summary>The steps of the switches running now, by directory key: the step a late subscriber is sent first.</summary>
public sealed class SwitchProgress
{
    private readonly ConcurrentDictionary<string, SwitchStep> _current = new(StringComparer.Ordinal);
    private int _reads;

    /// <summary>The reads of <see cref="Current" />: a subscription makes one once its topic is open.</summary>
    internal int Reads => Volatile.Read(ref _reads);

    public static string Topic(string key)
    {
        return $"dir-switch:{key}";
    }

    public SwitchStep? Current(string key)
    {
        Interlocked.Increment(ref _reads);
        return _current.GetValueOrDefault(key);
    }

    public void Set(string key, SwitchStep step)
    {
        _current[key] = step;
    }

    public void End(string key)
    {
        _current.TryRemove(key, out _);
    }
}
