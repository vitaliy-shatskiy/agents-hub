using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>
///     The repositories of <see cref="GitRepoFilesTests" />, built once: one rich in ignore rules, read as it is, and two
///     small committed ones a test copies and changes, so no test starts git to have a repository.
/// </summary>
public sealed class GitListingWorld : IDisposable
{
    /// <summary>The blob of the plain repository's <c>a.md</c> (<c>a</c> and a line end).</summary>
    internal const string PlainBlob = "78981922613b2afb6025042ff6bd878ac1994e85";

    private readonly string _inner;
    private readonly string _plain;
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-gitworld-").FullName;

    public GitListingWorld()
    {
        _plain = Committed("plain", "a.md", "a\n");
        _inner = Committed("inner", "CLAUDE.md", "# inner\n");
        Rich = Path.Combine(_root, "rich");
        BuildRich();
    }

    /// <summary>
    ///     Tracked, forced, ignored (by the tree, a sub folder, the repository's exclude file and a global one) and
    ///     untracked files, and a nested repository.
    /// </summary>
    internal string Rich { get; }

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    /// <summary>A repository with <c>a.md</c> committed.</summary>
    internal void PlainInto(string dir)
    {
        Copy(_plain, dir);
    }

    /// <summary>A repository with <c>CLAUDE.md</c> committed.</summary>
    internal void InnerInto(string dir)
    {
        Copy(_inner, dir);
    }

    internal static void Write(string repo, string relative, string text = "# script\n")
    {
        var path = Path.Combine(repo, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>Names <paramref name="file" />, with these rules, as the repository's global excludes.</summary>
    internal static void GlobalExcludes(string repo, string file, string rules)
    {
        File.WriteAllText(file, rules);
        File.AppendAllText(Path.Combine(repo, ".git", "config"),
            $"[core]\n\texcludesFile = {file.Replace('\\', '/')}\n");
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }

    private static void Git(string dir, params string[] args)
    {
        TestGit.Checked("git", dir, args);
    }

    private string Committed(string name, string file, string text)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        Git(dir, "init", "-q");
        File.WriteAllText(Path.Combine(dir, file), text);
        Git(dir, "add", file);
        Git(dir, "-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "fixture");
        return dir;
    }

    private void BuildRich()
    {
        PlainInto(Rich);
        File.Delete(Path.Combine(Rich, "a.md"));
        Write(Rich, ".gitignore", "*.log\nbuild/\n!keep.log\nnested-ignored.ps1\n");
        Write(Rich, "sub/.gitignore", "local.ps1\n");
        File.AppendAllText(Path.Combine(Rich, ".git", "info", "exclude"), ".superpowers/\n");
        GlobalExcludes(Rich, Path.Combine(_root, "global-excludes"), "global-ignored.ps1\n");
        foreach (var script in new[]
                 {
                     "install.ps1", "tracked.ps1", "build/b.ps1", "sub/local.ps1", "sub/kept.ps1",
                     "sub/deep/nested-ignored.ps1", ".superpowers/big.ps1", "global-ignored.ps1", "dir with space/ü.ps1"
                 })
            Write(Rich, script);
        foreach (var log in new[] { "x.log", "keep.log", "forced.log" })
            Write(Rich, log, "log\n");
        Git(Rich, "rm", "-q", "--cached", "a.md");
        Git(Rich, "add", "-f", "install.ps1", "tracked.ps1", ".gitignore", "sub/.gitignore", "sub/kept.ps1", "forced.log");
        InnerInto(Path.Combine(Rich, "nested"));
        File.Delete(Path.Combine(Rich, "nested", "CLAUDE.md"));
        Git(Path.Combine(Rich, "nested"), "rm", "-q", "--cached", "CLAUDE.md");
        Write(Rich, "nested/.gitignore", "n-ignored.ps1\n");
        Write(Rich, "nested/n.ps1");
        Write(Rich, "nested/n-ignored.ps1");
    }
}
