using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Retention;

/// <summary>
///     A version directory directly under bin. A <see cref="Leftover" /> is a <c>.new-</c> / <c>.old-</c> one;
///     <see cref="CreatedUtc" /> orders the newest.
/// </summary>
public sealed record VersionDirectory(string Dir, string Key, bool Leftover, DateTimeOffset CreatedUtc)
{
    private const string CoreExe = "AgentsHub.Core.exe";
    private const string Current = "current";

    /// <summary>
    ///     Never a link, <c>current</c> or <c>current.new-&lt;id&gt;</c>; apart from leftovers, only a directory holding
    ///     AgentsHub.Core.exe is a version.
    /// </summary>
    public static IReadOnlyList<VersionDirectory> List(IFiles files, string binDir)
    {
        ArgumentNullException.ThrowIfNull(files);
        var found = new List<VersionDirectory>();
        foreach (var entry in files.List(binDir))
        {
            if (files.Stat(entry) is not { IsDirectory: true, IsReparsePoint: false } facts)
                continue;
            if (VersionName.Parse(Path.GetFileName(entry)) is not { } name ||
                string.Equals(name.Key, Current, StringComparison.OrdinalIgnoreCase))
                continue;
            var leftover = name.Leftover is not null;
            if (!leftover && files.Stat(Path.Combine(entry, CoreExe)) is not { IsDirectory: false })
                continue;
            found.Add(new VersionDirectory(entry, name.Key, leftover, facts.CreatedUtc));
        }

        return found;
    }
}
