namespace AgentsHub.Install.Schema;

/// <summary>
///     One entry per object of a database copy, keyed "&lt;type&gt; &lt;name&gt;" (case-insensitive, as SQLite names are);
///     sqlite_autoindex_ objects are left out.
/// </summary>
public sealed record SchemaSnapshot(IReadOnlyDictionary<string, SchemaEntry> Entries)
{
    public SchemaEntry this[string key] => Entries[key];

    public bool Contains(string key)
    {
        return Entries.ContainsKey(key);
    }
}
