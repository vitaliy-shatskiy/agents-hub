using System.Text;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>
/// git without git: each question gets the output recorded for its command, read through GitProcess's own line reader, so
/// the caps cut it as they cut git's. A command with no recorded answer fails the test by name.
/// </summary>
internal sealed class RecordedGit(string scratchRoot) : IGitRunner
{
    private const string DiffOfCopies = "diff --no-index";
    private const string Config = "config", WorktreeConfig = "config.worktree";

    private static readonly string[] Commands = ["log", "rev-list", "rev-parse", Config, "cat-file", "diff", "ls-tree"];

    private readonly List<string> _asked = [];
    private readonly List<string> _logged = [];

    /// <summary>Why git is not usable; null when it is.</summary>
    public string? Problem { get; init; }

    /// <summary>The answers by <see cref="CommandOf" />. A repository's two config files set nothing unless an answer is given.</summary>
    public Dictionary<string, RecordedAnswer> Answers { get; } = new(StringComparer.Ordinal)
    { [Config] = new RecordedAnswer("", 1), [WorktreeConfig] = new RecordedAnswer("", 1) };

    /// <summary>Every question in order, its arguments joined with a space; empty = git was never started for a call.</summary>
    public IReadOnlyList<string> Asked => _asked;

    /// <summary>What went to the hub's log.</summary>
    public IReadOnlyList<string> Logged => _logged;

    public Task<string?> StartAsync(CancellationToken ct)
    {
        return Task.FromResult(Problem);
    }

    public string NewScratch()
    {
        return Directory.CreateDirectory(Path.Combine(scratchRoot, Guid.NewGuid().ToString("N"))).FullName;
    }

    public async Task<GitLines> RunLinesAsync(string repoPath, IReadOnlyList<string> args, int maxLines,
        int maxLineChars, CancellationToken ct)
    {
        var answer = Answer(args);
        using var output = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(answer.Output)));
        var (lines, stopped) = await GitProcess.ReadLinesAsync(output, maxLines, maxLineChars, ct);
        return new GitLines(stopped ? 0 : answer.Code, lines, stopped, answer.Error);
    }

    public Task<GitLines> RunInScratchAsync(string scratch, IReadOnlyList<string> args, int maxLines, int maxLineChars,
        CancellationToken ct, string? about = null)
    {
        return RunLinesAsync(scratch, args, maxLines, maxLineChars, ct);
    }

    public Task<(int Code, byte[] Output, bool Over, string Error)> RunBytesAsync(string repoPath,
        IReadOnlyList<string> args, int maxBytes, CancellationToken ct)
    {
        var answer = Answer(args);
        var output = Encoding.UTF8.GetBytes(answer.Output);
        return Task.FromResult(output.Length > maxBytes
            ? (0, output[..maxBytes], true, answer.Error)
            : (answer.Code, output, false, answer.Error));
    }

    public void Log(string where, string detail)
    {
        _logged.Add(detail);
    }

    /// <summary>
    /// The key of <see cref="Answers" /> a question belongs to: the command (<c>log</c>, <c>diff</c>,
    /// <c>diff --no-index</c> ...), or the name of the config file asked, each of which has an answer of its own.
    /// </summary>
    public static string CommandOf(IReadOnlyList<string> args)
    {
        if (args.SkipWhile(a => a is not "--file").ElementAtOrDefault(1) is { } file)
            return Path.GetFileName(file);
        return args.Contains("--no-index", StringComparer.Ordinal)
            ? DiffOfCopies
            : args.First(a => Commands.Contains(a, StringComparer.Ordinal));
    }

    private RecordedAnswer Answer(IReadOnlyList<string> args)
    {
        _asked.Add(string.Join(' ', args));
        return Answers.TryGetValue(CommandOf(args), out var answer)
            ? answer
            : throw new NotSupportedException($"no recorded answer for git {string.Join(' ', args)}");
    }
}
