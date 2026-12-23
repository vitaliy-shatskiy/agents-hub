namespace AgentsHub.Install.Machine;

/// <summary>A registry value read as text, its variables unexpanded; empty when <paramref name="Kind" /> is no text.</summary>
public sealed record RegistryText(RegistryTextKind Kind, string Text);
