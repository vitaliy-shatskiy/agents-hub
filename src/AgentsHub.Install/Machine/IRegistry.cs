namespace AgentsHub.Install.Machine;

/// <summary>Values under <c>HKEY_LOCAL_MACHINE</c>; a key is the path below the hive.</summary>
public interface IRegistry
{
    bool KeyExists(string key);

    /// <summary>In registry order; empty when the key is missing.</summary>
    IReadOnlyList<string> ValueNames(string key);

    /// <summary>Null when missing or of another kind.</summary>
    string? ReadString(string key, string name);

    /// <summary>With the value's kind, its variables unexpanded.</summary>
    RegistryText ReadText(string key, string name);

    /// <summary>Null when missing or of another kind.</summary>
    int? ReadDword(string key, string name);

    /// <summary>Null when missing or of another kind.</summary>
    IReadOnlyList<string>? ReadMultiString(string key, string name);

    /// <summary><paramref name="kind" /> is one of the two text kinds.</summary>
    void WriteText(string key, string name, string text, RegistryTextKind kind);

    /// <summary>
    ///     The text with the machine's variables expanded, as Windows expands the machine Path: a variable of the user or of
    ///     this process stays as it is written.
    /// </summary>
    string ExpandMachineVariables(string text);

    /// <summary>Tells the running programs that the environment in the registry changed. A program that does not answer is left out.</summary>
    void AnnounceEnvironment();

    void WriteDword(string key, string name, int value);

    void WriteMultiString(string key, string name, IReadOnlyList<string> lines);

    void DeleteValue(string key, string name);
}
