using System.ComponentModel;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace AgentsHub.Graph.Indexing;

public sealed partial class GitProcess
{
    // not the first caller's token: a memoised cancelled check would refuse every later caller
    private async Task<string?> CheckAsync(string? problem)
    {
        try
        {
            problem ??= await AskVersionAsync().ConfigureAwait(false);
            if (problem is null && OperatingSystem.IsWindows())
                problem = await CheckScratchAsync().ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            Volatile.Write(ref _problem, ex.Message);
            throw; // not kept by SharedBuild: the next ask checks again
        }

        if (problem is null)
            _usable = true;
        else
            Volatile.Write(ref _problem, problem);
        return problem;
    }

    private void ThrowUnlessUsable()
    {
        if (!_usable)
            throw new InvalidOperationException(Volatile.Read(ref _problem) ??
                                                $"git at '{_git}' is not checked yet: nothing is started before {nameof(StartAsync)}");
    }

    private async Task StartedAsync(CancellationToken ct)
    {
        if (await StartAsync(ct).ConfigureAwait(false) is { } problem)
            throw new InvalidOperationException(problem);
    }

    // a program's exit code in decimal, a system status in hex (0xC0000142: a DLL failed to start)
    public static string ExitCodeText(int code)
    {
        return code is >= 0 and < 0x10000
            ? code.ToString(CultureInfo.InvariantCulture)
            : "0x" + unchecked((uint)code).ToString("X8", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^git version (?<major>\d+)\.(?<minor>\d+)", RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex VersionLine();

    /// <summary>
    ///     Registers the container and grants the scratch root at every build: an installer may reset access lists.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private (GitContainer? Container, string? Problem) Contain(string name, bool grantScratch)
    {
        try
        {
            var root = ScratchRoot();
            var container = GitContainer.Register(name);
            if (grantScratch)
                container.GrantRead(root);
            return (container, null);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException
                                       or InvalidOperationException or ArgumentException)
        {
            Log(_git!, $"container {name}: {ex.Message}");
            return (null, $"git at '{_git}' gets no container of its own: nothing is started");
        }
    }

    /// <summary>
    ///     Second start-up check: git in the container must read scratch files by full path, as uncommitted diffs need.
    /// </summary>
    private async Task<string?> CheckScratchAsync()
    {
        string? scratch = null;
        try
        {
            scratch = MakeScratch();
            // two equal copies: git opens both to compare them, one path named twice it does not
            var (a, b) = (Path.Combine(scratch, "a"), Path.Combine(scratch, "b"));
            await File.WriteAllTextAsync(a, "a\n", CancellationToken.None).ConfigureAwait(false);
            await File.WriteAllTextAsync(b, "a\n", CancellationToken.None).ConfigureAwait(false);
            var (code, _, error) = await OnceAsync(scratch, ["--no-pager", "diff", "--no-index", "--no-color", "--", a, b])
                .ConfigureAwait(false);
            if (code == 0)
                return null;
            if (code is null)
                throw new TimeoutException(
                    $"git at '{_git}' did not answer its self-check within {StartupTimeout.TotalSeconds} s: nothing is started");
            Log(_git!, $"self-check: exit {code}: {error}");
            return $"git at '{_git}' cannot read the hub's scratch folder from its container (exit code {ExitCodeText(code.Value)}): nothing is started";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException
                                       or Win32Exception)
        {
            Log(_git!, $"self-check: {ex.Message}");
            return $"git at '{_git}' could not be checked in its container: nothing is started";
        }
        finally
        {
            if (scratch is not null)
                Remove(scratch);
        }
    }

    /// <summary>One uncounted start-up call; a null code means no answer within Timeout.</summary>
    private async Task<(int? Code, string Output, string Error)> OnceAsync(string scratch, string[] args)
    {
        using var git = Start(scratch, args, true, true, false);
        using var timeout = new CancellationTokenSource(StartupTimeout);
        git.Input.Close();
        var output = git.Output.ReadToEndAsync(timeout.Token);
        var errors = ReadCappedAsync(git.Error, MaxErrorChars, timeout.Token);
        try
        {
            await git.WaitAsync(timeout.Token).ConfigureAwait(false);
            return (git.ExitCode, await output.ConfigureAwait(false), await errors.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            git.Kill(); // no answer in time
            return (null, "", "");
        }
    }

    /// <summary>Why the git that answered is refused; null when it is MinimumVersion or later.</summary>
    internal static string? VersionProblem(string gitPath, string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var match = VersionLine().Match(answer.Trim());
        if (!match.Success || !int.TryParse(match.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                               out var major)
                           || !int.TryParse(match.Groups["minor"].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                               out var minor))
            return $"git at '{gitPath}' did not tell its version: the hub starts git {MinimumVersion} or later";
        return new Version(major, minor) < MinimumVersion
            ? $"git at '{gitPath}' is {major}.{minor}: the hub starts git {MinimumVersion} or later (GIT_NO_LAZY_FETCH)"
            : null;
    }

    /// <summary>Asks the configured git its version; why it is not started, or null.</summary>
    private async Task<string?> AskVersionAsync()
    {
        string? scratch = null;
        try
        {
            scratch = MakeScratch();
            var (code, output, error) = await OnceAsync(scratch, ["version"]).ConfigureAwait(false);
            if (code is null)
                throw new TimeoutException(
                    $"git at '{_git}' did not tell its version within {StartupTimeout.TotalSeconds} s");
            if (code == 0)
                return VersionProblem(_git!, output);
            Log(_git!, $"version: exit {code}: {error}");
            return $"git at '{_git}' did not tell its version (exit code {ExitCodeText(code.Value)})";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException
                                       or Win32Exception)
        {
            Log(_git!, $"version: {ex.Message}");
            return $"git at '{_git}' could not be asked its version";
        }
        finally
        {
            if (scratch is not null)
                Remove(scratch);
        }
    }
}
