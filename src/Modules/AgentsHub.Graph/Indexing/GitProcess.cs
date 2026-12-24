using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using AgentsHub.Storage;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Graph.Indexing;

/// <summary>
/// Runs the configured git with fixed arguments: the one place these modules start a process. git is named by full
/// path, never looked up, and on Windows always runs in an AppContainer with no fallback outside it. The environment
/// is cut down, system and global config, transports, hooks, fsmonitor and mailmap are off, so it never touches the
/// network or runs repository code. git's own error text goes to the hub's log only; a caller gets the hub's sentence.
/// </summary>
public sealed partial class GitProcess
{
    /// <summary>Error output kept per call; the rest is read and dropped.</summary>
    public const int MaxErrorChars = 64 * 1024;

    /// <summary>How much of a failed call's first error line is logged.</summary>
    public const int MaxLoggedChars = 200;

    /// <summary>The one container every git of the hub runs in on Windows.</summary>
    public const string ContainerName = "AgentsHub.Git";

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>The oldest git started: GIT_NO_LAZY_FETCH came with 2.45.</summary>
    public static readonly Version MinimumVersion = new(2, 45);

    /// <summary>What git gets of the hub's environment; everything else is dropped.</summary>
    private static readonly string[] KeptEnvironment =
    [
        "SystemRoot", "windir", "SystemDrive", "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA",
        "TEMP", "TMP", "USERNAME",
        "USER"
    ];

    /// <summary>Every transport, each set to never over a repository's own setting.</summary>
    private static readonly string[] Protocols = ["ext", "fd", "file", "ftp", "ftps", "git", "http", "https", "ssh"];

    private static readonly string NullDevice = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly Action<ILogger, string, string, Exception?> LogDetail =
        LoggerMessage.Define<string, string>(LogLevel.Warning, new EventId(1, "GitDetail"),
            "git, {Repository}: {Detail}");

    private readonly object? _container; // a GitContainer (Windows)

    private readonly string? _git;
    private readonly ILogger? _log;
    private readonly string? _scratchRoot;
    private readonly SharedBuild<string?> _start;
    private readonly TimeSpan _timeout;
    private string? _problem; // why no git is started, once known
    private int _starts;
    private volatile bool _usable; // the start-up checks passed

    /// <summary>The hub's git runner, in the hub's container.</summary>
    /// <param name="options">The configured git.</param>
    /// <param name="timeout">How long one call may take; Timeout when null.</param>
    /// <param name="log">The hub's log, the only place what git said is written.</param>
    public GitProcess(GitOptions options, TimeSpan? timeout = null, ILogger? log = null)
        : this(options, ContainerName, timeout, log)
    {
    }

    /// <summary>A git runner in the named container.</summary>
    /// <param name="options">The configured git.</param>
    /// <param name="container">The container's name; a test names its own.</param>
    /// <param name="timeout">How long one call may take; Timeout when null.</param>
    /// <param name="log">The hub's log.</param>
    /// <param name="grantScratch">Test seam: false withholds the scratch grant, so the self-check must fail.</param>
    internal GitProcess(GitOptions options, string container, TimeSpan? timeout = null, ILogger? log = null,
        bool grantScratch = true)
    {
        ArgumentNullException.ThrowIfNull(options);
        _log = log;
        _timeout = timeout ?? Timeout;
        var problem = options.Problem();
        if (problem is null)
        {
            _git = options.Path;
            _scratchRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.ScratchRoot!));
            // both checks run inside the container at the start
            if (OperatingSystem.IsWindows())
                (_container, problem) = Contain(container, grantScratch);
            if (problem is not null)
                (_git, _scratchRoot, _container) = (null, null, null);
        }

        _problem = problem;
        _start = new SharedBuild<string?>(_ => CheckAsync(problem));
    }

    /// <summary>Test seam: awaited with git's process id while git runs, before stdin is fed.</summary>
    internal Func<int, CancellationToken, Task>? WhileRunning { get; init; }

    /// <summary>Test seam: how long one start-up call may take.</summary>
    internal TimeSpan StartupTimeout { get; set; } = Timeout;

    /// <summary>Processes started for calls, a test seam; start-up checks are not counted.</summary>
    public int Starts => Volatile.Read(ref _starts);

    /// <summary>
    /// Runs the start-up checks once: why no git is started, or null. ct ends this caller's wait, never the shared
    /// check.
    /// </summary>
    public async Task<string?> StartAsync(CancellationToken ct)
    {
        try
        {
            return await _start.GetAsync(ct).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            // a timed-out check is this ask's answer only: the next ask checks again
            return ex.Message;
        }
    }

    /// <summary>
    ///     A new scratch folder the caller removes; throws when git is unusable or the scratch root is a link.
    /// </summary>
    public string NewScratch()
    {
        ThrowUnlessUsable();
        return MakeScratch();
    }

    private string MakeScratch()
    {
        if (_scratchRoot is null)
            throw new InvalidOperationException(Volatile.Read(ref _problem));
        try
        {
            return Directory.CreateDirectory(Path.Combine(ScratchRoot(), Guid.NewGuid().ToString("N"))).FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log(_scratchRoot, ex.Message);
            throw new InvalidOperationException($"git gets no scratch folder in {_scratchRoot}", ex);
        }
    }

    /// <summary>The scratch root, made when missing; never a link or junction.</summary>
    private string ScratchRoot()
    {
        var root = Directory.CreateDirectory(_scratchRoot!);
        if (root.Attributes.HasFlag(FileAttributes.ReparsePoint) || root.LinkTarget is not null)
            throw new InvalidOperationException(
                $"the git scratch folder {_scratchRoot} is a link or junction: git runs only in a folder of the hub's own");
        return root.FullName;
    }

    /// <summary>Writes what git or the system said to the hub's log only, first line, capped.</summary>
    internal void Log(string where, string detail)
    {
        if (_log is null)
            return;
        var first = detail.Split('\n', 2)[0].Trim();
        LogDetail(_log, where, first.Length > MaxLoggedChars ? first[..MaxLoggedChars] : first, null);
    }

    /// <summary>The one sentence a caller gets for an unreadable repository, never git's words.</summary>
    public static string Unreadable(string repoPath)
    {
        return $"git could not read the repository {repoPath}";
    }

    /// <summary>Logs what git said; the exception carries Unreadable only.</summary>
    public InvalidOperationException Failed(string repoPath, int code, string error)
    {
        ArgumentNullException.ThrowIfNull(repoPath);
        ArgumentNullException.ThrowIfNull(error);
        Log(repoPath, $"exit {code}: {error}");
        return new InvalidOperationException(Unreadable(repoPath));
    }

    /// <summary>Logs a system exception and tells it as Unreadable.</summary>
    public string Unread(string repoPath, Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        Log(repoPath, ex.Message);
        return Unreadable(repoPath);
    }

    /// <summary>Removes a scratch folder; one that cannot be removed stays, with a warning.</summary>
    public static void Remove(string scratch)
    {
        ArgumentNullException.ThrowIfNull(scratch);
        try
        {
            Directory.Delete(scratch, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"git: the scratch folder {scratch} stays: {ex.Message}");
        }
    }

    /// <summary>
    /// Runs git and reads all of its output. Throws InvalidOperationException when nothing can start,
    /// TimeoutException on a timeout.
    /// </summary>
    public async Task<(int Code, string Output, string Error)> RunAsync(string repoPath, IReadOnlyList<string> args,
        string? input, CancellationToken ct)
    {
        await StartedAsync(ct).ConfigureAwait(false);
        using var git = Start(repoPath, args, false, false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var stop =
            timeout.Token.UnsafeRegister(static run => ((GitRun)run!).Kill(),
                git); // a timeout or cancellation ends the tree
        timeout.CancelAfter(_timeout);
        try
        {
            // read both streams while git is fed, so a full pipe never blocks it
            var output = git.Output.ReadToEndAsync(timeout.Token);
            var errors = ReadCappedAsync(git.Error, MaxErrorChars, timeout.Token);
            if (WhileRunning is { } whileRunning)
                await whileRunning(git.Id, timeout.Token).ConfigureAwait(false);
            if (input is not null)
                await git.Input.WriteAsync(input.AsMemory(), timeout.Token).ConfigureAwait(false);
            git.Input.Close();
            await git.WaitAsync(timeout.Token).ConfigureAwait(false);
            return (git.ExitCode, await output.ConfigureAwait(false), await errors.ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            throw Stopped(git, repoPath, ex, ct);
        }
    }

    /// <summary>
    ///     Reads at most maxLines lines, each cut at maxLineChars; more output stops git and sets Stopped.
    /// </summary>
    public Task<GitLines> RunLinesAsync(string repoPath, IReadOnlyList<string> args, int maxLines, int maxLineChars,
        CancellationToken ct)
    {
        return ReadLinesOfAsync(repoPath, args, maxLines, maxLineChars, false, ct);
    }

    /// <summary>RunLinesAsync outside any repository, in a NewScratch folder.</summary>
    /// <param name="about">What a failure sentence names; the scratch folder when null.</param>
    public Task<GitLines> RunInScratchAsync(string scratch, IReadOnlyList<string> args, int maxLines, int maxLineChars,
        CancellationToken ct,
        string? about = null)
    {
        return ReadLinesOfAsync(scratch, args, maxLines, maxLineChars, true, ct, about);
    }

    private async Task<GitLines> ReadLinesOfAsync(string repoPath, IReadOnlyList<string> args, int maxLines,
        int maxLineChars, bool outsideRepository,
        CancellationToken ct, string? about = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLines);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineChars);
        await StartedAsync(ct).ConfigureAwait(false);
        using var git = Start(repoPath, args, true, outsideRepository);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var stop = timeout.Token.UnsafeRegister(static run => ((GitRun)run!).Kill(), git);
        timeout.CancelAfter(_timeout);
        try
        {
            var errors = ReadCappedAsync(git.Error, MaxErrorChars, timeout.Token);
            git.Input.Close();
            var (lines, stopped) = await ReadLinesAsync(git.Output, maxLines, maxLineChars, timeout.Token)
                .ConfigureAwait(false);
            if (stopped)
                git.Kill(); // more than the cap: the rest is never read
            await git.WaitAsync(timeout.Token).ConfigureAwait(false);
            var error = await errors.ConfigureAwait(false);
            return new GitLines(stopped ? 0 : git.ExitCode, lines, stopped, error);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            throw Stopped(git, about ?? repoPath, ex, ct);
        }
    }

    /// <summary>
    ///     Reads output as bytes, at most maxBytes; Over true means git was stopped and the bytes are incomplete.
    /// </summary>
    public async Task<(int Code, byte[] Output, bool Over, string Error)> RunBytesAsync(string repoPath,
        IReadOnlyList<string> args, int maxBytes,
        CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        await StartedAsync(ct).ConfigureAwait(false);
        using var git = Start(repoPath, args, true, false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var stop = timeout.Token.UnsafeRegister(static run => ((GitRun)run!).Kill(), git);
        timeout.CancelAfter(_timeout);
        try
        {
            var errors = ReadCappedAsync(git.Error, MaxErrorChars, timeout.Token);
            git.Input.Close();
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            var over = false;
            var stream = git.Output.BaseStream;
            while (true)
            {
                var read = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (read == 0)
                    break;
                if (output.Length + read > maxBytes)
                {
                    over = true;
                    git.Kill();
                    break;
                }

                output.Write(buffer.AsSpan(0, read));
            }

            await git.WaitAsync(timeout.Token).ConfigureAwait(false);
            var error = await errors.ConfigureAwait(false);
            return (over ? 0 : git.ExitCode, output.ToArray(), over, error);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            throw Stopped(git, repoPath, ex, ct);
        }
    }

    private Exception Stopped(GitRun git, string repoPath, Exception ex, CancellationToken ct)
    {
        git.Kill(); // no error when it exited meanwhile
        ct.ThrowIfCancellationRequested();
        if (ex is not IOException)
            return new TimeoutException($"git in {repoPath} took longer than {_timeout.TotalSeconds} s");
        Log(repoPath, ex.Message);
        return new InvalidOperationException($"git in {repoPath} failed to answer", ex);
    }

    private static async Task<string> ReadCappedAsync(StreamReader reader, int maxChars, CancellationToken ct)
    {
        var kept = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
            kept.Append(buffer, 0, Math.Min(read, maxChars - kept.Length));
        return kept.ToString();
    }

    private static async Task<(List<string> Lines, bool Stopped)> ReadLinesAsync(StreamReader reader, int maxLines,
        int maxLineChars, CancellationToken ct)
    {
        var lines = new List<string>();
        var line = new StringBuilder();
        var buffer = new char[4096];
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (read == 0)
            {
                if (line.Length > 0)
                    lines.Add(Finish(line));
                return (lines, false);
            }

            for (var i = 0; i < read; i++)
            {
                if (lines.Count >= maxLines)
                    return (lines, true); // a character past the last line kept: more than the cap
                var c = buffer[i];
                if (c == '\n')
                {
                    lines.Add(Finish(line));
                    line.Clear();
                }
                else if (line.Length < maxLineChars)
                {
                    line.Append(c);
                }
            }
        }

        static string Finish(StringBuilder line)
        {
            return line.Length > 0 && line[^1] == '\r' ? line.ToString(0, line.Length - 1) : line.ToString();
        }
    }

    /// <summary>The one place git is started; on Windows always in the container, with no fallback.</summary>
    private GitRun Start(string repoPath, IReadOnlyList<string> args, bool utf8, bool outsideRepository,
        bool counted = true)
    {
        ArgumentNullException.ThrowIfNull(repoPath);
        ArgumentNullException.ThrowIfNull(args);
        if (_git is null || _scratchRoot is null)
            throw new InvalidOperationException(Volatile.Read(ref _problem));
        if (counted)
            ThrowUnlessUsable();
        if (!Path.IsPathFullyQualified(repoPath) || !Directory.Exists(repoPath))
            throw new InvalidOperationException($"repository {repoPath} is not reachable");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoPath));
        if (outsideRepository && !string.Equals(Path.GetDirectoryName(root), _scratchRoot, PathComparison))
            throw new InvalidOperationException(
                $"git runs outside a repository only in a folder of {_scratchRoot}, not in {root}");
        var environment = EnvironmentOf(_git, root, outsideRepository);
        var hooks = MakeScratch();
        try
        {
            string[] arguments =
            [
                "-c", "protocol.allow=never", .. Protocols.SelectMany(p => new[] { "-c", $"protocol.{p}.allow=never" }),
                "-c", "core.hooksPath=" + hooks.Replace('\\', '/'), "-c", "core.fsmonitor=false", "-c",
                "log.mailmap=false",
                "-c", "safe.bareRepository=explicit", "-c", "core.attributesFile=", .. args
            ];
            if (counted)
                Interlocked.Increment(ref _starts);
            GitRun run;
            if (OperatingSystem.IsWindows())
            {
                // in the container git cannot read a working directory inside the repository
                if (_container is not GitContainer container)
                    throw new InvalidOperationException($"git at '{_git}' has no container: nothing is started");
                run = container.Start(_git, arguments, Path.GetDirectoryName(_git) ?? root, environment);
            }
            else
            {
                run = StartPlain(_git, arguments, root, environment, utf8);
            }

            run.Hooks = hooks;
            return run;
        }
        catch (Win32Exception ex)
        {
            Remove(hooks); // the folder of a git that never ran
            Log(root, ex.Message);
            throw new InvalidOperationException($"git could not be started in {root}", ex);
        }
        catch
        {
            Remove(hooks); // the folder of a git that never ran
            throw;
        }
    }

    private static Dictionary<string, string> EnvironmentOf(string git, string root, bool outsideRepository)
    {
        var environment = new Dictionary<string, string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        foreach (var name in KeptEnvironment)
            if (Environment.GetEnvironmentVariable(name) is { } value)
                environment[name] = value;
        environment["PATH"] = Path.GetDirectoryName(git) ?? "";
        environment["GIT_NO_LAZY_FETCH"] = "1";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        environment["GIT_OPTIONAL_LOCKS"] = "0";
        // only the repository's own config
        environment["GIT_CONFIG_NOSYSTEM"] = "1";
        environment["GIT_CONFIG_GLOBAL"] = NullDevice;
        // no transport, whatever a config allows (the variable overrides protocol.<name>.allow)
        environment["GIT_ALLOW_PROTOCOL"] = "none";
        environment["LC_ALL"] = "C";
        if (Path.GetDirectoryName(root) is { Length: > 0 } above)
            environment["GIT_CEILING_DIRECTORIES"] = above;
        // git never looks for a repository: it is named by GIT_DIR, or none is
        environment["GIT_DIR"] = outsideRepository ? NullDevice : Path.Join(root, ".git");
        return environment;
    }

    private static Plain StartPlain(string git, string[] arguments, string directory,
        Dictionary<string, string> environment, bool utf8)
    {
        var start = new ProcessStartInfo(git)
        {
            RedirectStandardError = true, RedirectStandardOutput = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = directory
        };
        if (utf8)
        {
            start.StandardOutputEncoding = new UTF8Encoding(false);
            start.StandardErrorEncoding = new UTF8Encoding(false);
        }

        start.Environment.Clear();
        foreach (var (name, value) in environment)
            start.Environment[name] = value;
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        return new Plain(Process.Start(start) ?? throw new InvalidOperationException("git did not start"));
    }

    private sealed class Plain(Process process) : GitRun
    {
        public override int Id => process.Id;

        public override StreamWriter Input => process.StandardInput;

        public override StreamReader Output => process.StandardOutput;

        public override StreamReader Error => process.StandardError;

        public override int ExitCode => process.ExitCode;

        public override void Kill()
        {
            process.Kill(true);
        }

        public override Task WaitAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return process.WaitForExitAsync(ct);
        }

        protected override void Release()
        {
            process.Dispose();
        }
    }
}
