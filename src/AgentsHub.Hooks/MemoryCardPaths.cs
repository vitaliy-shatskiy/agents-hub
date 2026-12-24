using AgentsHub.Paths;

namespace AgentsHub.Hooks;

/// <summary>
///     A written memory card's path as the post-tool hook reports it: links resolved (<see cref="RealPaths" />) on the
///     caller's side, since the hub's service account may not reach a profile junction. The path goes as given when it
///     cannot be resolved, is not on a fixed local drive (a share may answer only after seconds) or the budget ends first.
/// </summary>
public static class MemoryCardPaths
{
    public static Task<string> ResolveAsync(string fullPath, CancellationToken ct)
    {
        return ResolveAsync(fullPath, RealPaths.Resolve, ct);
    }

    /// <param name="resolve">The resolution; <see cref="RealPaths.Resolve" /> but in tests.</param>
    public static async Task<string> ResolveAsync(string fullPath, Func<string, string> resolve, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        ArgumentNullException.ThrowIfNull(resolve);
        if (!OnFixedDrive(fullPath))
            return fullPath;
        try
        {
            // Off the caller's thread, so the budget bounds a hung resolution; one left running ends with the process.
            return await Task.Run(() => resolve(fullPath), CancellationToken.None).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return fullPath;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The budget is spent: the ping that follows is given up by the same token.
            return fullPath;
        }
    }

    /// <summary>A drive-letter path on a fixed local disk; a UNC or <c>\\?\</c> path or any other drive is not.</summary>
    internal static bool OnFixedDrive(string fullPath)
    {
        if (!OperatingSystem.IsWindows())
            return fullPath.StartsWith('/', StringComparison.Ordinal);
        if (fullPath.Length < 3 || !char.IsAsciiLetter(fullPath[0]) || fullPath[1] != ':' ||
            fullPath[2] is not ('\\' or '/'))
            return false;
        return new DriveInfo(fullPath[..1]).DriveType == DriveType.Fixed;
    }
}