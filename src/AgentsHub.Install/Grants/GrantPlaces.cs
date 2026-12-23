using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Grants;

/// <summary>
///     The directories no grant is ever made on, nor on anything above them: every user profile, Windows, Program Files,
///     ProgramData (<see cref="Protected" />); and the directories that hold user profiles (<see cref="ProfileRoots" />),
///     which no eco folder lies in or above.
/// </summary>
public sealed record GrantPlaces(IReadOnlyList<string> Protected, IReadOnlyList<string> ProfileRoots)
{
    private const string ProfileList = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    /// <summary>
    ///     Reads the places of this machine: the profiles directory from the registry (else the parent of the user's profile),
    ///     every directory in it, the user's profile and the system folders <paramref name="folders" /> names.
    /// </summary>
    public static GrantPlaces Read(InstallMachine machine, MachineFolders folders)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(folders);
        var profiles = ProfilesDirectory(machine.Registry, folders);
        List<string> found = [folders.UserProfile];
        if (machine.Files.Stat(profiles) is { IsDirectory: true })
            found.AddRange(machine.Files.List(profiles).Where(p => machine.Files.Stat(p) is { IsDirectory: true }));
        found.AddRange([folders.SystemRoot, folders.ProgramData, folders.ProgramFiles, folders.ProgramFilesX86]);
        return new GrantPlaces([.. found.Where(p => !string.IsNullOrEmpty(p))], [profiles, folders.UserProfile]);
    }

    /// <summary>The protected directories without the profile roots: what the eco flag check compares besides the profiles.</summary>
    public IReadOnlyList<string> ProtectedOutsideProfiles()
    {
        return [.. Protected.Where(p => !ProfileRoots.Any(r => GrantPaths.Same(r, p)))];
    }

    /// <summary>The protected directories and the profile roots: what the eco folder's guard compares.</summary>
    public IReadOnlyList<string> ProtectedAndProfiles()
    {
        return [.. Protected, .. ProfileRoots];
    }

    private static string ProfilesDirectory(IRegistry registry, MachineFolders folders)
    {
        var value = registry.ReadString(ProfileList, "ProfilesDirectory");
        var systemDrive = Path.GetPathRoot(folders.SystemRoot)?.TrimEnd('\\') ?? "";
        var expanded = value?.Replace("%SystemDrive%", systemDrive, StringComparison.OrdinalIgnoreCase);
        return expanded is null || expanded.Contains('%', StringComparison.Ordinal)
            ? Path.GetDirectoryName(folders.UserProfile) ?? folders.UserProfile
            : expanded;
    }
}
