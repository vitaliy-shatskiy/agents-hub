namespace AgentsHub.Install.Schema;

/// <summary>What the schema check of a swap decided.</summary>
/// <param name="Text">The line a pass prints, or the reason of a refusal.</param>
public abstract record SchemaCheckOutcome(string Text);
