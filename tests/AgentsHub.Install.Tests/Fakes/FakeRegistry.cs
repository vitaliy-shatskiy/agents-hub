using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>Value names keep the order they were first written.</summary>
internal sealed class FakeRegistry(CallLog log) : IRegistry
{
    private readonly Dictionary<string, List<(string Name, object Value)>> _keys = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> MachineVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ProgramData"] = @"C:\ProgramData", ["SystemRoot"] = @"C:\Windows",
    };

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
        return Text(key, name) is { Kind: RegistryTextKind.Plain or RegistryTextKind.Expandable } text ? text.Text : null;
    }

    public RegistryText ReadText(string key, string name)
    {
        log.Read($"registry read {key} {name}");
        return Text(key, name);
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

    public void WriteText(string key, string name, string text, RegistryTextKind kind)
    {
        log.Write($"registry write {key} {name} {kind} {text}");
        Put(key, name, new RegistryText(kind, text));
    }

    public string ExpandMachineVariables(string text)
    {
        return MachineVariables.Aggregate(text, (t, v) => t.Replace($"%{v.Key}%", v.Value, StringComparison.OrdinalIgnoreCase));
    }

    public void AnnounceEnvironment()
    {
        log.Write("registry announce-environment");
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

    /// <summary>A string (REG_SZ), a <see cref="RegistryText" />, an int DWORD or a string[] multi-string; no recorded call.</summary>
    public void Set(string key, string name, object value)
    {
        Put(key, name, value);
    }

    private RegistryText Text(string key, string name)
    {
        return Value(key, name) switch
        {
            null => new RegistryText(RegistryTextKind.Missing, ""),
            string text => new RegistryText(RegistryTextKind.Plain, text),
            RegistryText text => text,
            _ => new RegistryText(RegistryTextKind.Other, ""),
        };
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
