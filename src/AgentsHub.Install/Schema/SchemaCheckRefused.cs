namespace AgentsHub.Install.Schema;

/// <summary>The swap fails its schema check and the stopped snapshot is put back.</summary>
/// <param name="Reason">Names -AllowSchemaChange where it would accept the difference.</param>
public sealed record SchemaCheckRefused(string Reason) : SchemaCheckOutcome(Reason);
