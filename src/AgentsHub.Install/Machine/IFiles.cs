namespace AgentsHub.Install.Machine;

/// <summary>
///     Listings and deletes never follow a link: a link inside a tree is an entry of its own. A write over a file another
///     process holds open throws an <see cref="IOException" />; the sharing retry is the caller's.
/// </summary>
public interface IFiles
{
    /// <summary>Null when it does not exist.</summary>
    FileFacts? Stat(string path);

    /// <summary>Full paths, links as themselves.</summary>
    IReadOnlyList<string> List(string directory);

    byte[] Read(string path);

    /// <summary>Writes a temporary file beside the target, flushes it to disk, then renames it over the target.</summary>
    void WriteAtomic(string path, ReadOnlySpan<byte> content);

    /// <summary>False when the file exists.</summary>
    bool TryCreateNew(string path, ReadOnlySpan<byte> content);

    void CreateDirectory(string path);

    void Delete(string path);

    /// <summary>Deletes read-only entries too; links are deleted as themselves, never followed.</summary>
    void DeleteTree(string path);

    /// <summary>
    ///     Like <see cref="DeleteTree" />, also when this program runs from the tree. A file only this process holds moves to
    ///     a new directory beside the tree, which Windows deletes at its next restart; no path inside the tree is ever
    ///     scheduled. A file another process holds stays and is named with it.
    /// </summary>
    TreeRemoval RemoveTree(string path);

    /// <summary>The destination must not exist.</summary>
    void Move(string source, string destination);

    /// <summary>The destination must not exist.</summary>
    void Copy(string source, string destination);

    /// <summary>Bytes free to this process on the volume that holds <paramref name="path" />.</summary>
    long FreeBytes(string path);

    /// <summary>The version resource's product version (the build stamp); null when there is none.</summary>
    string? ProductVersion(string path);
}
