using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>A file system in memory, case-insensitive; a write needs its directory.</summary>
internal sealed class FakeFiles(CallLog log, TimeProvider time) : IFiles
{
    private readonly Dictionary<string, Node> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _versions = new(StringComparer.OrdinalIgnoreCase);

    public long Free { get; set; } = 100L * 1024 * 1024 * 1024;

    public FileFacts? Stat(string path)
    {
        log.Read($"file stat {path}");
        return _nodes.TryGetValue(path, out var node)
            ? new FileFacts(path, node.IsDirectory, node.IsReparsePoint, node.Content.Length, node.CreatedUtc, node.WrittenUtc)
            : null;
    }

    public IReadOnlyList<string> List(string directory)
    {
        log.Read($"file list {directory}");
        if (!_nodes.TryGetValue(directory, out var node) || !node.IsDirectory)
            throw new DirectoryNotFoundException(directory);
        return [.. _nodes.Keys.Where(k => IsChild(k, directory)).Order(StringComparer.OrdinalIgnoreCase)];
    }

    public byte[] Read(string path)
    {
        log.Read($"file read {path}");
        return _nodes.TryGetValue(path, out var node) && !node.IsDirectory
            ? [.. node.Content]
            : throw new FileNotFoundException("no such file", path);
    }

    public void WriteAtomic(string path, ReadOnlySpan<byte> content)
    {
        log.Write($"file write-atomic {path}");
        Put(path, content.ToArray());
    }

    public bool TryCreateNew(string path, ReadOnlySpan<byte> content)
    {
        log.Write($"file create-new {path}");
        if (_nodes.ContainsKey(path))
            return false;
        Put(path, content.ToArray());
        return true;
    }

    public void CreateDirectory(string path)
    {
        log.Write($"file create-directory {path}");
        AddDirectory(path);
    }

    public void Delete(string path)
    {
        log.Write($"file delete {path}");
        if (!_nodes.TryGetValue(path, out var node))
            throw new FileNotFoundException("no such file", path);
        if (node.IsDirectory && !node.IsReparsePoint)
            throw new IOException($"{path} is a directory");
        _nodes.Remove(path);
    }

    public void DeleteTree(string path)
    {
        log.Write($"file delete-tree {path}");
        if (!_nodes.ContainsKey(path))
            throw new DirectoryNotFoundException(path);
        foreach (var key in Tree(path))
            _nodes.Remove(key);
    }

    /// <summary>What a tree's removal answers instead of deleting it; null deletes.</summary>
    public Func<string, TreeRemoval?>? OnRemoveTree { get; set; }

    public TreeRemoval RemoveTree(string path)
    {
        if (OnRemoveTree?.Invoke(path) is { Left.Count: > 0 } left)
        {
            log.Write($"file delete-tree {path}");
            return left;
        }

        DeleteTree(path);
        return OnRemoveTree?.Invoke(path) ?? new TreeRemoval(null, []);
    }

    public void Move(string source, string destination)
    {
        log.Write($"file move {source} {destination}");
        if (!_nodes.ContainsKey(source))
            throw new FileNotFoundException("no such entry", source);
        if (_nodes.ContainsKey(destination))
            throw new IOException($"{destination} exists");
        RequireParent(destination);
        foreach (var key in Tree(source))
        {
            _nodes[destination + key[source.Length..]] = _nodes[key];
            _nodes.Remove(key);
            if (_versions.Remove(key, out var version))
                _versions[destination + key[source.Length..]] = version;
        }
    }

    public void Copy(string source, string destination)
    {
        log.Write($"file copy {source} {destination}");
        if (!_nodes.TryGetValue(source, out var node) || node.IsDirectory)
            throw new FileNotFoundException("no such file", source);
        if (_nodes.ContainsKey(destination))
            throw new IOException($"{destination} exists");
        Put(destination, [.. node.Content]);
        // the version resource is part of the file
        if (_versions.TryGetValue(source, out var version))
            _versions[destination] = version;
    }

    public long FreeBytes(string path)
    {
        log.Read($"file free {path}");
        return Free;
    }

    public string? ProductVersion(string path)
    {
        log.Read($"file product-version {path}");
        return _versions.GetValueOrDefault(path);
    }

    /// <summary>Arranges without a recorded call.</summary>
    public void SetProductVersion(string path, string version)
    {
        _versions[path] = version;
    }

    /// <summary>With the directories above, without a recorded call.</summary>
    public void AddDirectory(string path)
    {
        for (var dir = path; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            _nodes.TryAdd(dir, new Node(true, false, [], time.GetUtcNow(), time.GetUtcNow()));
    }

    /// <summary>With the directories above, without a recorded call.</summary>
    public void AddFile(string path, byte[] content)
    {
        AddDirectory(Path.GetDirectoryName(path) ?? "");
        _nodes[path] = new Node(false, false, [.. content], time.GetUtcNow(), time.GetUtcNow());
    }

    /// <summary>The link's directory entry only; <see cref="FakeLinks" /> holds where it points.</summary>
    public void AddReparsePoint(string path)
    {
        AddDirectory(Path.GetDirectoryName(path) ?? "");
        _nodes[path] = new Node(true, true, [], time.GetUtcNow(), time.GetUtcNow());
    }

    private void Put(string path, byte[] content)
    {
        RequireParent(path);
        var now = time.GetUtcNow();
        _nodes[path] = _nodes.TryGetValue(path, out var old)
            ? old with { Content = content, WrittenUtc = now }
            : new Node(false, false, content, now, now);
    }

    private void RequireParent(string path)
    {
        var parent = Path.GetDirectoryName(path);
        if (parent is not null && !_nodes.ContainsKey(parent))
            throw new DirectoryNotFoundException(parent);
    }

    private List<string> Tree(string path)
    {
        var below = path.TrimEnd('\\') + "\\";
        return
        [
            .. _nodes.Keys.Where(k => string.Equals(k, path, StringComparison.OrdinalIgnoreCase) ||
                                      k.StartsWith(below, StringComparison.OrdinalIgnoreCase)),
        ];
    }

    private static bool IsChild(string path, string directory)
    {
        return string.Equals(Path.GetDirectoryName(path), directory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    private sealed record Node(bool IsDirectory, bool IsReparsePoint, byte[] Content, DateTimeOffset CreatedUtc, DateTimeOffset WrittenUtc);
}
