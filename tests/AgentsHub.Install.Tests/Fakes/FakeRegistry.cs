using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>Value names keep the order they were first written.</summary>
internal sealed class FakeRegistry(CallLog log) : IRegistry
{
    private readonly Dictionary<string, List<(string Name, object Value)>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public bool KeyExists(string key)
    {
        log.Read($"registry key {key}");
        return _keys.ContainsKey(key);
    }

    public IReadOnlyList<string> ValueNames(string key)
    {
        log.Read($"registry names {key}");
        return _keys.TryGetValue(key, out var values) ? [.. values.Select(v => v.Name)] : [];
    }

    public string? ReadString(string key, string name)
    {
        log.Read($"registry read {key} {name}");
        return Value(key, name) as string;
    }

    public int? ReadDword(string key, string name)
    {
        log.Read($"registry read {key} {name}");
        return Value(key, name) as int?;
    }

    public IReadOnlyList<string>? ReadMultiString(string key, string name)
    {
        log.Read($"registry read {key} {name}");
        return Value(key, name) is string[] lines ? [.. lines] : null;
    }

    public void WriteDword(string key, string name, int value)
    {
        log.Write(string.Create(CultureInfo.InvariantCulture, $"registry write {key} {name} {value}"));
        Put(key, name, value);
    }

    public void WriteMultiString(string key, string name, IReadOnlyList<string> lines)
    {
        log.Write(string.Create(CultureInfo.InvariantCulture, $"registry write {key} {name} ({lines.Count} lines)"));
        Put(key, name, lines.ToArray());
    }

    public void DeleteValue(string key, string name)
    {
        log.Write($"registry delete {key} {name}");
        if (_keys.TryGetValue(key, out var values))
            values.RemoveAll(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Arranges without a recorded call.</summary>
    public void AddKey(string key)
    {
        _keys.TryAdd(key, []);
    }

    /// <summary>A string, an int DWORD or a string[] multi-string; no recorded call.</summary>
    public void Set(string key, string name, object value)
    {
        Put(key, name, value);
    }

    private object? Value(string key, string name)
    {
        return _keys.TryGetValue(key, out var values)
            ? values.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)).Value
            : null;
    }

    private void Put(string key, string name, object value)
    {
        if (!_keys.TryGetValue(key, out var values))
            _keys[key] = values = [];
        var at = values.FindIndex(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
            values.Add((name, value));
        else
            values[at] = (name, value);
    }
}
