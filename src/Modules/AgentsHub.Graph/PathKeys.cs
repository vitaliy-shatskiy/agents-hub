using System.Buffers;
using System.Collections.Concurrent;
using System.Security;
using System.Text;

namespace AgentsHub.Graph;

/// <summary>
/// The one place a path becomes a graph key, so two spellings of one file are one key: "/" separators, ".." not
/// resolved; on Windows existing segments take the disk's casing, the rest stays as given. A key's casing can
/// therefore change between looks, so the store matches path keys ignoring case and re-spells them.
/// </summary>
public static class PathKeys
{
    /// <summary>Characters no Windows file name holds; a segment with one is never looked up.</summary>
    private static readonly SearchValues<char> NoName = SearchValues.Create("*?<>\"|");

    /// <summary>The disk casings one run looked up; null outside a run.</summary>
    private static readonly AsyncLocal<ConcurrentDictionary<(string Directory, string Segment), string?>?> RunCache =
        new();

    /// <summary>Path keys differing only in case are one path here (Windows).</summary>
    public static bool IgnoreCase { get; } = OperatingSystem.IsWindows();

    public static StringComparison Comparison { get; } =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The key form of path; null when nothing is left of it.</summary>
    public static string? Canonical(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var p = path.Trim().Replace('\\', '/');
        while (p.Contains("//", StringComparison.Ordinal))
            p = p.Replace("//", "/", StringComparison.Ordinal);
        while (p.StartsWith("./", StringComparison.Ordinal))
            p = p[2..];
        if (p.Length > 1)
            p = p.TrimEnd('/');
        if (p.Length >= 2 && p[1] == ':' && char.IsAsciiLetter(p[0]))
            p = char.ToUpperInvariant(p[0]) + p[1..];
        if (p.Length == 0 || p == "/")
            return null;
        return IgnoreCase && IsRooted(p) ? DiskCasing(p) : p;
    }

    /// <summary>Starts as a full Windows path (X:/): a path or commit key.</summary>
    public static bool IsRooted(string key)
    {
        return key is { Length: >= 3 } && key[1] == ':' && key[2] == '/' && char.IsAsciiLetter(key[0]);
    }

    public static bool MatchesByCase(string key)
    {
        return IgnoreCase && IsRooted(key);
    }

    // only casing changes: a segment the disk answers under another name (8.3) is kept as given
    private static string DiskCasing(string p)
    {
        var segments = p[3..].Split('/');
        var current = p[..2] + Path.DirectorySeparatorChar;
        var result = new StringBuilder(p.Length).Append(p, 0, 2);
        for (var i = 0; i < segments.Length; i++)
        {
            var name = OnDisk(current, segments[i]);
            if (name is null)
            {
                for (; i < segments.Length; i++)
                    result.Append('/').Append(segments[i]);
                break;
            }

            result.Append('/').Append(name);
            current = Path.Combine(current, name);
        }

        return result.ToString();
    }

    /// <summary>
    /// Within the scope each entry's casing is read once; a rename by case during it is seen by the next run. Nested
    /// scopes share the outer cache.
    /// </summary>
    public static IDisposable CacheDiskCasing()
    {
        var outer = RunCache.Value;
        RunCache.Value = outer ?? new ConcurrentDictionary<(string Directory, string Segment), string?>();
        return new Restore(() => RunCache.Value = outer);
    }

    private static string? OnDisk(string directory, string segment)
    {
        return RunCache.Value is { } cache
            ? cache.GetOrAdd((directory, segment), k => ReadOnDisk(k.Directory, k.Segment))
            : ReadOnDisk(directory, segment);
    }

    private static string? ReadOnDisk(string directory, string segment)
    {
        if (segment is "." or ".." || segment.AsSpan().IndexOfAny(NoName) >= 0)
            return null;
        try
        {
            var hit = Directory.EnumerateFileSystemEntries(directory, segment).FirstOrDefault();
            if (hit is null)
                return null;
            var name = Path.GetFileName(hit);
            return string.Equals(name, segment, StringComparison.OrdinalIgnoreCase) ? name : segment;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or SecurityException)
        {
            return null; // not listable now: the invariant form
        }
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose()
        {
            undo();
        }
    }
}