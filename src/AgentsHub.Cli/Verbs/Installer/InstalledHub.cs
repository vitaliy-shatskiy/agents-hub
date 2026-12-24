using AgentsHub.Install.Flip;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>
///     The installed hub as its registration names it. A database not registered in a <c>data\</c> folder names no data
///     directory: <see cref="DataDirRefusal" /> says so and the verbs block on it.
/// </summary>
public sealed record InstalledHub(RegisteredService Service, string DataDir, string? Account, string Pipe, string? DataDirRefusal)
{
    public static InstalledHub Read(InstallMachine machine, InstallDefaults defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        var service = RegisteredService.Read(machine);
        var dataPath = SettingLines.ValueOf(service.Environment, "Hub__DataPath");
        var registered = dataPath is { Length: > 0 } ? HubLines.DataDirOf(dataPath) : null;
        var refusal = dataPath is { Length: > 0 } && registered is null
            ? $"the registered Hub__DataPath {dataPath} does not lie in a ...\\data directory: the hub's data directory cannot be derived from it"
            : null;
        return new InstalledHub(service, registered ?? defaults.DataDir, InstallContext.AccountOf(service.Facts),
            SettingLines.ValueOf(service.Environment, "Hub__PipeName") is { Length: > 0 } pipe ? pipe : HubLines.PipeName, refusal);
    }

    /// <summary>
    ///     Asks the CLI beside the service (never one found by PATH) whether a directory is flipped; throws when there is no
    ///     service or no CLI an elevated run may start.
    /// </summary>
    public FlipAsk Ask(InstallMachine machine)
    {
        return (directory, ct) =>
        {
            var facts = Service.Facts ??
                        throw new InvalidOperationException($"service {RegisteredService.Name} is not installed: no hub can say whether {directory} is flipped");
            var versionDir = Path.GetDirectoryName(facts.ImagePath) ?? "";
            var binDir = Path.GetDirectoryName(versionDir) ?? "";
            var cli = CliTrust.Beside(machine.Files, versionDir) ??
                      throw new InvalidOperationException($"no aghub.exe beside the service in {versionDir}");
            return HubCli.RunAsync(machine, binDir, cli, ["memory", "flipped", "--dir", directory],
                new Dictionary<string, string?>(StringComparer.Ordinal) { [HubClient.PipeVariable] = Pipe }, binDir, null, ct);
        };
    }
}
