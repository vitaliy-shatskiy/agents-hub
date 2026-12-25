using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace AgentsHub.Graph.Indexing;

public sealed record SourceCommit(string Hash, string Author, DateTimeOffset At, string Subject);

/// <summary>
/// One cited file: the commits after Since, the ranked hunks of the committed and the uncommitted diff, or why
/// nothing could be read (Problem). One line cap covers both diffs, committed first; DiffLines and HunksTotal
/// count before it.
/// </summary>
public sealed record SourceChange(
    string Path,
    string? Repository,
    DateTimeOffset Since,
    IReadOnlyList<SourceCommit> Commits,
    int CommitsTotal,
    IReadOnlyList<DiffHunk> Hunks,
    IReadOnlyList<DiffHunk> Uncommitted,
    int DiffLines,
    int HunksTotal,
    bool DiffCut,
    IReadOnlyList<string> Terms,
    string? Problem);

/// <summary>What changed in a cited file, read by the hub's own git from local repositories only, bounded.</summary>
public interface ISourceHistory
{
    /// <param name="filePath">The cited file, a full path.</param>
    /// <param name="since">When the fact was last verified, else created.</param>
    /// <param name="repositories">The configured repositories the caller may read, never one taken from a
    ///     request.</param>
    /// <param name="terms">FactTerms.From of the fact; empty = no ranking.</param>
    /// <param name="ct">Cancellation is the only exception thrown; a git failure fills Problem.</param>
    Task<SourceChange> ChangesSinceAsync(string filePath, DateTimeOffset since,
        IReadOnlyCollection<string> repositories,
        IReadOnlyList<string> terms, CancellationToken ct);
}

/// <summary>The caps of a source history; MaxFileBytes bounds each side of the uncommitted diff.</summary>
public static class SourceHistoryLimits
{
    public const int MaxCommits = 20,
        MaxDiffLines = 300,
        MaxReadLines = 5000,
        MaxLineChars = 500,
        MaxFiles = 5,
        MaxTerms = 30;

    public const int MaxFileBytes = 1024 * 1024;
}

/// <summary>
/// Reads a cited file's history with fixed git arguments, only inside a configured repository. The repository is
/// untrusted input:
/// <list type="bullet">
/// <item>no link or junction on the path, and no .git redirect, include, commondir, alternates or core.worktree;</item>
/// <item>folders are held open, and the working file is opened by handle and checked for links, hard links and its
/// final path;</item>
/// <item>git reads objects only, so no repository filter, fsmonitor or hook runs; the uncommitted diff compares two
/// copies in the hub's scratch folder.</item>
/// </list>
/// </summary>
public sealed partial class SourceHistory : ISourceHistory
{
    /// <summary>git's empty tree per object format, the base of a file added after Since.</summary>
    private const string EmptyTreeSha1 = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    private const string EmptyTreeSha256 = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";

    /// <summary>
    ///     Open the entry itself, never a link's target, and give whatever answers no identity to impersonate.
    /// </summary>
    internal const uint AsItself =
        NativeMethods.OpenReparsePoint | NativeMethods.SqosPresent | NativeMethods.SecurityAnonymous;

    /// <summary>Global options before every command: no pager, literal pathspecs, no signature check.</summary>
    private static readonly string[] Fixed = ["--no-pager", "--literal-pathspecs", "-c", "log.showSignature=false"];

    /// <summary>Options of a repository call: attributes come from HEAD's tree only.</summary>
    private static readonly string[] InRepository = [.. Fixed, "--attr-source=HEAD"];

    private static readonly string[] DiffOptions = ["--no-color", "--no-ext-diff", "--no-textconv", "-U3"];

    /// <summary>Folders in .git held open for the call.</summary>
    private static readonly string[] HeldGitFolders = ["objects", Path.Join("objects", "pack"), "refs"];

    /// <summary>
    ///     Folders in .git whose entries may not be links: elsewhere would be another directory's objects.
    /// </summary>
    private static readonly string[] ObjectFolders = ["objects", Path.Join("objects", "pack")];

    /// <summary>Files git reads by name in .git, each checked like the working file.</summary>
    private static readonly string[] GitFiles =
    [
        "HEAD", "packed-refs", "shallow", "config", "config.worktree", "commondir", Path.Join("info", "alternates"),
        Path.Join("info", "grafts"),
        Path.Join("objects", "info", "alternates"), "FETCH_HEAD", "ORIG_HEAD"
    ];

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly IGitRunner _git;

    /// <param name="options">The configured git.</param>
    /// <param name="log">The hub's log, the only place what git said is written.</param>
    public SourceHistory(GitOptions options, ILogger? log = null)
        : this(new GitProcess(options ?? throw new ArgumentNullException(nameof(options)), log: log))
    {
    }

    public SourceHistory(GitProcess git)
        : this((IGitRunner)git)
    {
    }

    /// <summary>Test seam: git's answers without git.</summary>
    internal SourceHistory(IGitRunner git)
    {
        ArgumentNullException.ThrowIfNull(git);
        _git = git;
    }

    /// <summary>Test seam: awaited after the path check, before the file is opened.</summary>
    internal Func<Task>? BeforeOpen { get; init; }

    /// <summary>Test seam: awaited after the two copies are written, before git diffs them.</summary>
    internal Func<string, Task>? BeforeDiff { get; init; }

    public async Task<SourceChange> ChangesSinceAsync(string filePath, DateTimeOffset since,
        IReadOnlyCollection<string> repositories,
        IReadOnlyList<string> terms, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(repositories);
        ArgumentNullException.ThrowIfNull(terms);

        SourceChange Refused(string? repository, string problem)
        {
            return new SourceChange(filePath, repository, since, [], 0, [], [], 0, 0, false, terms, problem);
        }

        if (Locate(filePath, repositories) is not { } located)
            return Refused(null, $"not in a repository the hub knows: {filePath}");
        var root = located.Root;
        if (await _git.StartAsync(ct).ConfigureAwait(false) is { } unusable)
            return Refused(root, unusable);
        // opened once and held until the call ends
        using var held = new HeldFolders();
        string rootFinal;
        try
        {
            (var refusedRoot, rootFinal) = RootProblem(root, held);
            if (refusedRoot is not null)
                return Refused(root, refusedRoot);
            if (RepositoryProblem(root, rootFinal, held) is { } refusedRepository)
                return Refused(root, refusedRepository);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _git.Log(root, ex.Message);
            return Refused(root, $"the hub cannot check the repository {root}");
        }

        (string Relative, string? File)? walked;
        try
        {
            walked = Walk(root, located.Relative);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _git.Log(root, ex.Message);
            return Refused(root, $"the hub cannot list the way to {filePath}");
        }

        if (walked is not { } way)
            return Refused(root,
                $"not a working file the hub reads (a link, a junction or .git on the way): {filePath}");
        var (relative, file) = way;
        var working = Working.None;
        if (file is not null)
        {
            if (BeforeOpen is { } beforeOpen)
                await beforeOpen().ConfigureAwait(false);
            try
            {
                working = ReadWorking(file, Path.Join(rootFinal, relative.Replace('/', Path.DirectorySeparatorChar)),
                    ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _git.Log(root, ex.Message);
                return Refused(root, $"the hub cannot read {filePath}");
            }

            if (working.Refused is { } why)
                return Refused(root, $"not a working file the hub reads ({why}): {filePath}");
        }

        try
        {
            // a configured working tree elsewhere is never read
            if (await SetsWorktreeAsync(root, ct).ConfigureAwait(false))
                return Refused(root,
                    $"the repository {root} sets core.worktree: the hub reads only a working tree inside the repository");

            // newest first; the count is over all git listed
            var log = await RunAsync(root,
                    ["log", "--no-color", "--format=%H%x1f%an%x1f%aI%x1f%s", $"--since={Iso(since)}", "--", relative],
                    ct)
                .ConfigureAwait(false);
            var commits = log.Lines.Select(Commit).OfType<SourceCommit>().ToList();

            // base: one second before Since, so a commit in that second is listed and diffed; none = the empty
            // tree. Runs even with no commit listed: a merged branch can carry older dates
            var before = await RunAsync(root, ["rev-list", "-1", $"--before={Iso(since.AddSeconds(-1))}", "HEAD"], ct)
                .ConfigureAwait(false);
            var found = before.Lines.Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            var @base = found is not null && FullHash().IsMatch(found)
                ? found
                : await EmptyTreeAsync(root, commits, ct).ConfigureAwait(false);
            var committed = await RunAsync(root, ["diff", .. DiffOptions, @base, "HEAD", "--", relative], ct)
                .ConfigureAwait(false);
            var uncommitted = await UncommittedAsync(root, relative, working, ct).ConfigureAwait(false);

            var c = DiffRanking.Rank(string.Join('\n', committed.Lines), terms, SourceHistoryLimits.MaxDiffLines);
            var u = DiffRanking.Rank(string.Join('\n', uncommitted.Lines), terms,
                SourceHistoryLimits.MaxDiffLines - c.Hunks.Sum(h => h.Lines));
            return new SourceChange(filePath, root, since, commits.Take(SourceHistoryLimits.MaxCommits).ToList(),
                commits.Count, c.Hunks, u.Hunks,
                c.Lines + u.Lines, c.HunksTotal + u.HunksTotal, c.Cut || u.Cut || committed.Stopped || uncommitted.Cut,
                terms, null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or Win32Exception or IOException
                                       or UnauthorizedAccessException)
        {
            ct.ThrowIfCancellationRequested();
            // the hub's own sentences pass; a system exception's message is logged
            return Refused(root,
                ex is InvalidOperationException or TimeoutException ? ex.Message : _git.Unread(root, ex));
        }
    }

    [GeneratedRegex(@"^[0-9a-f]{40}(?:[0-9a-f]{24})?\z")]
    private static partial Regex FullHash();

    /// <summary>
    ///     Read by file name, outside the repository: git applies core.worktree before it answers anything.
    /// </summary>
    private async Task<bool> SetsWorktreeAsync(string root, CancellationToken ct)
    {
        var scratch = _git.NewScratch();
        try
        {
            foreach (var name in new[] { "config", "config.worktree" })
            {
                var file = Path.Join(root, ".git", name);
                if (!File.Exists(file))
                    continue;
                var asked = await _git.RunInScratchAsync(scratch,
                    [.. Fixed, "config", "--file", file, "--get", "core.worktree"], 10,
                    SourceHistoryLimits.MaxLineChars, ct, root).ConfigureAwait(false);
                if (asked.Code == 0)
                    return true;
                if (asked.Code != 1)
                    throw _git.Failed(root, asked.Code, asked.Error);
            }

            return false;
        }
        finally
        {
            GitProcess.Remove(scratch);
        }
    }

    /// <summary>
    /// HEAD's raw blob and the file's bytes, diffed as two scratch copies with --no-index, so git never reads the
    /// working tree. A side over MaxFileBytes is not diffed.
    /// </summary>
    private async Task<(IReadOnlyList<string> Lines, bool Cut)> UncommittedAsync(string root, string relative,
        Working working, CancellationToken ct)
    {
        if (working.Over)
            return ([], true);
        var old = await _git.RunBytesAsync(root, [.. InRepository, "cat-file", "blob", "HEAD:" + relative],
                SourceHistoryLimits.MaxFileBytes, ct)
            .ConfigureAwait(false);
        if (old.Over)
            return ([], true);
        var oldBytes = old.Output;
        if (old.Code != 0)
        {
            if (!old.Error.Contains("in 'HEAD'", StringComparison.Ordinal))
                throw _git.Failed(root, old.Code, old.Error);
            oldBytes = []; // not in HEAD: the whole file is new
        }

        if (oldBytes.AsSpan().SequenceEqual(working.Bytes))
            return ([], false);
        var scratch = _git.NewScratch();
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(scratch, "a"), oldBytes, ct).ConfigureAwait(false);
            await File.WriteAllBytesAsync(Path.Combine(scratch, "b"), working.Bytes, ct).ConfigureAwait(false);
            if (BeforeDiff is { } beforeDiff)
                await beforeDiff(scratch).ConfigureAwait(false);
            // full paths: git's working directory is not the scratch folder
            var diff = await _git.RunInScratchAsync(scratch,
                [
                    .. Fixed, "diff", "--no-index", .. DiffOptions, "--", Path.Combine(scratch, "a"),
                    Path.Combine(scratch, "b")
                ],
                SourceHistoryLimits.MaxReadLines, SourceHistoryLimits.MaxLineChars, ct).ConfigureAwait(false);
            if (!diff.Stopped && diff.Code is not (0 or 1)) // --no-index: 1 = the files differ
                throw _git.Failed(root, diff.Code, diff.Error);
            return (diff.Lines, diff.Stopped);
        }
        finally
        {
            GitProcess.Remove(scratch);
        }
    }

    private async Task<string> EmptyTreeAsync(string root, List<SourceCommit> commits, CancellationToken ct)
    {
        if (commits.Count > 0)
            return commits[0].Hash.Length == 64 ? EmptyTreeSha256 : EmptyTreeSha1;
        var format = await RunAsync(root, ["rev-parse", "--show-object-format"], ct).ConfigureAwait(false);
        return format.Lines.Count > 0 && format.Lines[0].Trim() == "sha256" ? EmptyTreeSha256 : EmptyTreeSha1;
    }

    // read only when it is no link, has one name and its final path is the expected one
    private static Working ReadWorking(string path, string expected, CancellationToken ct)
    {
        using var opened = OpenAsItself(path, false)!;
        if (opened.Link || opened.Handle is not { } handle)
            return new Working([], false, "a link, not a file");
        if (opened.Names > 1)
            return new Working([], false,
                $"a hard link: the file has {opened.Names} names, and another may lie outside the repository");
        if (FinalPath(handle) is not { } final || !SamePath(final, expected))
            return new Working([], false, "it resolves outside the repository");
        var length = RandomAccess.GetLength(handle);
        return length > SourceHistoryLimits.MaxFileBytes
            ? new Working([], true, null)
            : new Working(ReadAll(handle, length, ct), false, null);
    }

    private static byte[] ReadAll(SafeFileHandle handle, long length, CancellationToken ct)
    {
        var bytes = new byte[length];
        var read = 0;
        while (read < bytes.Length)
        {
            ct.ThrowIfCancellationRequested();
            var n = RandomAccess.Read(handle, bytes.AsSpan(read), read);
            if (n == 0)
                break;
            read += n;
        }

        return read == bytes.Length ? bytes : bytes[..read];
    }

    /// <summary>
    ///     Opens the file itself; on Windows links and names are counted by handle. Null only when absent and
    ///     absentIsNull.
    /// </summary>
    private static Opened? OpenAsItself(string path, bool absentIsNull)
    {
        if (!OperatingSystem.IsWindows())
        {
            var entry = new FileInfo(path);
            if (entry.LinkTarget is not null)
                return new Opened(null, true, 1);
            if (!entry.Exists && absentIsNull)
                return null;
        }

        var handle = OperatingSystem.IsWindows()
            ? OpenRaw(path)
            : File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            var error = handle.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
            if (absentIsNull && error is NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound)
                return null;
            var (link, names) = (false, 1u);
            if (OperatingSystem.IsWindows())
            {
                NativeMethods.FileInformation information = default;
                if (error == 0 && !NativeMethods.GetFileInformationByHandle(handle, out information))
                    error = Marshal.GetLastPInvokeError();
                if (error != 0)
                    throw new IOException($"the hub cannot open {path}: {new Win32Exception(error).Message}");
                (link, names) = ((information.Attributes & (uint)FileAttributes.ReparsePoint) != 0,
                    information.NumberOfLinks);
            }

            var opened = new Opened(handle, link, names);
            handle = null; // the opened file owns it now
            return opened;
        }
        finally
        {
            handle?.Dispose();
        }
    }

    /// <summary>Opens path as AsItself (Windows); an invalid handle on failure, the last error set.</summary>
    internal static SafeFileHandle OpenRaw(string path)
    {
        return NativeMethods.CreateFile(path, NativeMethods.GenericRead,
            NativeMethods.ShareRead | NativeMethods.ShareWrite | NativeMethods.ShareDelete,
            IntPtr.Zero, NativeMethods.OpenExisting, AsItself, IntPtr.Zero);
    }

    // the folder opened once and held: why it is not read (null = it is) and its final path
    private static (string? Problem, string Final) RootProblem(string root, HeldFolders held)
    {
        if (held.Open(root) is not { } folder)
            return ($"the repository {root} does not exist", root);
        if (folder.Link)
            return (
                $"the repository {root} is a link or junction: the hub reads a repository only at its configured path",
                root);
        if (!folder.Folder)
            return ($"the repository {root} is not a folder", root);
        if (!SamePath(folder.Final, root))
            return (
                $"the repository {root} is reached through a link or junction: the hub reads a repository only at its configured path",
                root);
        return (null, folder.Final);
    }

    /// <summary>Why the hub does not read this .git, decided before any git runs; null when it passes.</summary>
    private static string? RepositoryProblem(string root, string rootFinal, HeldFolders held)
    {
        var dotGit = Path.Join(root, ".git");
        if (held.Open(dotGit) is not { } git)
            return
                $"the repository {root} has no .git: the hub reads only a repository with a .git directory of its own";
        if (git.Link || (git.Folder && !SamePath(git.Final, Path.Join(rootFinal, ".git"))))
            return
                $"the repository {root} has a .git that is a link or junction: the hub reads only a repository whose .git is its own directory";
        if (!git.Folder)
            return
                $"the repository {root} has a .git file (a gitdir redirect): the hub reads only a repository whose .git is its own directory";
        foreach (var name in HeldGitFolders)
            if (held.Open(Path.Join(dotGit, name)) is { } folder
                && (folder.Link || !folder.Folder || !SamePath(folder.Final, Path.Join(rootFinal, ".git", name))))
                return
                    $"the repository {root} has .git/{name.Replace('\\', '/')} as a link or junction: the hub reads only objects and refs inside the repository";
        foreach (var name in ObjectFolders)
        {
            var folder = new DirectoryInfo(Path.Join(dotGit, name));
            if (folder.Exists && folder.EnumerateFileSystemInfos("*",
                        new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
                    .FirstOrDefault(e => e.Attributes.HasFlag(FileAttributes.ReparsePoint)) is { } link)
                return
                    $"the repository {root} has a link or junction in .git/{name.Replace('\\', '/')} ({link.Name}): the hub reads only objects inside the repository";
        }

        // files git reads by name, each checked like the working file
        foreach (var name in GitFiles)
            if (GitFileProblem(root, rootFinal, name) is { } problem)
                return problem;
        if (File.Exists(Path.Join(dotGit, "commondir")))
            return
                $"the repository {root} shares another directory's refs (.git/commondir): the hub reads only a repository whose .git is its own";
        if (Path.Exists(Path.Join(dotGit, "objects", "info", "alternates")))
            return
                $"the repository {root} borrows the objects of other directories (.git/objects/info/alternates): the hub reads only objects inside the repository";
        return null;
    }

    /// <summary>
    /// Why git may not read this .git file. A config with any [include is refused, even inside a value: git reads the
    /// named file at its start, before any option.
    /// </summary>
    private static string? GitFileProblem(string root, string rootFinal, string name)
    {
        using var opened = OpenAsItself(Path.Join(root, ".git", name), true);
        if (opened is null)
            return null;
        var shown = name.Replace('\\', '/');
        if (opened.Link || opened.Names > 1 || opened.Handle is not { } handle || FinalPath(handle) is not { } final
            || !SamePath(final, Path.Join(rootFinal, ".git", name)))
            return
                $"the repository {root} has a .git/{shown} that is a link or has another name: the hub reads only files of the repository's own";
        if (name is not ("config" or "config.worktree"))
            return null;
        var length = RandomAccess.GetLength(handle);
        if (length > SourceHistoryLimits.MaxFileBytes)
            return
                $"the repository {root} has a .git/{shown} over {SourceHistoryLimits.MaxFileBytes} bytes: the hub does not read it";
        return HasInclude(ReadAll(handle, length, CancellationToken.None))
            ? $"the repository {root} includes another config file ([include] or [includeIf] in .git/{shown}): git would read it at its start"
            : null;
    }

    private static bool HasInclude(ReadOnlySpan<byte> config)
    {
        var include = "include"u8;
        for (var at = config.IndexOf((byte)'['); at >= 0; at = config.IndexOf((byte)'['))
        {
            config = config[(at + 1)..];
            if (config.Length >= include.Length && Ascii.EqualsIgnoreCase(config[..include.Length], include))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The deepest repository holding filePath and the relative path; null when none, or for a device path.
    /// </summary>
    private static (string Root, string Relative)? Locate(string filePath, IReadOnlyCollection<string> repositories)
    {
        if (!Full(filePath, out var full))
            return null;
        (string Root, string Relative)? best = null;
        foreach (var repository in repositories)
        {
            if (!Full(repository, out var root))
                continue;
            root = Path.TrimEndingDirectorySeparator(root);
            var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            if (full.Length <= prefix.Length || !full.StartsWith(prefix, PathComparison))
                continue;
            var relative = full[prefix.Length..].Replace('\\', '/');
            if (relative.Split('/').Any(s => s is "" or "." or ".."))
                continue;
            if (best is null || root.Length > best.Value.Root.Length)
                best = (root, relative);
        }

        return best;
    }

    /// <summary>
    /// Walks by listed names (a short 8.3 name matches nothing). Null when a segment is a link or .git, or the path
    /// ends at a directory.
    /// </summary>
    private static (string Relative, string? File)? Walk(string root, string relative)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var segments = relative.Split('/');
        if (segments.Any(s => comparer.Equals(s, ".git")))
            return null;
        var listed = new List<string>();
        var at = new DirectoryInfo(root);
        for (var i = 0; i < segments.Length; i++)
        {
            var entry = at.EnumerateFileSystemInfos("*",
                    new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
                .FirstOrDefault(e => comparer.Equals(e.Name, segments[i]));
            if (entry is null)
                return (string.Join('/', listed.Concat(segments[i..])), null);
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || entry.LinkTarget is not null ||
                comparer.Equals(entry.Name, ".git"))
                return null;
            listed.Add(entry.Name);
            if (i == segments.Length - 1)
                return entry is FileInfo file ? (string.Join('/', listed), file.FullName) : null;
            if (entry is not DirectoryInfo directory)
                return (string.Join('/', listed.Concat(segments[(i + 1)..])), null);
            at = directory;
        }

        return null;
    }

    private static bool Full(string? path, out string full)
    {
        full = "";
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)
                                            || path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                                            path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return false;
        try
        {
            full = Path.GetFullPath(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool SamePath(string a, string b)
    {
        return string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            PathComparison);
    }

    /// <summary>Where an open handle leads with every link resolved; null when unknown.</summary>
    private static string? FinalPath(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsWindows())
            return new FileInfo("/proc/self/fd/" +
                                handle.DangerousGetHandle().ToInt64().ToString(CultureInfo.InvariantCulture))
                .LinkTarget;
        var buffer = new char[260];
        while (true)
        {
            var length = NativeMethods.GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
            if (length == 0)
                throw new IOException("the hub cannot tell where an open file leads: "
                                      + new Win32Exception(Marshal.GetLastPInvokeError()).Message);
            if (length < buffer.Length)
            {
                var final = new string(buffer, 0, (int)length);
                return final.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + final[8..]
                    : final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..]
                    : final;
            }

            buffer = new char[length]; // too small: length is the size needed
        }
    }

    private async Task<GitLines> RunAsync(string root, string[] args, CancellationToken ct)
    {
        var result = await _git.RunLinesAsync(root, [.. InRepository, .. args], SourceHistoryLimits.MaxReadLines,
                SourceHistoryLimits.MaxLineChars, ct)
            .ConfigureAwait(false);
        if (!result.Stopped && result.Code != 0)
            throw _git.Failed(root, result.Code, result.Error);
        return result;
    }

    private static SourceCommit? Commit(string line)
    {
        var parts = line.Split('\x1f', 4);
        return parts.Length == 4 && FullHash().IsMatch(parts[0])
                                 && DateTimeOffset.TryParse(parts[2], CultureInfo.InvariantCulture, DateTimeStyles.None,
                                     out var at)
            ? new SourceCommit(parts[0], parts[1], at, parts[3])
            : null;
    }

    private static string Iso(DateTimeOffset at)
    {
        return at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture);
    }

    // Over: larger than MaxFileBytes, not read; Refused: why it is not read at all
    private sealed record Working(byte[] Bytes, bool Over, string? Refused)
    {
        public static Working None { get; } = new([], false, null);
    }

    private sealed record Opened(SafeFileHandle? Handle, bool Link, uint Names) : IDisposable
    {
        public void Dispose()
        {
            Handle?.Dispose();
        }
    }

    /// <summary>
    /// On Windows each folder is opened as itself and held, so it and those above cannot be renamed or deleted;
    /// elsewhere the look is a point in time.
    /// </summary>
    private sealed class HeldFolders : IDisposable
    {
        private readonly List<SafeFileHandle> _handles = [];

        public void Dispose()
        {
            foreach (var handle in _handles)
                handle.Dispose();
        }

        public (bool Link, bool Folder, string Final)? Open(string path)
        {
            if (!OperatingSystem.IsWindows())
                return Look(path);
            var handle = NativeMethods.CreateFile(path, NativeMethods.ListDirectory | NativeMethods.ReadAttributes,
                NativeMethods.ShareRead | NativeMethods.ShareWrite, IntPtr.Zero, NativeMethods.OpenExisting,
                NativeMethods.BackupSemantics | AsItself, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                if (error is NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound)
                    return null;
                throw new IOException($"the hub cannot open {path}: {new Win32Exception(error).Message}");
            }

            _handles.Add(handle);
            var attributes = File.GetAttributes(handle);
            return (attributes.HasFlag(FileAttributes.ReparsePoint), attributes.HasFlag(FileAttributes.Directory),
                FinalPath(handle) ?? "");
        }

        // not Windows: a symbolic link is not followed
        private static (bool Link, bool Folder, string Final)? Look(string path)
        {
            var entry = new DirectoryInfo(path);
            if (entry.LinkTarget is not null)
                return (true, false, path);
            if (!entry.Exists)
                return File.Exists(path) ? (false, false, path) : null;
            var resolved = Path.GetPathRoot(path) ?? "";
            foreach (var part in path[resolved.Length..]
                         .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                var next = Path.Join(resolved, part);
                resolved = new DirectoryInfo(next).ResolveLinkTarget(true)?.FullName ?? next;
            }

            return (false, true, resolved);
        }
    }

    private static class NativeMethods
    {
        public const uint ListDirectory = 0x1, ReadAttributes = 0x80, GenericRead = 0x80000000;
        public const uint ShareRead = 0x1, ShareWrite = 0x2, ShareDelete = 0x4, OpenExisting = 3;

        public const uint BackupSemantics = 0x02000000,
            OpenReparsePoint = 0x00200000,
            SqosPresent = 0x00100000,
            SecurityAnonymous = 0;

        public const int ErrorFileNotFound = 2, ErrorPathNotFound = 3;

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true,
            ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
            uint disposition, uint flags,
            IntPtr template);

        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode,
            SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length,
            uint flags);

        [StructLayout(LayoutKind.Sequential)]
        public struct FileInformation
        {
            public uint Attributes;
            public FILETIME CreationTime, LastAccessTime, LastWriteTime;
            public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
        }
    }
}