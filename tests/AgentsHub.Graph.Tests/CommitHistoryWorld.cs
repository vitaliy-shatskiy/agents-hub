using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>One repository and one started git for every test of <see cref="CommitHistoryTests" />, which only read them.</summary>
public sealed class CommitHistoryWorld : IDisposable
{
    internal static readonly DateTimeOffset T0 = new(2026, 10, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-commits-").FullName;

    public CommitHistoryWorld()
    {
        if (GitOnPath.Value is null)
            return;
        Git = GitTestContainer.Process(GitOnPath.Value, Path.Combine(_root, "hub-data", "git-scratch"));
        Repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        Unborn = Directory.CreateDirectory(Path.Combine(_root, "unborn")).FullName;
        var history = new GitHistory();
        var before = history.Commit(new DateTimeOffset(2026, 8, 1, 9, 0, 0, TimeSpan.Zero), "before the window",
        [
            GitHistory.Write("old.md", "old\n"), GitHistory.Write("src/a.cs", "0\n"),
            GitHistory.Write("src/old-name.cs", RecordedChange.Lines(20, i => $"line {i}"))
        ]);
        var a = history.Commit(T0, "A",
        [
            GitHistory.Write("src/a.cs", "1\n"), GitHistory.Write("docs/Über uns.md", "x\n"),
            GitHistory.Write("src/gone.cs", "g\n")
        ], from: before);
        var b = history.Commit(T0.AddHours(3), "B the same day", [GitHistory.Write("src/a.cs", "2\n")], from: a);
        // near midnight in its own offset: its day is the one its author saw (02.10), its instant 03.10 02:30 UTC
        var c = history.Commit(new DateTimeOffset(2026, 10, 2, 23, 30, 0, TimeSpan.FromHours(-3)), "C",
            [GitHistory.Write("src/a.cs", "3\n"), GitHistory.Write("src/b.cs", "b\n")], from: b);
        var d = history.Commit(T0.AddDays(3), "rename", [GitHistory.Rename("src/old-name.cs", "src/new-name.cs")], from: c);
        history.Commit(T0.AddDays(4), "a file deleted, a submodule link added",
            [GitHistory.Delete("src/gone.cs"), GitHistory.Gitlink("vendor/lib")], from: d);
        Head = history.Import(Repo)[^1];
        EmptyGitRepo.CopyInto(Unborn);
        GitTestContainer.Grant(Unborn);
    }

    internal GitProcess? Git { get; }

    internal string Repo { get; } = "";

    /// <summary>A fresh <c>git init</c>: no commit yet.</summary>
    internal string Unborn { get; } = "";

    internal string Head { get; } = "";

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }
}
