using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Paths;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     A repository's files as git shows them (<c>ls-files --cached --others --exclude-standard</c>), for
///     <c>atlas push</c>. Run as the owner, so global excludes apply. Nested repositories and submodules are listed by
///     their own rules, else walked and named as a problem. Ignored Claude Code instruction files are kept. Null when the
///     folder is not a work tree's top. In the CLI because a hub module starts no process (<c>SourceScanTests</c>).
/// </summary>
/// <param name="git">
///     The git to start: a name looked up once in the PATH folders (never the current or the CLI folder), or
///     a full path.
/// </param>
public sealed class GitRepoFiles(string git = "git") : IRepoFiles
{
    private const int MaxDepth = 8;

    /// <summary>How long one listing may take before git is killed.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>Tracked and unignored untracked files. No fsmonitor: a repository's config could name a program for it.</summary>
    private static readonly string[] Shown =
        ["-c", "core.fsmonitor=false", "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--deduplicate"];

    /// <summary>What the rules ignore, an ignored folder as one entry: nested repositories and instruction files are found here.</summary>
    private static readonly string[] Ignored =
        ["-c", "core.fsmonitor=false", "ls-files", "-z", "--others", "--ignored", "--exclude-standard", "--directory"];

    /// <summary>Never searched for a repository below an ignored folder: build output and package trees.</summary>
    private static readonly HashSet<string> NotSearched = new([".git", "bin", "obj", "node_modules", "target"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly EnumerationOptions OneLevel = new()
    { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private readonly Lazy<string?> _git =
        new(() => ExecutablePaths.OnPath(git, Environment.GetEnvironmentVariable("PATH")));

    public RepoListing? List(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var full = Path.GetFullPath(root);
        // only a work tree's top: a folder inside another repository is not listed by that repository's rules
        if (!HoldsGit(full))
            return null;
        var problems = new List<string>();
        return List(full, 0, problems) is { } files ? new RepoListing(files, problems) : null;
    }

    /// <summary>The files of the work tree at <paramref name="root" />; null when git finds no repository there.</summary>
    private List<string>? List(string root, int depth, List<string> problems)
    {
        if (Run(root, Shown) is not { } shown)
            return null;
        var files = new List<string>();
        foreach (var entry in shown)
        {
            var full = Full(root, entry);
            if (Directory.Exists(full))
                Nested(full, depth, files, problems); // a submodule or an untracked nested repository
            else
                files.Add(full);
        }

        AddIgnored(root, depth, files, problems);
        return files;
    }

    private void AddIgnored(string root, int depth, List<string> files, List<string> problems)
    {
        // git may name both an ignored folder and the repository inside it: each repository is listed once
        var seen = new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        foreach (var entry in Run(root, Ignored) ?? [])
        {
            var full = Full(root, entry);
            if (entry.EndsWith('/'))
                // git may name only the outermost ignored folder: repositories below it are listed by their own rules
                foreach (var repo in (HoldsGit(full) ? [full] : ReposBelow(full)).Where(seen.Add))
                    Nested(repo, depth, files, problems);
            else if (ClaudeMdParser.FileNames.Contains(Path.GetFileName(full)))
                files.Add(full);
        }
    }

    /// <summary>
    ///     A nested repository's files by its own rules; one git cannot list is walked and named as a problem. A linked
    ///     folder is not followed.
    /// </summary>
    private void Nested(string dir, int depth, List<string> files, List<string> problems)
    {
        string? why;
        try
        {
            var info = new DirectoryInfo(dir);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || !info.EnumerateFileSystemInfos().Any())
                return;
            if (!HoldsGit(dir))
                why = "a submodule folder with no .git";
            else if (depth >= MaxDepth)
                why = $"nested deeper than {MaxDepth} repositories";
            else
                why = null;
            if (why is null && List(dir, depth + 1, problems) is { } inner)
            {
                files.AddRange(inner);
                return;
            }

            why ??= "git finds no repository there";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            why = ex.Message;
        }

        problems.Add($"{dir}: {why}: the folder is walked, ignored files included");
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
            };
            files.AddRange(Directory.EnumerateFiles(dir, "*", options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add($"{dir}: {ex.Message}: the folder could not be walked");
        }
    }

    /// <summary>Repositories below an ignored folder, to <see cref="MaxDepth" />; links and <see cref="NotSearched" /> are not entered.</summary>
    private static List<string> ReposBelow(string dir)
    {
        var found = new List<string>();
        if (!Directory.Exists(dir) || new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint))
            return found;
        var pending = new Stack<(string Dir, int Level)>([(dir, 0)]);
        while (pending.TryPop(out var next))
        {
            IEnumerable<string> subs;
            try
            {
                subs = [.. Directory.EnumerateDirectories(next.Dir, "*", OneLevel)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"{next.Dir}: not searched for a nested repository: {ex.Message}");
                continue;
            }

            foreach (var sub in subs.Where(s => !NotSearched.Contains(Path.GetFileName(s))))
                if (HoldsGit(sub))
                    found.Add(sub);
                else if (next.Level + 1 < MaxDepth)
                    pending.Push((sub, next.Level + 1));
        }

        return found;
    }

    private static bool HoldsGit(string dir)
    {
        return Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git"));
    }

    private static string Full(string root, string entry)
    {
        return Path.Combine(root, entry.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>git's entries, or null when git finds no repository at <paramref name="root" />.</summary>
    private string[]? Run(string root, string[] arguments)
    {
        var (code, output, error) = Start(root, arguments);
        if (code == 0)
            return output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (error.Contains("not a git repository", StringComparison.OrdinalIgnoreCase))
            return null;
        throw new InvalidOperationException($"git ls-files exited {code}: {FirstLine(error)}");
    }

    private (int Code, string Output, string Error) Start(string root, string[] arguments)
    {
        var exe = _git.Value ?? throw new InvalidOperationException($"{git} is not on PATH");
        var start = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = root,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
        };
        // an inherited GIT_DIR or GIT_WORK_TREE (a hook's environment) would list another repository
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase))
                     .ToList())
            start.Environment.Remove(name);
        start.Environment["GIT_NO_LAZY_FETCH"] =
            "1"; // a partial clone's missing object is never fetched: the listing stays on this PC
        foreach (var a in arguments)
            start.ArgumentList.Add(a);
        Process? p;
        try
        {
            p = Process.Start(start);
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"git could not be started ({exe}): {ex.Message}", ex);
        }

        using var process = p ?? throw new InvalidOperationException($"git could not be started ({exe})");
        var error = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { } line)
                lock (error)
                {
                    error.AppendLine(line);
                }
        };
        process.BeginErrorReadLine();
        var killed = false;
        using var timer = new Timer(_ =>
        {
            killed = true;
            try
            {
                process.Kill(true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                Trace.TraceWarning($"git ls-files in {root}: could not be killed: {ex.Message}"); // it exited meanwhile
            }
        }, null, Timeout, System.Threading.Timeout.InfiniteTimeSpan);
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (Volatile.Read(ref killed))
            throw new InvalidOperationException($"git ls-files outlasted {Timeout.TotalSeconds:0} s");
        lock (error)
        {
            return (process.ExitCode, output, error.ToString());
        }
    }

    private static string FirstLine(string text)
    {
        return text.Split('\n', 2)[0].Trim();
    }
}