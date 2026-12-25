using System.Text;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>Passes every question to the real git and keeps its answer by command, in the order asked.</summary>
/// <remarks>Pattern: Decorator.</remarks>
internal sealed class ListeningGit(IGitRunner git) : IGitRunner
{
    public Dictionary<string, RecordedAnswer> Heard { get; } = new(StringComparer.Ordinal);

    public Task<string?> StartAsync(CancellationToken ct)
    {
        return git.StartAsync(ct);
    }

    public string NewScratch()
    {
        return git.NewScratch();
    }

    public async Task<GitLines> RunLinesAsync(string repoPath, IReadOnlyList<string> args, int maxLines,
        int maxLineChars, CancellationToken ct)
    {
        return Keep(args, await git.RunLinesAsync(repoPath, args, maxLines, maxLineChars, ct));
    }

    public async Task<GitLines> RunInScratchAsync(string scratch, IReadOnlyList<string> args, int maxLines,
        int maxLineChars, CancellationToken ct, string? about = null)
    {
        return Keep(args, await git.RunInScratchAsync(scratch, args, maxLines, maxLineChars, ct, about));
    }

    public async Task<(int Code, byte[] Output, bool Over, string Error)> RunBytesAsync(string repoPath,
        IReadOnlyList<string> args, int maxBytes, CancellationToken ct)
    {
        var answer = await git.RunBytesAsync(repoPath, args, maxBytes, ct);
        Heard[RecordedGit.CommandOf(args)] = new RecordedAnswer(Encoding.UTF8.GetString(answer.Output), answer.Code, answer.Error);
        return answer;
    }

    public void Log(string where, string detail)
    {
        git.Log(where, detail);
    }

    private GitLines Keep(IReadOnlyList<string> args, GitLines answer)
    {
        Heard[RecordedGit.CommandOf(args)] =
            new RecordedAnswer(string.Concat(answer.Lines.Select(l => l + "\n")), answer.Code, answer.Error);
        return answer;
    }
}
