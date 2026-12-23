using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>A cited file's commits and ranked diff since a verification. Nested classes run in parallel.</summary>
public abstract partial class SourceHistoryTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    private static readonly string? GitPath = GitOnPath.Value;
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-history-").FullName;

    /// <summary>The hub's own scratch folder for git, as the memory config sets it inside the data folder.</summary>
    private string ScratchRoot => Path.Combine(_root, "hub-data", "git-scratch");

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            TempDirs.DeleteTree(_root);
    }

    /// <summary>Skips where no git is installed.</summary>
    private (SourceHistory History, GitProcess Git) Make()
    {
        if (GitPath is null)
            Assert.Skip("git is not installed here");
        var git = GitTestContainer.Process(GitPath, ScratchRoot);
        return (new SourceHistory(git), git);
    }

    private string NewRepo(string name = "repo")
    {
        var repo = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        EmptyGitRepo.CopyInto(repo); // as git init -q, without a git start
        GitTestContainer.Grant(repo);
        return repo;
    }

    /// <summary>One commit of <paramref name="files" /> on the branch HEAD names, as <see cref="History" /> makes it; its hash.</summary>
    private static string Commit(string repo, DateTimeOffset at, string message,
        params (string Path, string Text)[] files)
    {
        return History(repo, (at, message, files))[0];
    }

    /// <summary>
    ///     One <c>git fast-import</c> (no hooks) on HEAD's branch, then the working files and index as a commit leaves them;
    ///     returns the hashes.
    /// </summary>
    private static string[] History(string repo,
        params (DateTimeOffset At, string Message, (string Path, string Text)[] Files)[] commits)
    {
        var loose = HeadRef(repo);
        var branch = loose ?? Git(repo, null, "symbolic-ref", "HEAD").Trim();
        var hasTip = loose is not null
            ? File.Exists(Path.Combine(repo, ".git", loose))
            : RunGit(repo, null, ["rev-parse", "--verify", "-q", "HEAD"]).Code == 0;
        var stream = new StringBuilder();

        void Data(string text)
        {
            stream.Append("data ").Append(Encoding.UTF8.GetByteCount(text)).Append('\n').Append(text).Append('\n');
        }

        for (var i = 0; i < commits.Length; i++)
        {
            var (at, message, files) = commits[i];
            var when = string.Create(CultureInfo.InvariantCulture, $"{at.ToUnixTimeSeconds()} {at:zzz}")
                .Replace(":", "", StringComparison.Ordinal);
            stream.Append("commit ").Append(branch).Append("\nmark :").Append(i + 1)
                .Append("\nauthor t <t@t> ").Append(when).Append("\ncommitter t <t@t> ").Append(when).Append('\n');
            Data(message + "\n");
            if (i == 0 && hasTip)
                stream.Append("from ").Append(branch).Append("^0\n");
            foreach (var (path, text) in files)
            {
                stream.Append("M 100644 inline ").Append(path.Replace('\\', '/')).Append('\n');
                Data(text);
            }
        }

        var marks = Path.Combine(Path.GetTempPath(), $"aghub-marks-{Guid.NewGuid():N}");
        try
        {
            var (code, _, error) = RunGit(repo, null,
                ["fast-import", "--quiet", "--export-marks=" + marks.Replace('\\', '/')], stream.ToString());
            if (code != 0)
                throw new InvalidOperationException($"git fast-import failed: {error}");
            Git(repo, null, "reset", "-q"); // the index at the last commit
            foreach (var (path, text) in commits.SelectMany(c => c.Files))
            {
                var full = Path.Combine(repo, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }

            var hashes = File.ReadAllLines(marks).Select(l => l.Split(' ')).ToDictionary(m => m[0], m => m[1],
                StringComparer.Ordinal);
            return [.. Enumerable.Range(1, commits.Length).Select(i => hashes[$":{i}"])];
        }
        finally
        {
            File.Delete(marks);
        }
    }

    /// <summary>Null when HEAD is detached, <c>.git</c> is no folder or the refs are not loose files (reftable).</summary>
    private static string? HeadRef(string repo)
    {
        var head = Path.Combine(repo, ".git", "HEAD");
        if (!File.Exists(head) || !Directory.Exists(Path.Combine(repo, ".git", "refs", "heads")))
            return null;
        var text = File.ReadAllText(head).Trim();
        return text.StartsWith("ref: ", StringComparison.Ordinal) ? text[5..].Trim() : null;
    }

    private static string Lines(int count, Func<int, string> line)
    {
        return string.Concat(Enumerable.Range(1, count).Select(i => line(i) + "\n"));
    }

    /// <summary>A directory link: a junction on Windows (no privilege needed), a symbolic link elsewhere.</summary>
    private static void Link(string path, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(path, target);
            return;
        }

        Mklink("/J", path, target);
    }

    /// <summary><c>mklink</c> on Windows: <c>/J</c> a junction, <c>/H</c> a hard link.</summary>
    private static void Mklink(string kind, string path, string target)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var a in new[] { "/d", "/c", "mklink", kind, path, target })
            start.ArgumentList.Add(a);
        Process started;
        lock (ChildStarts.Gate) // it inherits every inheritable handle: never while another start's pipe end is open
            started = Process.Start(start)!;
        using var p = started;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    /// <summary>Waits for the exit, so no git process holds the tree when the test deletes it.</summary>
    private static string Git(string dir, DateTimeOffset? at, params string[] args)
    {
        var (code, output, error) = RunGit(dir, at, args);
        if (code != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {error}");
        return output;
    }

    private static (int Code, string Output, string Error) RunGit(string dir, DateTimeOffset? at, string[] args,
        string? input = null)
    {
        return TestGit.Run(GitPath!, dir, args, at, input);
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part1 : SourceHistoryTests
    {
        [Fact]
        public async Task Since_ListsOnlyTheCommitsOnThatFile_AfterSince()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            var b = History(repo,
                (T0, "A",
                    [("f.md", Lines(5, i => i == 3 ? "old line 3" : $"line {i}")), ("g.md", "g-content one\n")]),
                (T0.AddHours(2), "B", [("f.md", Lines(5, i => i == 3 ? "new line 3" : $"line {i}"))]),
                (T0.AddHours(3), "C", [("g.md", "g-content two\n")]))[1];

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal(repo, change.Repository);
            var commit = Assert.Single(change.Commits);
            Assert.Equal((b, "B", "t", T0.AddHours(2)), (commit.Hash, commit.Subject, commit.Author, commit.At));
            Assert.Equal(1, change.CommitsTotal);
            var hunk = Assert.Single(change.Hunks);
            Assert.Contains("-old line 3", hunk.Text, StringComparison.Ordinal);
            Assert.Contains("+new line 3", hunk.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("g-content", hunk.Text, StringComparison.Ordinal);
            Assert.Empty(change.Uncommitted);
            Assert.False(change.DiffCut);
        }

        [Fact]
        public async Task RankedByTheFactsTerms_EndToEnd()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            History(repo,
                (T0, "A", [("f.cs", Lines(40, i => i == 35 ? "int RescanMinutes = 5;" : $"line {i}"))]),
                (T0.AddHours(2), "B", [("f.cs",
                    Lines(40,
                        i => i switch
                        {
                            5 => "line five changed",
                            35 => "int RescanMinutes = 10;",
                            _ => $"line {i}"
                        }))]));
            var terms = FactTerms.From("Memory:RescanMinutes sets the period of the rescan", null, null);

            var change =
                await history.ChangesSinceAsync(Path.Combine(repo, "f.cs"), T0.AddHours(1), [repo], terms, None);

            Assert.Null(change.Problem);
            Assert.Equal(["RescanMinutes"], change.Terms, StringComparer.Ordinal);
            Assert.Equal(2, change.Hunks.Count);
            Assert.Equal((1, false), (change.Hunks[0].Position, change.Hunks[0].Collapsed));
            Assert.Equal(["RescanMinutes"], change.Hunks[0].Matched, StringComparer.Ordinal);
            Assert.Contains("+int RescanMinutes = 10;", change.Hunks[0].Text, StringComparison.Ordinal);
            Assert.Equal((0, true), (change.Hunks[1].Position, change.Hunks[1].Collapsed));
        }

        [Fact]
        public async Task Uncommitted_ShownApart()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            var f = Path.Combine(repo, "f.md");
            History(repo,
                (T0, "A", [("f.md", Lines(20, i => $"line {i}"))]),
                (T0.AddHours(2), "B", [("f.md", Lines(20, i => i == 15 ? "committed change" : $"line {i}"))]));
            var before = await history.ChangesSinceAsync(f, T0.AddHours(1), [repo], [], None);
            Assert.Empty(before.Uncommitted);

            await File.WriteAllTextAsync(f,
                Lines(20, i => i switch { 2 => "changed in the tree", 15 => "committed change", _ => $"line {i}" }), TestContext.Current.CancellationToken);
            var after = await history.ChangesSinceAsync(f, T0.AddHours(1), [repo], [], None);

            Assert.Null(after.Problem);
            var hunk = Assert.Single(after.Uncommitted);
            Assert.Contains("+changed in the tree", hunk.Text, StringComparison.Ordinal);
            Assert.Equal(before.Hunks.Select(h => h.Text), after.Hunks.Select(h => h.Text), StringComparer.Ordinal);
            Assert.DoesNotContain(after.Hunks, h => h.Text.Contains("changed in the tree", StringComparison.Ordinal));
        }

        [Fact]
        public async Task FileAddedAfterSince_DiffFromEmptyTree()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            History(repo,
                (T0, "A", [("g.md", "g\n")]),
                (T0.AddHours(2), "B", [("f.md", "one\ntwo\nthree\n")]));

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal("B", Assert.Single(change.Commits).Subject);
            var hunk = Assert.Single(change.Hunks);
            Assert.StartsWith("@@ -0,0 +1,3 @@", hunk.Header, StringComparison.Ordinal);
            Assert.Equal("+one\n+two\n+three", hunk.Text);

            // nothing at all before Since: the base is the empty tree too
            var all = await history.ChangesSinceAsync(Path.Combine(repo, "g.md"), T0.AddHours(-1), [repo], [], None);
            Assert.Null(all.Problem);
            Assert.Equal("+g", Assert.Single(all.Hunks).Text);
        }

        [Fact]
        public async Task Commits_CappedAt20_TotalCounted()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            History(repo,
            [
                (T0, "A", [("f.md", "start\n")]),
                .. Enumerable.Range(0, 25).Select(i =>
                    (T0.AddHours(2).AddMinutes(i), $"c{i}", new[] { ("f.md", $"version {i}\n") }))
            ]);

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal(SourceHistoryLimits.MaxCommits, change.Commits.Count);
            Assert.Equal(25, change.CommitsTotal);
            Assert.Equal(("c24", "c5"), (change.Commits[0].Subject, change.Commits[^1].Subject)); // the newest
        }

        [Fact]
        public async Task Diff_CappedAt300Lines_Cut()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            var original = Enumerable.Range(0, 140).Select(i => $"base {i}").ToList();
            // 13 insertions 10 lines apart: 12 of 38 lines and one of 44 = 500 changed lines (3 context lines above and below each: 578 lines)
            var changed = new List<string>();
            for (var i = 0; i < original.Count; i++)
            {
                changed.Add(original[i]);
                if (i % 10 == 5 && i / 10 < 13)
                    changed.AddRange(Enumerable.Range(0, i / 10 == 12 ? 44 : 38).Select(k => $"added {i} {k}"));
            }

            History(repo,
                (T0, "A", [("f.md", string.Concat(original.Select(l => l + "\n")))]),
                (T0.AddHours(2), "B", [("f.md", string.Concat(changed.Select(l => l + "\n")))]));

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal((500, 13, true), (change.DiffLines, change.HunksTotal, change.DiffCut));
            Assert.Equal(SourceHistoryLimits.MaxDiffLines, change.Hunks.Sum(h => h.Lines));
        }
    }
}
