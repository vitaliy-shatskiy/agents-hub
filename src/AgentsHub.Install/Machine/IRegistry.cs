namespace AgentsHub.Install.Machine;

/// <summary>Values under <c>HKEY_LOCAL_MACHINE</c>; a key is the path below the hive.</summary>
public interface IRegistry
{
    bool KeyExists(string key);

    /// <summary>In registry order; empty when the key is missing.</summary>
    IReadOnlyList<string> ValueNames(string key);

    /// <summary>Null when missing or of another kind.</summary>
    string? ReadString(string key, string name);

    /// <summary>Null when missing or of another kind.</summary>
    int? ReadDword(string key, string name);

    /// <summary>Null when missing or of another kind.</summary>
    IReadOnlyList<string>? ReadMultiString(string key, string name);

    void WriteDword(string key, string name, int value);

    void WriteMultiString(string key, string name, IReadOnlyList<string> lines);

    void DeleteValue(string key, string name);
}
