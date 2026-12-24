using System.Globalization;
using System.Text;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     The restore point of a swap: the database set copied once the old process has exited, checked, with the highest
///     change number. Pruning <c>preswap\</c> is the installer's one deletion of database copies: a run reaches it only with
///     no cut journal, so no journal names a pruned one.
/// </summary>
public static class SwapSnapshot
{
    public const int Kept = 2;

    public const string SeqFile = "seq.txt";

    public static readonly IReadOnlyList<string> Suffixes = ["", "-wal", "-shm"];

    /// <summary>Throws when there is no database or the copy fails its quick check.</summary>
    public static string Create(SwapContext context, string id)
    {
        ArgumentNullException.ThrowIfNull(context);
        var files = context.Machine.Files;
        var root = Path.Join(Path.TrimEndingDirectorySeparator(Path.GetFullPath(context.DataDir)), "preswap");
        if (files.Stat(root) is null)
            files.CreateDirectory(root);
        foreach (var old in files.List(root).Select(files.Stat).OfType<Machine.FileFacts>()
                     .Where(f => f is { IsDirectory: true, IsReparsePoint: false })
                     .OrderByDescending(f => f.CreatedUtc).Skip(Kept))
            files.DeleteTree(old.Path);
        var dir = Path.Join(root, id);
        files.CreateDirectory(dir);
        var leaf = Path.GetFileName(context.Database);
        foreach (var suffix in Suffixes.Where(s => files.Stat(context.Database + s) is { IsDirectory: false }))
            files.Copy(context.Database + suffix, Path.Join(dir, leaf + suffix));
        if (files.Stat(Path.Join(dir, leaf)) is null)
            throw new FileNotFoundException($"there is no database at {context.Database}", context.Database);
        var read = context.Data.ReadSnapshot(dir, leaf);
        if (!string.Equals(read.QuickCheck, "ok", StringComparison.Ordinal))
            throw new InvalidOperationException($"the snapshot {dir} fails quick_check: {read.QuickCheck}");
        files.WriteAtomic(Path.Join(dir, SeqFile), Encoding.ASCII.GetBytes(read.MaxSeq.ToString(CultureInfo.InvariantCulture)));
        return dir;
    }
}
