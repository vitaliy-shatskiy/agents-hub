using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.AccessControl;
using AgentsHub.EndToEnd.Tests;
using AgentsHub.Graph.Indexing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

[assembly: AssemblyFixture(typeof(GitTestContainer))]

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The container a test hub runs git in, never the hub's own <see cref="GitProcess.ContainerName" />. A hub takes
///     <see cref="Use" />; the profile is removed when the assembly's tests end.
/// </summary>
public sealed class GitTestContainer : IDisposable
{
    /// <summary>The process id follows, so two test runs never share or remove a profile.</summary>
    public const string Prefix = "AgentsHub.Git.tests.e2e.";

    /// <summary>Removes the profiles of earlier runs whose process no longer runs.</summary>
    public GitTestContainer()
    {
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Packages");
        if (!OperatingSystem.IsWindows() || !Directory.Exists(packages))
            return;
        foreach (var stale in Directory.EnumerateDirectories(packages, Prefix + "*").Select(Path.GetFileName)
                     .OfType<string>().ToList())
        {
            if (!int.TryParse(stale[Prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || id == Environment.ProcessId || Running(id))
                continue;
            try
            {
                GitContainer.Delete(stale);
            }
            catch (Win32Exception ex)
            {
                Trace.TraceWarning(
                    $"the stale test profile {stale} stays: {ex.Message}"); // another run removed it meanwhile
            }
        }

        static bool Running(int id)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false; // no such process
            }
        }
    }

    public static string Name { get; } = Prefix + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()
            && Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Packages", Name)))
            GitContainer.Delete(Name);
    }

    /// <summary>The last registration of the git runner wins.</summary>
    public static void Use(IServiceCollection services)
    {
        services.AddSingleton(s =>
            new GitProcess(s.GetRequiredService<GitOptions>(), Name, TestTimeouts.Hang, s.GetService<ILogger<GitProcess>>()));
    }

    /// <summary>Grants read of the repository's <c>.git</c> only, never the working tree. Windows only.</summary>
    public static void Grant(string repo)
    {
        if (!OperatingSystem.IsWindows())
            return;
        var directory = new DirectoryInfo(Path.Combine(repo, ".git"));
        var access = directory.GetAccessControl(AccessControlSections.Access);
        access.AddAccessRule(new FileSystemAccessRule(GitContainer.SidOf(Name), FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
            AccessControlType.Allow));
        directory.SetAccessControl(access);
    }
}
