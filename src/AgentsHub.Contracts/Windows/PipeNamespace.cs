using System.Runtime.Versioning;

namespace AgentsHub.Contracts.Windows;

/// <summary>The one reader of this PC's pipe namespace: whether a pipe of a name is listed.</summary>
[SupportedOSPlatform("windows")]
public static class PipeNamespace
{
    /// <summary>
    ///     True when a pipe of that name is listed; a listing that fails throws (<see cref="IOException" />,
    ///     <see cref="UnauthorizedAccessException" />).
    /// </summary>
    public static bool Exists(string name)
    {
        return Directory.GetFiles(@"\\.\pipe\").Contains(@"\\.\pipe\" + name, StringComparer.OrdinalIgnoreCase);
    }
}
