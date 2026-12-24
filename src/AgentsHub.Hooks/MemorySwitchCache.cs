using System.Security.Cryptography;
using System.Text;

namespace AgentsHub.Hooks;

/// <summary>
///     <c>%LOCALAPPDATA%\AgentsHub\hook\&lt;hash of the session&gt;.&lt;feature&gt;-off</c>: the hub told this session it does not
///     serve a memory rpc (an older hub, or the module is switched off), so its hooks stop asking for
///     <see cref="Lifetime" />. A marker only saves a call: a missing, unreadable or future-dated one makes the hook ask
///     the hub, which alone decides what a session is shown.
/// </summary>
public sealed class MemorySwitchCache(string directory)
{
    /// <summary>The rpcs of event push: <c>NextTurn</c> and <c>Push</c>.</summary>
    public const string Push = "push";

    /// <summary>The memory ping: <c>FileChanged</c>.</summary>
    public const string Ping = "ping";

    /// <summary>
    ///     The fact pack of a subagent's brief: <c>Pack</c>. Its own marker: a hub without <c>Pack</c> still serves
    ///     <c>Push</c>, which the session must keep.
    /// </summary>
    public const string Pack = "pack";

    /// <summary>The most files one sweep looks at.</summary>
    private const int SweepLimit = 256;

    private const string Suffix = "-off";

    /// <summary>How long a marker holds; after it the session asks once more, so a hub whose switch was turned on is noticed.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    /// <summary>A marker older than this belongs to a session long over and is removed when another is written.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromDays(1);

    /// <summary>The cache of this environment; null without <c>LOCALAPPDATA</c>.</summary>
    public static MemorySwitchCache? For(Func<string, string?> env)
    {
        return env("LOCALAPPDATA") is { Length: > 0 } local
            ? new MemorySwitchCache(Path.Combine(local, "AgentsHub", "hook"))
            : null;
    }

    /// <summary>
    ///     The marker of <paramref name="feature" /> for <paramref name="session" />. The session id comes from stdin, so only
    ///     its hash reaches the file system.
    /// </summary>
    public string PathFor(string session, string feature)
    {
        return Path.Combine(directory,
            $"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(session)))[..32]}.{feature}{Suffix}");
    }

    /// <summary>Whether the hub said within <see cref="Lifetime" /> that it does not serve <paramref name="feature" />.</summary>
    public bool IsOff(string session, string feature)
    {
        try
        {
            // A missing file reads as the year 1601.
            var age = TimeProvider.System.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(PathFor(session, feature));
            return age >= TimeSpan.Zero && age < Lifetime;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Records that the hub does not serve <paramref name="feature" />; false when the marker could not be written.</summary>
    public bool MarkOff(string session, string feature)
    {
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(PathFor(session, feature), []);
            Sweep();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Removes old markers; one that cannot be removed is left for a later sweep.</summary>
    private void Sweep()
    {
        var old = TimeProvider.System.GetUtcNow().UtcDateTime - Kept;
        foreach (var file in Directory.EnumerateFiles(directory, "*" + Suffix).Take(SweepLimit))
            if (File.GetLastWriteTimeUtc(file) < old)
                TryDelete(file);
    }

    private static bool TryDelete(string file)
    {
        try
        {
            File.Delete(file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}