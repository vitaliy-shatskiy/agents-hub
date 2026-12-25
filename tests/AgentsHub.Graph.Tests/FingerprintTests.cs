using System.Security.Cryptography;
using System.Text;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>A look at a cited source has three outcomes - a fingerprint, gone, unknown - and its work is bounded.</summary>
public sealed class FingerprintTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-print-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static NodeRef FileNode(string path)
    {
        return new NodeRef(NodeKinds.File, TextRefScan.NormalizePath(path)!);
    }

    private static async Task<SourceProbe> LookAsync(ISourceProber prober, string path, string? stored = null)
    {
        return Assert.Single(await prober.ProbeAsync([new ProbeRequest(FileNode(path), stored)], None));
    }

    private static string Sha(string text)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public async Task File_Fingerprint_Gone_Unknown()
    {
        var prober = new FileFingerprinter(new Throwing());
        var file = Write("a.txt", "a");
        Assert.Equal(SourceProbe.Present(Sha("a")), await LookAsync(prober, file));
        // gone: a directory above it lists, and the next segment is not in it
        Assert.Equal(SourceState.Gone, (await LookAsync(prober, Path.Combine(_root, "b.txt"))).State);
        Assert.Equal(SourceState.Gone,
            (await LookAsync(prober, Path.Combine(_root, "no-dir", "deeper", "b.txt"))).State);
        Assert.Null(await prober.FingerprintAsync(FileNode(Path.Combine(_root, "b.txt")), None));
        // a directory has no content: no fingerprint, and that is no change either
        Assert.Equal(SourceProbe.Present(null), await LookAsync(prober, _root));
        // unknown: it is there and cannot be opened (held exclusively here; an ACL denial reads the same)
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var held = await LookAsync(new FileFingerprinter(new Throwing()), file, Sha("a"));
            Assert.Equal((SourceState.Unknown, (string?)null), (held.State, held.Fingerprint));
            Assert.False(string.IsNullOrWhiteSpace(held.Why));
            // the one-source form never answers null (gone) for it
            await Assert.ThrowsAsync<IOException>(() =>
                new FileFingerprinter(new Throwing()).FingerprintAsync(FileNode(file), None));
        }
    }

    [Fact]
    public async Task File_OnADriveThatIsNotMounted_Unknown()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "drive letters are a Windows form");
        var free = "ZYXWVUTSRQPONMLKJIHGFED".FirstOrDefault(c => !Directory.Exists($"{c}:\\"));
        Assert.SkipWhen(free == default, "every drive letter is mounted here");
        var probe = await LookAsync(new FileFingerprinter(new Throwing()), $"{free}:\\work\\repo\\a.cs", "seen-before");
        Assert.Equal(SourceState.Unknown, probe.State);
        Assert.Contains("not mounted", probe.Why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LargeFile_SizeAndTime_NeverHashed()
    {
        var prober = new FileFingerprinter(new Throwing(), new FingerprintOptions(4));
        var big = Write("big.bin", "12345");
        using (new FileStream(big, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) // not opened, so not read
        {
            var first = await LookAsync(prober, big);
            Assert.Equal(SourceState.Present, first.State);
            Assert.StartsWith("stat:5:", first.Fingerprint, StringComparison.Ordinal);
        }

        File.WriteAllText(big, "1234567");
        Assert.StartsWith("stat:7:", (await LookAsync(prober, big)).Fingerprint, StringComparison.Ordinal);
        Assert.Equal(Sha("1234"),
            (await LookAsync(prober, Write("small.bin", "1234"))).Fingerprint); // at the cap: hashed
        Assert.Equal(16L * 1024 * 1024, new FingerprintOptions().MaxHashBytes);
    }

    [Fact]
    public async Task UnchangedFile_NotReadAgain_ChangedFile_HashedAgain()
    {
        var prober = new FileFingerprinter(new Throwing());
        var file = Write("a.txt", "one");
        var first = (await LookAsync(prober, file)).Fingerprint;
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(SourceProbe.Present(first),
                await LookAsync(prober, file, first)); // same size and time: not opened
        }

        File.WriteAllText(file, "other");
        Assert.Equal(Sha("other"), (await LookAsync(prober, file, first)).Fingerprint);
        // the graph holds another fingerprint than the one this size and time were hashed to: read again
        Assert.Equal(Sha("other"), (await LookAsync(prober, file, "someone-else-wrote-this")).Fingerprint);
    }

    [Fact]
    public async Task Commits_OneCallPerRepository_Capped_TheRestInTheNextRuns()
    {
        var git = new Counting();
        var prober = new FileFingerprinter(git, new FingerprintOptions(MaxCommitsPerRun: 3));
        var (repoA, repoB) = (TextRefScan.NormalizePath(Path.Combine(_root, "a"))!,
            TextRefScan.NormalizePath(Path.Combine(_root, "b"))!);

        ProbeRequest Commit(string repo, int n)
        {
            return new ProbeRequest(new NodeRef(NodeKinds.Commit, $"{repo}@{n:x7}"), null);
        }

        var few = await prober.ProbeAsync([Commit(repoA, 1), Commit(repoA, 2), Commit(repoB, 3)], None);
        Assert.All(few, p => Assert.Equal(SourceState.Present, p.State));
        Assert.Equal([(repoA, 2), (repoB, 1)],
            git.Calls.Select(c => (c.Repo, c.Hashes.Count))); // one call per repository
        git.Calls.Clear();
        var many = Enumerable.Range(1, 5).Select(n => Commit(repoA, n)).ToList();
        var first = await prober.ProbeAsync(many, None);
        Assert.Equal((3, 2),
            (first.Count(p => p.State == SourceState.Present), first.Count(p => p.State == SourceState.Deferred)));
        var second = await prober.ProbeAsync(many, None);
        // what the first run deferred is probed by the second
        Assert.All(Enumerable.Range(0, 5).Where(i => first[i].State == SourceState.Deferred),
            i => Assert.Equal(SourceState.Present, second[i].State));
        Assert.Equal([3, 3], git.Calls.Select(c => c.Hashes.Count));
    }

    [Fact]
    public async Task Commit_ProbeCannotTell_Unknown_NeverGone()
    {
        var look = await new FileFingerprinter(new Throwing()).ProbeAsync(
            [new ProbeRequest(new NodeRef(NodeKinds.Commit, TextRefScan.NormalizePath(_root) + "@6954082"), "6954082")],
            None);
        var probe = Assert.Single(look);
        Assert.Equal((SourceState.Unknown, "no git here"), (probe.State, probe.Why));
    }

    /// <summary>No git configured, or no full path to a file: nothing is started and every answer is unknown.</summary>
    [Fact]
    public async Task Git_NotUsable_Unknown_NothingStarted()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "git")).FullName;
        foreach (var path in new[]
                 {
                     null, "", "git", "git.exe", Path.Combine(".", "git"), directory,
                     Path.Combine(_root, "no-such-git.exe")
                 })
        {
            var probe = new GitCommitProbe(new GitOptions(path));
            var problem = await probe.ProblemAsync(None);
            Assert.False(string.IsNullOrWhiteSpace(problem), path);
            var states = await probe.StatesAsync(_root, ["6954082", "not-a-hash"], None);
            Assert.All(states, s => Assert.Equal(SourceState.Unknown, s.State));
            Assert.Equal(problem, states[0].Why);
            Assert.Equal(problem,
                (await Assert.ThrowsAsync<InvalidOperationException>(() => probe.ExistsAsync(_root, "6954082", None)))
                .Message);
            await Assert.ThrowsAsync<InvalidOperationException>(() => probe.RefExistsAsync(_root, "main", None));
        }

        Assert.Contains("PATH", await new GitCommitProbe(new GitOptions("git")).ProblemAsync(None),
            StringComparison.Ordinal);
        var cited = new ProbeRequest(new NodeRef(NodeKinds.Commit, TextRefScan.NormalizePath(_root) + "@6954082"),
            "6954082");
        Assert.Equal(SourceState.Unknown,
            Assert.Single(
                await new FileFingerprinter(new GitCommitProbe(new GitOptions(null))).ProbeAsync([cited], None)).State);
    }

    /// <summary>A name git could read as an option, a range or a revision expression is refused before git is asked.</summary>
    [Fact]
    public async Task Git_NamesThatAreNoHashOrRef_Refused()
    {
        var probe = new GitCommitProbe(new GitOptions(null));

        foreach (var bad in new[] { "HEAD; rm -rf /", "HEAD", "abc123", "ABCDEF1", new string('a', 65), "" })
            await Assert.ThrowsAsync<ArgumentException>(() => probe.ExistsAsync(_root, bad, None));
        foreach (var bad in new[] { "-x", "a..b", "a b", "main~1", "x@{0}", "refs/", "" })
            await Assert.ThrowsAsync<ArgumentException>(() => probe.RefExistsAsync(_root, bad, None));
    }

    private sealed class Throwing : ICommitProbe
    {
        public Task<bool> ExistsAsync(string repoPath, string hash, CancellationToken ct)
        {
            throw new InvalidOperationException("no git here");
        }
    }

    private sealed class Counting : ICommitProbe, ICommitStates
    {
        public List<(string Repo, IReadOnlyList<string> Hashes)> Calls { get; } = [];

        public Task<bool> ExistsAsync(string repoPath, string hash, CancellationToken ct)
        {
            throw new NotSupportedException("one process per commit");
        }

        public Task<IReadOnlyList<SourceProbe>> StatesAsync(string repoPath, IReadOnlyList<string> hashes,
            CancellationToken ct)
        {
            Calls.Add((repoPath, hashes));
            return Task.FromResult<IReadOnlyList<SourceProbe>>([.. hashes.Select(SourceProbe.Present)]);
        }
    }
}
