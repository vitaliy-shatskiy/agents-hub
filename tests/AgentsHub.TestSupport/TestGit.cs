using System.Diagnostics;
using System.Globalization;
using System.Text;
using AgentsHub.Storage;

namespace AgentsHub.TestSupport;

/// <summary>The one way a test starts git outside the hub's container: none of the caller's <c>GIT_*</c> variables, no discovery above <c>dir</c>'s parent, and none of the machine's config or hooks.</summary>
/// <remarks>Integration by nature (a real git process): the trait says so for a test lint that does not follow a helper's callers across projects.</remarks>
[Trait("Category", "Integration")]
public static class TestGit
{
    private static readonly string NullDevice = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";

    private static readonly Lazy<string> NoHooks = new(() =>
    {
        var dir = Directory.CreateTempSubdirectory("aghub-test-nohooks-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TempDirs.DeleteTree(dir);
        return dir;
    });

    /// <summary>A start of <paramref name="git" /> in <paramref name="dir" /> with every stream redirected, the author and committer date set when <paramref name="at" /> is given. <paramref name="environment" /> is applied first, so it cannot undo the isolation.</summary>
    public static ProcessStartInfo StartInfo(string git, string dir, IEnumerable<string> args, DateTimeOffset? at = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var start = new ProcessStartInfo(git)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir
        };
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase))
                     .ToList())
            start.Environment.Remove(name);
        if (environment is not null)
            foreach (var (name, value) in environment)
                start.Environment[name] = value;
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_SYSTEM"] = start.Environment["GIT_CONFIG_GLOBAL"] = NullDevice;
        // command-level config, above a repository's own: no hook of any level runs
        start.Environment["GIT_CONFIG_COUNT"] = "1";
        start.Environment["GIT_CONFIG_KEY_0"] = "core.hooksPath";
        start.Environment["GIT_CONFIG_VALUE_0"] = NoHooks.Value.Replace('\\', '/');
        if (at is { } date)
            start.Environment["GIT_AUTHOR_DATE"] = start.Environment["GIT_COMMITTER_DATE"] =
                date.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        foreach (var a in args)
            start.ArgumentList.Add(a);
        return start;
    }

    public static (int Code, string Output, string Error) Run(string git, string dir, IEnumerable<string> args,
        DateTimeOffset? at = null, string? input = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        var start = StartInfo(git, dir, args, at, environment);
        Process started;
        lock (ChildStarts.Gate) // it inherits every inheritable handle: never while another start's pipe end is open
            started = Process.Start(start)!;
        using var p = started;
        var error = new StringBuilder();
        var gate = new Lock();
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
                lock (gate)
                    error.Append(e.Data).Append('\n');
        };
        p.BeginErrorReadLine();
        if (input is not null)
            p.StandardInput.Write(input);
        p.StandardInput.Close();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        lock (gate)
            return (p.ExitCode, output, error.ToString());
    }

    public static string Checked(string git, string dir, IEnumerable<string> args, DateTimeOffset? at = null,
        string? input = null)
    {
        var (code, output, error) = Run(git, dir, args, at, input);
        return code == 0
            ? output
            : throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {error}");
    }
}
