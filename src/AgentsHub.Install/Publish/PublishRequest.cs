namespace AgentsHub.Install.Publish;

/// <summary>A publish of the checkout <paramref name="Repo" /> into the new directory <paramref name="Stage" />.</summary>
/// <param name="VsInstallerDir">The Visual Studio Installer directory, where vswhere.exe lives (<see cref="VsInstaller" />).</param>
/// <param name="Path">This process's PATH.</param>
public sealed record PublishRequest(string Repo, string Stage, PublishTools Tools, string VsInstallerDir, string? Path)
{
    /// <summary>The native link's vcvarsall.bat calls vswhere.exe from this directory by name.</summary>
    public static string VsInstaller(string programFilesX86)
    {
        return System.IO.Path.Combine(programFilesX86, "Microsoft Visual Studio", "Installer");
    }
}
