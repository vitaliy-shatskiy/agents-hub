namespace AgentsHub.Install.Grants;

/// <summary>As the elevated run's environment names them.</summary>
public sealed record MachineFolders(
    string UserProfile,
    string SystemRoot,
    string ProgramData,
    string ProgramFiles,
    string ProgramFilesX86);
