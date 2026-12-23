using AgentsHub.Install.Package;

namespace AgentsHub.Install.Publish;

/// <summary>A publish into the new directory <paramref name="Stage" />: a build of the checkout <paramref name="Repo" />, or a copy of <paramref name="Package" />.</summary>
/// <param name="Tools">Null only with a package.</param>
/// <param name="VsInstallerDir">The Visual Studio Installer directory, where vswhere.exe lives (<see cref="VsInstaller" />).</param>
/// <param name="Path">This process's PATH.</param>
/// <param name="Package">Null: the checkout is built.</param>
/// <param name="Version">What the built programs report; null: the projects' own.</param>
public sealed record PublishRequest(string Repo, string Stage, PublishTools? Tools, string VsInstallerDir, string? Path, PackageSource? Package = null,
    string? Version = null)
{
    /// <summary>The native link's vcvarsall.bat calls vswhere.exe from this directory by name.</summary>
    public static string VsInstaller(string programFilesX86)
    {
        return System.IO.Path.Combine(programFilesX86, "Microsoft Visual Studio", "Installer");
    }
}
