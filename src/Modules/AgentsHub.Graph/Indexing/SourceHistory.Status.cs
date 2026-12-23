using System.ComponentModel;

namespace AgentsHub.Graph.Indexing;

/// <summary>
///     Per repository, the usual checks and then HEAD read from objects; nothing of the working tree is read.
/// </summary>
public sealed partial class SourceHistory : IGitStatus
{
    public async Task<GitStatusReport> ReadAsync(IReadOnlyCollection<string> repositories, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(repositories);
        if (await _git.StartAsync(ct).ConfigureAwait(false) is { } unusable)
            return new GitStatusReport(unusable, []);
        var heads = new List<RepositoryHead>(repositories.Count);
        foreach (var repository in repositories)
            heads.Add(await HeadAsync(repository, ct).ConfigureAwait(false));
        return new GitStatusReport(null, heads);
    }

    private async Task<RepositoryHead> HeadAsync(string repository, CancellationToken ct)
    {
        if (!Full(repository, out var full))
            return new RepositoryHead(repository, null, $"not a full path: {repository}");
        var root = Path.TrimEndingDirectorySeparator(full);
        using var held = new HeldFolders();
        if (CheckRepository(root, held) is { } refused)
            return new RepositoryHead(root, null, refused);
        try
        {
            if (await SetsWorktreeAsync(root, ct).ConfigureAwait(false))
                return new RepositoryHead(root, null,
                    $"the repository {root} sets core.worktree: the hub reads only a working tree inside the repository");
            var head = await _git.RunLinesAsync(root,
                    [.. InRepository, "rev-parse", "--verify", "--quiet", "HEAD^{commit}"], 2, 200, ct)
                .ConfigureAwait(false);
            if (head.Code == 0 && head.Lines is [var hash] && FullHash().IsMatch(hash))
                return new RepositoryHead(root, hash, null);
            // --verify --quiet exits 1, silent, when HEAD names a branch with no commit yet
            if (head.Code == 1 && head.Lines.Count == 0)
                return new RepositoryHead(root, null, null);
            _git.Log(root, $"rev-parse HEAD: exit {head.Code}: {head.Error}");
            return new RepositoryHead(root, null,
                $"{GitProcess.Unreadable(root)} (git exit code {GitProcess.ExitCodeText(head.Code)})");
        }
        catch (Win32Exception ex)
        {
            // git could not be started: the system's code, never its message
            return new RepositoryHead(root, null, $"{_git.Unread(root, ex)} (system error {ex.NativeErrorCode})");
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException
                                       or UnauthorizedAccessException)
        {
            ct.ThrowIfCancellationRequested();
            return new RepositoryHead(root, null,
                ex is InvalidOperationException or TimeoutException ? ex.Message : _git.Unread(root, ex));
        }
    }

    // why the hub does not read root, null when it does; held keeps the folders open for the call
    private string? CheckRepository(string root, HeldFolders held)
    {
        try
        {
            var (refusedRoot, rootFinal) = RootProblem(root, held);
            return refusedRoot ?? RepositoryProblem(root, rootFinal, held);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _git.Log(root, ex.Message);
            return $"the hub cannot check the repository {root}";
        }
    }
}
