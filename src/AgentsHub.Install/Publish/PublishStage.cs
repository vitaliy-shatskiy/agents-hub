using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Publish;

/// <summary>
///     Where a build is published and run from: never a directory that exists, since a hook may be running the CLI in it.
/// </summary>
public static class PublishStage
{
    /// <summary>
    ///     The directory itself when it does not exist, else a new sibling <c>&lt;dir&gt;.&lt;yyyyMMddHHmmss UTC&gt;</c>, with
    ///     <c>-&lt;n&gt;</c> from 2 on.
    /// </summary>
    public static string For(InstallMachine machine, string versionDir)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var dir = Path.GetFullPath(versionDir).TrimEnd('\\');
        if (machine.Files.Stat(dir) is null)
            return dir;
        var stamp = machine.Time.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var sibling = $"{dir}.{stamp}";
        var n = 1;
        while (machine.Files.Stat(sibling) is not null)
        {
            n++;
            sibling = string.Create(CultureInfo.InvariantCulture, $"{dir}.{stamp}-{n}");
        }

        return sibling;
    }
}
