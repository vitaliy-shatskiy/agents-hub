using AgentsHub.Install.Machine;
using AgentsHub.Install.Windows;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>Elevation, read before anything else, and the machine port, made only after it passed. Tests fake both.</summary>
public sealed record InstallHost(Func<bool> IsElevated, Func<InstallMachine> Machine)
{
    /// <summary>This PC: the token's elevation and the Windows adapters of the port.</summary>
    public static InstallHost ThisPc { get; } = new(() => Environment.IsPrivilegedProcess, Windows);

    private static InstallMachine Windows()
    {
        return OperatingSystem.IsWindows()
            ? WindowsMachine.Create()
            : throw new PlatformNotSupportedException("aghub install changes a Windows service");
    }
}
