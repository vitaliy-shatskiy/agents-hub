using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows;

/// <summary>Everything below a directory, parents before children; a link is never descended into.</summary>
[SupportedOSPlatform("windows")]
internal static class EntryTree
{
    public static IEnumerable<string> Below(string directory)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            yield return entry;
            var attributes = File.GetAttributes(entry);
            if (attributes.HasFlag(FileAttributes.Directory) && !attributes.HasFlag(FileAttributes.ReparsePoint))
                foreach (var below in Below(entry))
                    yield return below;
        }
    }
}
