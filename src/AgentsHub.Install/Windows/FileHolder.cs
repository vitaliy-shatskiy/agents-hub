namespace AgentsHub.Install.Windows;

/// <summary>A process that has a file open or loaded, by the name Windows shows for it.</summary>
internal sealed record FileHolder(int ProcessId, string Name);
