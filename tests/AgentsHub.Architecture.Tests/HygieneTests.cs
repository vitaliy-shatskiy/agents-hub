using System.Text;

namespace AgentsHub.Architecture.Tests;

/// <summary>
///     The repository is public: no tracked text or file name cites a private tracker's task or a plan. The samples use
///     invented prefixes; the plan samples are split so that this file does not match itself.
/// </summary>
[Trait("Category", "Integration")]
public sealed class HygieneTests : IDisposable
{
    private const string Plan = "Task";

    private static readonly HygieneScan Invented = new(["ZQ", "ZQ7"]);

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hygiene-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Fact]
    public void TrackedFiles_CiteNoPlanTaskAndDoubleNoMarker()
    {
        var (files, findings) = new HygieneScan([]).Tracked(RepoRoot.Find());

        Assert.NotEqual(0, files);
        Assert.True(findings.Count == 0,
            "a plan's task is cited (say the reason in words), or a comment marker is doubled (keep one):\n"
            + string.Join('\n', findings));
    }

    [Fact]
    public void TrackedFiles_CiteNoPrivateTaskId()
    {
        var scan = HygieneScan.Load(RepoRoot.Find());
        if (scan.TaskPrefixes.Count == 0)
            Assert.Skip($"no {HygieneScan.ListName} in this checkout or the main one: task ids of a private tracker are not checked");

        var (files, findings) = scan.Tracked(RepoRoot.Find());

        Assert.NotEqual(0, files);
        Assert.True(findings.Count == 0,
            "a task id is cited (say the reason in words, or use a sample key: DM, AG, LAB1):\n"
            + string.Join('\n', findings));
    }

    /// <summary>A new worktree has no ignored files, so the main checkout's list counts there; a list of its own goes first.</summary>
    [Fact]
    public void Load_WorktreeWithoutAList_ReadsTheMainCheckouts()
    {
        var main = Path.Combine(_root, "main");
        var worktree = Path.Combine(_root, "worktree");
        Directory.CreateDirectory(main);
        TestGit.Checked("git", main, ["init", "-q"]);
        TestGit.Checked("git", main,
            ["-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "--allow-empty", "-m", "first"]);
        TestGit.Checked("git", main, ["worktree", "add", "-q", "--detach", worktree]);
        Assert.Empty(HygieneScan.Load(worktree).TaskPrefixes);

        File.WriteAllText(Path.Combine(main, HygieneScan.ListName), "ZQ\n");
        Assert.Equal(["ZQ"], HygieneScan.Load(worktree).TaskPrefixes, StringComparer.Ordinal);

        File.WriteAllText(Path.Combine(worktree, HygieneScan.ListName), "QX\n");
        Assert.Equal(["QX"], HygieneScan.Load(worktree).TaskPrefixes, StringComparer.Ordinal);
    }

    [Fact]
    public void Tracked_PlantedIdInATextAndInAFileName_BothReported()
    {
        TestGit.Checked("git", _root, ["init", "-q"]);
        Directory.CreateDirectory(Path.Combine(_root, "web"));
        File.WriteAllText(Path.Combine(_root, "web", "a.ts"), "// first\n// see ZQ-12\n");
        File.WriteAllText(Path.Combine(_root, "web", "ZQ1263.test.tsx"), "clean\n");
        TestGit.Checked("git", _root, ["add", "."]);

        var (files, findings) = Invented.Tracked(_root);

        Assert.Equal(2, files);
        Assert.Equal(["web/ZQ1263.test.tsx:0: the file name cites a task", "web/a.ts:2: // see ZQ-12"], findings);
    }

    /// <summary>The list is what finds a private id: with it the planted one is reported, without it only the plan's task.</summary>
    [Theory]
    [InlineData("# my trackers\n\n  zq \r\nQX\n", new[] { "a.cs:1: see ZQ-12", "a.cs:2: see QX-3", "a.cs:3: see Task" + " 4 of the plan" })]
    [InlineData(null, new[] { "a.cs:3: see Task" + " 4 of the plan" })]
    public void Load_ListPresentOrAbsent_PlantedCitationsFound(string? list, string[] expected)
    {
        TestGit.Checked("git", _root, ["init", "-q"]);
        if (list is not null)
            File.WriteAllText(Path.Combine(_root, HygieneScan.ListName), list);

        var scan = HygieneScan.Load(_root);

        Assert.Equal(expected, scan.InText("a.cs", $"see ZQ-12\nsee QX-3\nsee {Plan} 4 of the plan"), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("", "names no prefix")]
    [InlineData("# only a comment\n", "names no prefix")]
    [InlineData("ZQ\nZQ-\n", "line 2 is not a prefix")]
    [InlineData("ZQ, QX\n", "line 1 is not a prefix")]
    public void Load_ListThatWouldCheckNothing_Throws(string list, string problem)
    {
        File.WriteAllText(Path.Combine(_root, HygieneScan.ListName), list);

        var e = Assert.Throws<InvalidOperationException>(() => HygieneScan.Load(_root));

        Assert.Contains(problem, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tracked_Utf16TextWithoutABom_Reported(bool bigEndian)
    {
        TestGit.Checked("git", _root, ["init", "-q"]);
        Directory.CreateDirectory(Path.Combine(_root, "deploy"));
        File.WriteAllBytes(Path.Combine(_root, "deploy", "a.reg"),
            new UnicodeEncoding(bigEndian, false).GetBytes("first\nsee ZQ-12\n"));
        TestGit.Checked("git", _root, ["add", "."]);

        Assert.Equal(["deploy/a.reg:2: see ZQ-12"], Invented.Tracked(_root).Findings);
    }

    [Fact]
    public void Tracked_FileNameOfAPlanTask_Reported()
    {
        const string Name = "tests/task" + "-10d-report.txt";
        TestGit.Checked("git", _root, ["init", "-q"]);
        Directory.CreateDirectory(Path.Combine(_root, "tests"));
        File.WriteAllText(Path.Combine(_root, Name), "clean\n");
        TestGit.Checked("git", _root, ["add", "."]);

        Assert.Equal([$"{Name}:0: the file name cites a task"], Invented.Tracked(_root).Findings);
    }

    [Theory]
    [InlineData("done in ZQ-1")]
    [InlineData("(ZQ-70; empty before)")]
    [InlineData("ZQ7-3")]
    [InlineData("zq-1328")]
    [InlineData("\"first\\nZQ-2 \\u00abZQ-3\"")]
    [InlineData($"its project keys ({Plan} 11).")]
    [InlineData($"in table order (3c {Plan} 1)")]
    [InlineData($"\"{Plan} 9 says so\"")]
    [InlineData("left by ZQ-12b")]
    [InlineData("left by ZQ_12")]
    [InlineData("?q=a%20ZQ-12")]
    [InlineData($"see {Plan} 10d")]
    [InlineData($"see {Plan}s 9-11")]
    [InlineData("left by task" + " 9.")]
    [InlineData(" /// " + "/// <summary>A doubled marker.</summary>")]
    [InlineData("x = 1; // " + "// twice")]
    public void InText_ACitation_Found(string line)
    {
        Assert.StartsWith("a.cs:2: ", Assert.Single(Invented.InText("a.cs", "first\n" + line)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DM-1, AG-2, LAB1-3, DEMO-4")]
    [InlineData("#pragma warning" + " disable ZQ1591")]
    [InlineData("class=\"zq-project-2\"")]
    [InlineData("{ title: \"" + Plan + " 1\" }")]
    [InlineData("AgentsHub.Modules.Tasks 1.2.0")]
    [InlineData("<text x=\"90\">task" + " 43</text>")]
    [InlineData("Seed task 001")]
    [InlineData("\"task" + " 7 was changed by another write\"")]
    [InlineData("a task of 3 rows, 2 tasks, at most 9 tasks")]
    [InlineData("/// <summary>One marker, https://example.com</summary> // reason")]
    public void InText_ASampleKeyAnAnalyzerIdOrASampleTitle_NotFound(string line)
    {
        Assert.Empty(Invented.InText("a.cs", line));
    }
}
