using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentsHub.Hooks;

/// <summary>
///     <c>%LOCALAPPDATA%\AgentsHub\projects.json</c>: directory -> project key, learned from successful calls, so an offline
///     add can name its project in the placeholder. A directory maps to the key of its nearest recorded ancestor.
/// </summary>
public sealed class ProjectCache(string path)
{
    public string Path { get; } = path;

    /// <summary>The cache of this environment; null without <c>LOCALAPPDATA</c>.</summary>
    public static ProjectCache? For(Func<string, string?> env)
    {
        return env("LOCALAPPDATA") is { Length: > 0 } local
            ? new ProjectCache(System.IO.Path.Combine(local, "AgentsHub", "projects.json"))
            : null;
    }

    /// <summary>The key of the nearest recorded ancestor of <paramref name="directory" />; null when none is recorded.</summary>
    public string? KeyFor(string directory)
    {
        var map = Read();
        for (var dir = Normal(directory); dir.Length > 0; dir = Normal(System.IO.Path.GetDirectoryName(dir) ?? ""))
            if (map.TryGetValue(dir, out var key))
                return key;
        return null;
    }

    /// <summary>The project keys recorded so far, without a call to the hub; empty when none is.</summary>
    public IReadOnlySet<string> Keys()
    {
        return Read().Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Records each <c>Directory</c> -> <c>Key</c> of <paramref name="entries" />; the file is replaced whole, so a
    ///     reader never sees half of it.
    /// </summary>
    public void Record(IEnumerable<(string Directory, string Key)> entries)
    {
        var map = Read();
        var changed = false;
        foreach (var (directory, key) in entries)
        {
            var dir = Normal(directory);
            if (dir.Length == 0 || key.Length == 0 || (map.TryGetValue(dir, out var old) && old == key))
                continue;
            map[dir] = key;
            changed = true;
        }

        if (!changed)
            return;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = $"{Path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(map, ProjectCacheJson.Default.DictionaryStringString));
        File.Move(temp, Path, true);
    }

    /// <summary>The recorded map; a file that is not such a map counts as empty and the next <see cref="Record" /> replaces it.</summary>
    private Dictionary<string, string> Read()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(Path))
            return map;
        Dictionary<string, string>? stored;
        try
        {
            stored = JsonSerializer.Deserialize(File.ReadAllText(Path),
                ProjectCacheJson.Default.DictionaryStringString);
        }
        catch (JsonException)
        {
            return map;
        }

        foreach (var (dir, key) in stored ?? [])
            map[Normal(dir)] = key;
        return map;
    }

    private static string Normal(string directory)
    {
        return directory.Length == 0
            ? ""
            : System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(directory));
    }
}

/// <summary>The map's JSON without reflection, as the library runs under NativeAOT.</summary>
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class ProjectCacheJson : JsonSerializerContext;