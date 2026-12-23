using System.ComponentModel;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Graph.Indexing;

/// <summary>
/// Local object and ref lookups with fixed arguments, run through GitProcess and its restrictions: no network,
/// no hooks, filters or external commands, and no file content is read. The repository's .git is named, so a
/// repository further up never answers. What git says goes to the hub's log, never to a caller.
/// ExistsAsync and RefExistsAsync throw where StatesAsync answers "unknown".
/// </summary>
public sealed partial class GitCommitProbe : ICommitProbe, IGitRefs, ICommitStates
{
    private readonly GitProcess _git;

    /// <param name="options">The configured git.</param>
    /// <param name="log">The hub's log, the only place what git said is written.</param>
    public GitCommitProbe(GitOptions options, ILogger<GitCommitProbe>? log = null)
        : this(new GitProcess(options ?? throw new ArgumentNullException(nameof(options)), log: log))
    {
    }

    /// <param name="git">The git runner (a test builds one in a container of its own).</param>
    public GitCommitProbe(GitProcess git)
    {
        ArgumentNullException.ThrowIfNull(git);
        _git = git;
    }

    public static TimeSpan Timeout => GitProcess.Timeout;

    /// <summary>Why no git is started; null when the configured git is usable.</summary>
    public Task<string?> ProblemAsync(CancellationToken ct)
    {
        return _git.StartAsync(ct);
    }

    public async Task<bool> ExistsAsync(string repoPath, string hash, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(repoPath);
        ArgumentNullException.ThrowIfNull(hash);
        if (!Hash().IsMatch(hash))
            throw new ArgumentException($"'{hash}' is not a lower-case commit hash", nameof(hash));
        return await VerifyAsync(repoPath, hash, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SourceProbe>> StatesAsync(string repoPath, IReadOnlyList<string> hashes,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(repoPath);
        ArgumentNullException.ThrowIfNull(hashes);
        var result = new SourceProbe[hashes.Count];
        var asked = new List<int>();
        for (var i = 0; i < hashes.Count; i++)
            if (Hash().IsMatch(hashes[i] ?? ""))
                asked.Add(i);
            else
                result[i] = SourceProbe.Unknown($"'{hashes[i]}' is not a lower-case commit hash");
        if (asked.Count == 0)
            return result;
        string[] lines;
        try
        {
            var (code, output, error) = await RunAsync(repoPath, ["cat-file", "--batch-check"],
                string.Concat(asked.Select(i => hashes[i] + "^{commit}\n")), ct).ConfigureAwait(false);
            if (code != 0)
                throw _git.Failed(repoPath, code, error);
            lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or Win32Exception or IOException)
        {
            // the hub's own sentences pass; a system exception's message is logged, not shown
            var why = ex is InvalidOperationException or TimeoutException ? ex.Message : _git.Unread(repoPath, ex);
            foreach (var i in asked)
                result[i] = SourceProbe.Unknown(why, true);
            return result;
        }

        for (var k = 0; k < asked.Count; k++)
        {
            var line = k < lines.Length ? lines[k].TrimEnd('\r') : "";
            var parts = line.Split(' ');
            result[asked[k]] = line.EndsWith(" missing", StringComparison.Ordinal) ? SourceProbe.Gone
                : parts.Length == 3 && parts[1] == "commit" ? SourceProbe.Present(hashes[asked[k]])
                : SourceProbe.Unknown(line.EndsWith(" ambiguous", StringComparison.Ordinal)
                    ? "the short hash is ambiguous"
                    : Unread(repoPath, line));
        }

        return result;
    }

    public async Task<bool> RefExistsAsync(string repoPath, string gitRef, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(repoPath);
        ArgumentNullException.ThrowIfNull(gitRef);
        if (!RefName().IsMatch(gitRef))
            throw new ArgumentException($"'{gitRef}' is not a ref name", nameof(gitRef));
        return await VerifyAsync(repoPath, gitRef, ct).ConfigureAwait(false);
    }

    /// <summary>SHA-1 or SHA-256 object names, abbreviated to at least 7.</summary>
    [GeneratedRegex(@"^[0-9a-f]{7,64}\z")]
    private static partial Regex Hash();

    // a ref name git accepts and no option can hide in
    [GeneratedRegex(@"^(?!-)(?!.*\.\.)(?!.*@\{)[^\s~^:?*\[\\\x00-\x1f\x7f]{1,200}(?<![./])\z")]
    private static partial Regex RefName();

    private string Unread(string repoPath, string line)
    {
        _git.Log(repoPath, $"cat-file answered: {line}");
        return "git gave an answer the hub does not read";
    }

    /// <summary>True on exit 0, false on exit 1, else throws.</summary>
    private async Task<bool> VerifyAsync(string repoPath, string name, CancellationToken ct)
    {
        var (code, _, error) =
            await RunAsync(repoPath, ["rev-parse", "--verify", "--quiet", name + "^{commit}"], null, ct)
                .ConfigureAwait(false);
        return code switch
        {
            0 => true,
            1 => false,
            _ => throw _git.Failed(repoPath, code, error)
        };
    }

    private Task<(int Code, string Output, string Error)> RunAsync(string repoPath, string[] args, string? input,
        CancellationToken ct)
    {
        return _git.RunAsync(repoPath, args, input, ct);
    }
}