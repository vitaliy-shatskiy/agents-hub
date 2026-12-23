namespace AgentsHub.Architecture.Tests;

public sealed record ProjectRow(string Project, string AssemblyName, IReadOnlyList<string> MayUse);
