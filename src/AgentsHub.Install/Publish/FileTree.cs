using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Publish;

/// <summary>A directory tree's files; links are neither followed nor listed.</summary>
public static class FileTree
{
    /// <summary>Full paths.</summary>
    public static IReadOnlyList<string> Files(IFiles files, string directory)
    {
        ArgumentNullException.ThrowIfNull(files);
        var found = new List<string>();
        var pending = new Stack<string>([directory]);
        while (pending.TryPop(out var dir))
        {
            foreach (var entry in files.List(dir))
            {
                switch (files.Stat(entry))
                {
                    case null or { IsReparsePoint: true }:
                        break;
                    case { IsDirectory: true }:
                        pending.Push(entry);
                        break;
                    default:
                        found.Add(entry);
                        break;
                }
            }
        }

        return found;
    }

    /// <summary>To the same relative paths.</summary>
    public static void Copy(IFiles files, string source, string destination)
    {
        ArgumentNullException.ThrowIfNull(files);
        files.CreateDirectory(destination);
        foreach (var file in Files(files, source).Order(StringComparer.OrdinalIgnoreCase))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            var parent = Path.GetDirectoryName(target);
            if (parent is not null && files.Stat(parent) is null)
                files.CreateDirectory(parent);
            files.Copy(file, target);
        }
    }
}
