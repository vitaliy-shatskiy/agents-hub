using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>
/// Two repositories and one started git for every test of <see cref="SourceHistoryGitTests" />, which only read them. Each
/// file of <see cref="Repo" /> is one case's own; the working tree is edited here, once.
/// </summary>
public sealed class SourceHistoryGitWorld : IDisposable
{
    internal static readonly DateTimeOffset T0 = RecordedChange.T0;

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-history-").FullName;

    /// <summary>A working file of <see cref="Repo" /> no commit holds.</summary>
    internal const string Untracked = "untracked.md";

    /// <summary>What the repository allows git to fetch over; <c>hubtest</c> is a transport git does not know.</summary>
    internal static readonly string[] Protocols =
        ["ext", "fd", "file", "ftp", "ftps", "git", "http", "https", "ssh", "hubtest"];

    public SourceHistoryGitWorld()
    {
        if (GitOnPath.Value is null)
            return;
        Git = GitTestContainer.Process(GitOnPath.Value, ScratchRoot);
        Repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        Merged = Directory.CreateDirectory(Path.Combine(_root, "merged")).FullName;
        FilterRan = Path.Combine(_root, "filter-ran.txt");
        Build();
        BuildMerged();
    }

    internal GitProcess? Git { get; }

    internal string ScratchRoot => Path.Combine(_root, "hub-data", "git-scratch");

    /// <summary>A, S, B, C on one branch, an hour apart.</summary>
    internal string Repo { get; } = "";

    /// <summary>A branch merged two hours after a <c>since</c> whose own commit is older than it.</summary>
    internal string Merged { get; } = "";

    /// <summary>The hashes of A, S, B and C.</summary>
    internal IReadOnlyList<string> Hashes { get; private set; } = [];

    /// <summary>The file the repository's clean filter writes when any git runs it.</summary>
    internal string FilterRan { get; } = "";

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    internal static string File(string repo, string relative)
    {
        return Path.Combine(repo, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private void Build()
    {
        var history = new GitHistory();
        var a = history.Commit(T0, "A",
        [
            GitHistory.Write(RecordedChange.Path, RecordedChange.FirstText), GitHistory.Write("g.md", "g one\n"),
            GitHistory.Write("second.md", "old\n"), GitHistory.Write("[ab].md", "literal\n"),
            GitHistory.Write("a.md", "a\n"), GitHistory.Write("attr.md", "old\n"),
            GitHistory.Write("filter.md", "line1\n"), GitHistory.Write(".gitattributes", "filter.md filter=mark\n")
        ]);
        var s = history.Commit(T0.AddHours(1), "S", [GitHistory.Write("second.md", "new\n")], from: a);
        var b = history.Commit(T0.AddHours(2), "B",
        [
            GitHistory.Write(RecordedChange.Path, RecordedChange.SecondText), GitHistory.Write("-x.md", "dash\n"),
            GitHistory.Write("a.md", "a changed\n"), GitHistory.Write("attr.md", "new\n"),
            GitHistory.Write("added.md", "one\ntwo\nthree\n")
        ], from: s);
        history.Commit(T0.AddHours(3), "C", [GitHistory.Write("g.md", "g two\n")], from: b);
        Hashes = history.Import(Repo);
        Plain("reset", "-q", "--hard"); // the index and the working files at C
        System.IO.File.WriteAllText(File(Repo, RecordedChange.Path), RecordedChange.WorkingText);
        System.IO.File.WriteAllText(File(Repo, "filter.md"), "line1\nline2\n");
        System.IO.File.WriteAllText(File(Repo, Untracked), "one\ntwo\n");
        // the working tree's own attributes: git over the working tree calls attr.md binary
        System.IO.File.AppendAllText(File(Repo, ".gitattributes"), "attr.md binary\n");
        System.IO.File.AppendAllText(Path.Combine(Repo, ".git", "config"),
            $"[filter \"mark\"]\n\tclean = \"echo ran >> '{FilterRan.Replace('\\', '/')}'; cat\"\n"
            + string.Concat(Protocols.Select(p => $"[protocol \"{p}\"]\n\tallow = always\n")));
    }

    private void BuildMerged()
    {
        var history = new GitHistory();
        var a = history.Commit(T0, "A", [GitHistory.Write("f.md", "one\n"), GitHistory.Write("g.md", "g\n")]);
        var s = history.Commit(T0.AddMinutes(30), "S", [GitHistory.Write("f.md", "two\n")], GitHistory.Side, a);
        var b = history.Commit(T0.AddHours(1), "B", [GitHistory.Write("g.md", "g2\n")], from: a);
        history.Commit(T0.AddHours(3), "M", [GitHistory.Write("f.md", "two\n")], from: b, merge: s);
        history.Import(Merged);
    }

    /// <summary>git over the working tree, outside the hub's container.</summary>
    internal string Plain(params string[] args)
    {
        return TestGit.Checked(GitOnPath.Value!, Repo, args);
    }
}
