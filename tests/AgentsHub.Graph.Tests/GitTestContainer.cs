using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Tests;

[assembly: AssemblyFixture(typeof(GitTestContainer))]

namespace AgentsHub.Graph.Tests;

/// <summary>
///     The container the graph tests run git in, never the hub's <see cref="GitProcess.ContainerName" />; its profile is
///     removed when the assembly's tests end.
/// </summary>
public sealed class GitTestContainer : IDisposable
{
    /// <summary>The process id follows, so two test runs never share or remove a profile.</summary>
    public const string Prefix = "AgentsHub.Git.tests.graph.";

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
                using var process = System.Diagnostics.Process.GetProcessById(id);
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
        Remove(Name);
    }

    public static GitProcess Process(string? git, string? scratchRoot, TimeSpan? timeout = null)
    {
        return new GitProcess(new GitOptions(git, scratchRoot), Name, timeout ?? TestTimeouts.Hang);
    }

    /// <summary>Grants read of the repository's <c>.git</c> only, never the working tree. Windows only.</summary>
    public static void Grant(string repo, string? container = null)
    {
        if (OperatingSystem.IsWindows())
            Allow(Path.Combine(repo, ".git"), container ?? Name, AccessControlType.Allow);
    }

    /// <summary>Adds an inherited read-and-execute rule for the container's SID on a folder of the test's own.</summary>
    [SupportedOSPlatform("windows")]
    public static void Allow(string folder, string container, AccessControlType type)
    {
        var directory = new DirectoryInfo(folder);
        var access = directory.GetAccessControl(AccessControlSections.Access);
        access.AddAccessRule(new FileSystemAccessRule(GitContainer.SidOf(container), FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, type));
        directory.SetAccessControl(access);
    }

    /// <summary>A registered profile has a folder under the account's packages.</summary>
    public static bool Registered(string container)
    {
        return Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Packages", container));
    }

    /// <summary>A profile that was never registered is no error.</summary>
    public static void Remove(string container)
    {
        if (!OperatingSystem.IsWindows() || !Registered(container))
            return;
        GitContainer.Delete(container);
    }
}
