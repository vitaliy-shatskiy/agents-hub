namespace AgentsHub.Install.Schema;

/// <summary>The schema matches the preflight's migrated copy, or a difference was accepted.</summary>
/// <param name="Line">The "schema: ..." line for the run's output.</param>
public sealed record SchemaCheckPassed(string Line) : SchemaCheckOutcome(Line);
