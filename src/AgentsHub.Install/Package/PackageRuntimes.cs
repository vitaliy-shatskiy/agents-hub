using System.Globalization;
using System.Text.Json;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Package;

/// <summary>
///     Whether the .NET the service will start on holds the shared frameworks of a package's programs. Windows starts a
///     service with the machine's variables only, so the user's <c>DOTNET_ROOT</c> never counts.
/// </summary>
public static class PackageRuntimes
{
    private const string RuntimeConfig = "AgentsHub.Core.runtimeconfig.json";

    /// <summary>The .NET host reads the location of x64 in the 32-bit view.</summary>
    private const string InstalledX64 = @"SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64";

    private static readonly (string Framework, string WingetId)[] Needed =
    [
        ("Microsoft.NETCore.App", "Microsoft.DotNet.Runtime"), ("Microsoft.AspNetCore.App", "Microsoft.DotNet.AspNetCore"),
    ];

    /// <summary>Null when both frameworks are there in a stable version of the package's major.</summary>
    public static string? Problem(InstallMachine machine, PackageSource package, string programFiles)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(package);
        var config = Path.Join(package.Root, RuntimeConfig);
        if (Major(machine.Files, config) is not { } major)
            return $"{config} names no .NET version: the runtimes the hub needs are not known";
        var (dotnet, variable) = Directory(machine.Registry, programFiles);
        var missing = Needed.Where(n => !Holds(machine.Files, Path.Join(dotnet, "shared", n.Framework), major)).ToList();
        if (missing.Count == 0)
            return null;
        var names = string.Join(" and ", missing.Select(m => string.Create(CultureInfo.InvariantCulture, $"no {m.Framework} {major}")));
        var ids = string.Join(' ', Needed.Select(n => string.Create(CultureInfo.InvariantCulture, $"{n.WingetId}.{major}")));
        // winget installs into the default directory, which a machine variable hides
        var hidden = variable is null ? "" : $" (the machine variable {variable} names that directory: remove it, or install them there)";
        return $"{names} in {dotnet}, the .NET the service starts on{hidden}: run winget install {ids}, then run this again";
    }

    /// <summary>The one directory, in the .NET host's own order, with the variable that names it.</summary>
    private static (string Path, string? Variable) Directory(IRegistry registry, string programFiles)
    {
        foreach (var variable in (string[])["DOTNET_ROOT_X64", "DOTNET_ROOT"])
            if (registry.ReadString(MachineEnvironment.Key, variable) is { Length: > 0 } named)
                return (Trimmed(Environment.ExpandEnvironmentVariables(named)), variable);
        return registry.ReadString(InstalledX64, "InstallLocation") is { Length: > 0 } registered
            ? (Trimmed(registered), null)
            : (Path.Join(programFiles, "dotnet"), null);
    }

    private static string Trimmed(string directory)
    {
        return Path.TrimEndingDirectorySeparator(directory);
    }

    /// <summary>A preview's folder name has a suffix, which is no <see cref="Version" />.</summary>
    private static bool Holds(IFiles files, string framework, int major)
    {
        return files.Stat(framework) is { IsDirectory: true } && files.List(framework).Any(d =>
            Version.TryParse(Path.GetFileName(d), out var version) && version.Major == major && files.Stat(d) is { IsDirectory: true });
    }

    /// <summary>The major version the hub's own programs name; null when the file does not say.</summary>
    private static int? Major(IFiles files, string config)
    {
        try
        {
            using var json = JsonDocument.Parse(files.Read(config));
            return json.RootElement.TryGetProperty("runtimeOptions", out var options) && options.TryGetProperty("frameworks", out var frameworks) &&
                   frameworks.EnumerateArray().Select(f => f.GetProperty("version").GetString()).FirstOrDefault() is { } version &&
                   int.TryParse(version.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
                ? major
                : null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException || PortFailure.Is(e))
        {
            return null;
        }
    }
}
