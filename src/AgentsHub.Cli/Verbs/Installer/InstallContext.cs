using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Lock;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Package;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Publish;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>
///     One install verb's run after the elevation check: the machine port, the CLI host, the command names, the places no
///     grant goes on, git's container SID and the groups the hub account reads through.
/// </summary>
public sealed record InstallContext(InstallMachine Machine, CliHost Host, GrantPlaces Places, string GitContainerSid)
{
    public static CommandNames Commands { get; } = new("aghub install", "aghub install uninstall", "aghub install restart", "aghub install flip-revoke",
        "aghub install restore-access", OptionStyle.Cli);

    /// <summary>BUILTIN\Users: every local account is a member, so its entries count as the hub account's own read.</summary>
    // yagni: the account's other local groups are not read; add a port member when one matters
    public static IReadOnlyList<string> AccountGroups { get; } = ["S-1-5-32-545"];

    private const string Hub = "AgentsHub";

    public string ProgramData => Folder("ProgramData", Environment.SpecialFolder.CommonApplicationData);

    /// <summary>The Visual Studio Installer directory, where the publish finds vswhere.exe.</summary>
    public string VsInstallerDir => PublishRequest.VsInstaller(Folder("ProgramFiles(x86)", Environment.SpecialFolder.ProgramFilesX86));

    public string ProgramFiles => Folder("ProgramFiles", Environment.SpecialFolder.ProgramFiles);

    public string LocalAppData => Env("LOCALAPPDATA") ?? Path.Join(Env("USERPROFILE") ?? "", "AppData", "Local");

    /// <summary>The first install's defaults: <c>%ProgramData%\AgentsHub</c> and the installing user's local queue and hook journal.</summary>
    public InstallDefaults Defaults => new(Path.Join(ProgramData, Hub), Path.Join(LocalAppData, Hub, "queue"),
        Path.Join(LocalAppData, Hub, "hook-journal"));

    public string FirstInstallJournal => Path.Join(ProgramData, Hub, "install", "first-install.json");

    /// <summary>
    ///     Held by every apply from before a cut run's undo to its end; at a fixed place beside the data directory, so a
    ///     second apply never undoes a live run's journal.
    /// </summary>
    public string ApplyLock => Path.Join(ProgramData, Hub + "." + InstallLock.FileName);

    /// <summary>
    ///     How this run's lines name <c>aghub install</c>: started from a package that is not the installed version, by the
    ///     path of that aghub, since the one on PATH installs another version or does not exist yet.
    /// </summary>
    public CommandNames OwnCommands()
    {
        var image = Machine.Processes.Current().ImagePath;
        if (PackageReader.RootOf(Machine.Files, image) is not { } root ||
            string.Equals(Path.GetDirectoryName(root), Path.Join(InstalledHub.Read(Machine, Defaults).DataDir, "bin"), StringComparison.OrdinalIgnoreCase))
            return Commands;
        // the call operator: PowerShell takes a quoted path alone for text
        return Commands with { Install = (image.Contains(' ', StringComparison.Ordinal) ? $"& \"{image}\"" : image) + " install" };
    }

    public static InstallContext Of(InstallMachine machine, CliHost host)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(host);
        var folder = (string name, Environment.SpecialFolder fallback) => host.Env(name) ?? Environment.GetFolderPath(fallback);
        var folders = new MachineFolders(folder("USERPROFILE", Environment.SpecialFolder.UserProfile), folder("SystemRoot", Environment.SpecialFolder.Windows),
            folder("ProgramData", Environment.SpecialFolder.CommonApplicationData), folder("ProgramFiles", Environment.SpecialFolder.ProgramFiles),
            folder("ProgramFiles(x86)", Environment.SpecialFolder.ProgramFilesX86));
        return new InstallContext(machine, host, GrantPlaces.Read(machine, folders), ContainerSid(RepoGrants.ContainerName));
    }

    public string? Env(string name)
    {
        return Host.Env(name);
    }

    private string Folder(string name, Environment.SpecialFolder fallback)
    {
        return Env(name) ?? Environment.GetFolderPath(fallback);
    }

    /// <summary>
    ///     The AppContainer SID Windows derives from a container name: S-1-15-2- and seven 32-bit words of SHA-256 over the
    ///     lower-case UTF-16 name.
    /// </summary>
    public static string ContainerSid(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var hash = SHA256.HashData(Encoding.Unicode.GetBytes(name.ToLowerInvariant()));
        return "S-1-15-2-" + string.Join('-', Enumerable.Range(0, 7).Select(i => BitConverter.ToUInt32(hash, 4 * i).ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>The account a registered service runs as, without its <c>.\</c>; null without a service.</summary>
    public static string? AccountOf(ServiceFacts? facts)
    {
        return facts?.StartName.Replace(@".\", "", StringComparison.Ordinal);
    }
}
