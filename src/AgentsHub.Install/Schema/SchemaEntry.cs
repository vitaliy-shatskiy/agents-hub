namespace AgentsHub.Install.Schema;

/// <summary>One object of a schema snapshot.</summary>
/// <param name="Sql">From sqlite_master; "" when it has none.</param>
public abstract record SchemaEntry(string Sql);
