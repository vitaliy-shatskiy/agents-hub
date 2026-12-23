namespace AgentsHub.Install.Schema;

/// <summary>An index, trigger, view or virtual table, compared by its SQL text.</summary>
/// <param name="Sql">From sqlite_master.</param>
public sealed record SqlEntry(string Sql) : SchemaEntry(Sql);
