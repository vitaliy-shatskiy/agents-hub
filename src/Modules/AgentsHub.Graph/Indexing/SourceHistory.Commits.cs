using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AgentsHub.Graph.Indexing;

/// <summary>
/// Lists commits from the repository's objects only (no working tree), keeping regular files of HEAD's tree. A rename
/// counts for its new path; what git prints is checked, not trusted.
/// </summary>
public sealed partial class SourceHistory : ICommitHistory
{
    /// <summary>The line cap of the HEAD tree listing; a test lowers it.</summary>
    internal int TreeLines { get; init; } = CommitHistoryLimits.MaxLines;

    public async Task<RepositoryCommits> CommitDaysAsync(string repository, DateTimeOffset since,
        IReadOnlyCollection<string> repositories, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(repositories);

        RepositoryCommits Refused(string problem)
        {
            return new RepositoryCommits(repository, since, [], false, 0, problem);
        }

        if (!Full(repository, out var full) || !repositories.Any(r => Full(r, out var known) && SamePath(known, full)))
            return Refused($"not a repository the hub knows: {repository}");
        var root = Path.TrimEndingDirectorySeparator(full);
        if (await _git.StartAsync(ct).ConfigureAwait(false) is { } unusable)
            return Refused(unusable);
        using var held = new HeldFolders();
        if (CheckRepository(root, held) is { } refused)
            return Refused(refused);

        try
        {
            if (await SetsWorktreeAsync(root, ct).ConfigureAwait(false))
                return Refused(
                    $"the repository {root} sets core.worktree: the hub reads only a working tree inside the repository");
            var log = await _git.RunLinesAsync(root,
                [
                    .. InRepository, "-c", "core.quotePath=false", "log", "--no-color", "--no-merges", "-M",
                    "--name-status", "--format=%x1e%cI", $"--since={Iso(since)}"
                ],
                CommitHistoryLimits.MaxLines, CommitHistoryLimits.MaxLineChars, ct).ConfigureAwait(false);
            if (!log.Stopped && log.Code != 0)
                throw _git.Failed(root, log.Code, log.Error);
            var (files, unreadable) = CommitFiles(log.Lines, since);
            // only files of HEAD's tree: a row for a deleted file or gitlink would make a file node of it
            var tree = await _git.RunLinesAsync(root,
                [.. InRepository, "-c", "core.quotePath=false", "ls-tree", "-r", "HEAD"],
                TreeLines, CommitHistoryLimits.MaxLineChars, ct).ConfigureAwait(false);
            if (!tree.Stopped && tree.Code != 0)
                throw _git.Failed(root, tree.Code, tree.Error);
            return new RepositoryCommits(root, since, OfTree(files, tree.Lines, tree.Stopped), log.Stopped, unreadable,
                null, tree.Stopped);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or Win32Exception or IOException
                                       or UnauthorizedAccessException)
        {
            ct.ThrowIfCancellationRequested();
            return Refused(ex is InvalidOperationException or TimeoutException ? ex.Message : _git.Unread(root, ex));
        }
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:Z|[+-]\d\d:\d\d)\z", RegexOptions.None, 1000)]
    private static partial Regex StrictIso();

    /// <summary>A listing cut at the line cap filters nothing, or every file past the cap would be dropped.</summary>
    internal static IReadOnlyList<FileCommits> OfTree(IReadOnlyList<FileCommits> files, IReadOnlyList<string> tree,
        bool stopped)
    {
        if (stopped)
            return files;
        var inTree = TreeFiles(tree);
        return [.. files.Where(f => inTree.Contains(f.Path))];
    }

    /// <summary>Regular files of a git ls-tree -r listing: never a gitlink or a symbolic link.</summary>
    internal static HashSet<string> TreeFiles(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab > 0 && line[..tab].Split(' ') is ["100644" or "100755", "blob", _])
                files.Add(line[(tab + 1)..]);
        }

        return files;
    }

    /// <summary>
    ///     The committer date a \x1e line opens a commit with; null when not strict or before the window.
    /// </summary>
    private static DateTimeOffset? CommitAt(string line, DateTimeOffset since)
    {
        var text = line[1..].Trim();
        return StrictIso().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                                             DateTimeStyles.None, out var parsed)
                                         && parsed >= since
            ? parsed
            : null;
    }

    /// <summary>The path a status line names (a rename's new path); null for another line.</summary>
    private static string? StatusPath(string line)
    {
        var parts = line.Split('\t');
        return parts.Length < 2 || parts[0].Length == 0 || !char.IsAsciiLetterUpper(parts[0][0]) ? null : parts[^1];
    }

    private static bool Readable(string path)
    {
        return path.Length > 0 && path[0] != '"' && !path.Split('/').Any(s => s is "" or "." or "..");
    }

    /// <summary>A \x1e line opens a commit; each status line under it names a file of it.</summary>
    internal static (IReadOnlyList<FileCommits> Files, int Unreadable) CommitFiles(IReadOnlyList<string> lines,
        DateTimeOffset since)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var byFile = new Dictionary<string, (DateTimeOffset Last, SortedSet<DateOnly> Days)>(StringComparer.Ordinal);
        DateTimeOffset? at = null;
        var unreadable = 0;
        foreach (var line in lines)
        {
            if (line.StartsWith('\x1e', StringComparison.Ordinal))
            {
                at = CommitAt(line, since);
                continue;
            }

            if (at is not { } when || StatusPath(line) is not { } path)
                continue;
            if (!Readable(path))
            {
                unreadable++;
                continue;
            }

            // the committer date's day in the commit's own offset, never the author date or the UTC day
            var day = DateOnly.FromDateTime(when.DateTime);
            if (byFile.TryGetValue(path, out var seen))
            {
                seen.Days.Add(day);
                if (when > seen.Last)
                    byFile[path] = (when, seen.Days);
            }
            else
            {
                byFile[path] = (when, [day]);
            }
        }

        return (
        [
            .. byFile.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f =>
                new FileCommits(f.Key, f.Value.Last.ToUniversalTime(), [.. f.Value.Days]))
        ], unreadable);
    }
}