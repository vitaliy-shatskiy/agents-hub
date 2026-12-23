namespace AgentsHub.Graph.Tests;

/// <summary>One <c>git init</c> per process, copied: under load every git start costs up to seconds.</summary>
internal static class EmptyGitRepo
{
    private static readonly Lazy<string> GitDir = new(() =>
    {
        var git = GitOnPath.Value ?? throw new InvalidOperationException("git is not on PATH");
        var template = Directory.CreateTempSubdirectory("aghub-empty-repo-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TempDirs.DeleteTree(template);
        TestGit.Checked(git, template, ["init", "-q"]);
        return Path.Combine(template, ".git");
    });

    /// <summary>Leaves <paramref name="repo" /> as <c>git init -q</c> there would.</summary>
    public static void CopyInto(string repo)
    {
        var from = GitDir.Value;
        var to = Path.Combine(repo, ".git");
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }
}
