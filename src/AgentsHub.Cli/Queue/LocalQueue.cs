using System.Security.AccessControl;
using AgentsHub.Contracts;

namespace AgentsHub.Cli.Queue;

/// <summary>
///     The append-only offline queue: <c>&lt;dir&gt;\&lt;yyyyMMdd&gt;.jsonl</c>, one <see cref="QueuedWrite" /> per line.
///     Any number of CLI processes append at once; the hub claims a file by renaming it, so an appender never writes into
///     a file being read and deleted.
/// </summary>
public sealed class LocalQueue(string directory)
{
    /// <summary>Overrides the queue directory; else <c>%LOCALAPPDATA%\AgentsHub\queue</c>.</summary>
    public const string DirVariable = "AGHUB_QUEUE_DIR";

    private const string Base32Alphabet = "abcdefghijklmnopqrstuvwxyz234567";

    public string Directory { get; } = directory;

    /// <summary>The queue of this environment; null when neither <see cref="DirVariable" /> nor <c>LOCALAPPDATA</c> is set.</summary>
    public static LocalQueue? For(Func<string, string?> env)
    {
        return env(DirVariable) is { Length: > 0 } dir ? new LocalQueue(dir)
            : env("LOCALAPPDATA") is { Length: > 0 } local ? new LocalQueue(Path.Combine(local, "AgentsHub", "queue"))
            : null;
    }

    /// <summary>
    ///     Appends the line with one write through a handle that may only append, so lines of concurrent appenders never
    ///     interleave.
    /// </summary>
    /// <returns>False, writing nothing, when the line is longer than <see cref="QueuedWrite.MaxLineBytes" />.</returns>
    public bool Append(QueuedWrite w)
    {
        var line = w.Encode();
        if (line.Length > QueuedWrite.MaxLineBytes)
            return false;
        System.IO.Directory.CreateDirectory(Directory);
        var path = Path.Combine(Directory, QueuedWrite.FileName(w.At));
        using var stream = OpenForAppend(path);
        stream.Write(line);
        return true;
    }

    /// <summary>True when a queue file waits for the hub: one not claimed yet or one a replay left behind.</summary>
    public bool HasPending()
    {
        return PendingFiles().Any();
    }

    /// <summary>
    ///     True when a pending file contains <paramref name="text" />, e.g. a placeholder already handed out. A file the
    ///     replayer holds exclusively, or one deleted meanwhile, is skipped.
    /// </summary>
    public bool Mentions(string text)
    {
        return PendingFiles().Any(f =>
        {
            try
            {
                using var stream = new FileStream(f, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd().Contains(text, StringComparison.Ordinal);
            }
            catch (IOException)
            {
                return false;
            }
        });
    }

    /// <summary>
    ///     The placeholder of an offline add, <c>&lt;KEY&gt;-?</c> plus 6 base32 characters of the GUID's random tail (its
    ///     leading bytes are the clock and repeat for adds made close together).
    /// </summary>
    /// <param name="projectKey">The project's key; null gives <c>?</c>.</param>
    public static string Placeholder(string? projectKey, string key)
    {
        return $"{projectKey ?? "?"}-?{Base32(Guid.Parse(key).ToByteArray(true).AsSpan(10))[..6]}";
    }

    /// <summary>RFC 4648 base32, lowercase, unpadded.</summary>
    public static string Base32(ReadOnlySpan<byte> bytes)
    {
        var chars = new char[(bytes.Length * 8 + 4) / 5];
        int bits = 0, value = 0, n = 0;
        foreach (var b in bytes)
        {
            value = (value << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                chars[n++] = Base32Alphabet[(value >> (bits - 5)) & 31];
                bits -= 5;
            }
        }

        if (bits > 0)
            chars[n++] = Base32Alphabet[(value << (5 - bits)) & 31];
        return new string(chars, 0, n);
    }

    private IEnumerable<string> PendingFiles()
    {
        return System.IO.Directory.Exists(Directory)
            ? System.IO.Directory.EnumerateFiles(Directory).Where(f =>
                QueuedWrite.IsQueueFile(Path.GetFileName(f)) ||
                f.EndsWith(QueuedWrite.ClaimedSuffix, StringComparison.OrdinalIgnoreCase))
            : [];
    }

    /// <summary>A handle that only appends: every write goes to the current end of the file, whatever the position.</summary>
    private static FileStream OpenForAppend(string path)
    {
        const FileShare share = FileShare.ReadWrite | FileShare.Delete;
        if (OperatingSystem.IsWindows())
            return new FileInfo(path).Create(FileMode.Append, FileSystemRights.AppendData, share, 1,
                FileOptions.WriteThrough, null);
        return new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Append, Access = FileAccess.Write, Share = share, Options = FileOptions.WriteThrough,
            BufferSize = 0
        });
    }
}