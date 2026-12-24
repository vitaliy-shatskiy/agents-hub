using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Memory.Tests;

public sealed class FreshnessTests : IAsyncDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly FakeCommits _commits = new();

    private readonly string _dir = Directory.CreateTempSubdirectory("aghub-fresh-").FullName;

    /// <summary>The cards' directory, outside the index root, so a full run never touches their edges.</summary>
    private readonly string _mem = Directory.CreateTempSubdirectory("aghub-fresh-mem-").FullName;

    private TempHubDb _db = null!;
    private GraphService _graph = null!;
    private MemoryService _memory = null!;
    private long _org;
    private UbtService _ubt = null!;

    public async ValueTask DisposeAsync()
    {
        await _db.DisposeAsync();
        TempDirs.DeleteTree(_dir);
        TempDirs.DeleteTree(_mem);
    }

    private async Task StartAsync()
    {
        _db = await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived);
        _ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        _memory = new MemoryService(_db.Writer, _db.Reader, _ubt, WorkTermMatcher.None, time: _db.Time);
        _graph = new GraphService(_db.Writer, _db.Reader, _ubt);
        _org = await _ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
    }

    private Indexer Indexer(IFingerprintObserver? observer = null)
    {
        return new Indexer(_graph, _ubt, [], [new FileFingerprinter(_commits), new CardFingerprinter(_db.Reader)],
            [observer ?? new FreshnessService(_memory)]);
    }

    private Task<IndexRun> FullRunAsync(IFingerprintObserver? observer = null)
    {
        return Indexer(observer).IndexAsync(new IndexRequest([new IndexRoot(_dir, _org)]), ChangeContext.Hub, None);
    }

    private Task<IndexRun> BatchAsync(params string[] paths)
    {
        return Indexer().IndexAsync(new IndexRequest([new IndexRoot(_dir, _org)], paths), ChangeContext.Hub, None);
    }

    private string File(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        System.IO.File.WriteAllText(path, text);
        return TextRefScan.NormalizePath(path)!;
    }

    /// <summary>A fact citing <paramref name="targets" /> as the import writes it: edges from the fact node, from the card file.</summary>
    private async Task<long> FactCitingAsync(string text, params NodeRef[] targets)
    {
        var f = await _memory.AddFactAsync(new NewFact(_org, null, FactType.Project, text), ChangeContext.Owner, None);
        var fact = new NodeRef(NodeKinds.Fact, f.DisplayId);
        await _graph.ReplaceEdgesAsync(_org, "parser:paths",
            TextRefScan.NormalizePath(Path.Combine(_mem, $"card-{f.Id}.md"))!,
            [.. targets.Select(t => new EdgeDraft(fact, EdgeKinds.Cites, t))], ChangeContext.Hub, None);
        return f.Id;
    }

    private Task<FactView> FactAsync(long id)
    {
        return _memory.GetFactAsync(new FactRef(id), None);
    }

    private static NodeRef FileNode(string key)
    {
        return new NodeRef(NodeKinds.File, key);
    }

    [Fact]
    public async Task FirstRun_NoStale()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        var run = await FullRunAsync();
        Assert.Equal([FileNode(a)], run.ChangedSources);
        Assert.False((await FactAsync(fact)).IsStale);
        Assert.Single(await _graph.EdgesToAsync([FileNode(a)], EdgeKinds.Cites, None),
            e => e.FingerprintSeen is not null);
    }

    [Fact]
    public async Task CitedFileChanged_FactStale_WithReason()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        await FullRunAsync();
        File("a.cs", "two");
        await FullRunAsync();
        var f = await FactAsync(fact);
        Assert.Equal((true, $"{a} changed"), (f.IsStale, f.StaleReason));
    }

    [Fact]
    public async Task StaleFromACheck_CitedFileChanges_ThePassingCheckLeavesTheDriftStale()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        await FullRunAsync();
        await _memory.MarkStaleAsync([fact], "check file-exists: a.cs is missing", ChangeContext.Hub, None);
        File("a.cs", "two");
        await FullRunAsync(); // the Indexer records the new fingerprint as seen: the drift must be stored by then
        Assert.Empty(await _graph.DriftedEdgesAsync(EdgeKinds.Cites, None));
        await _memory.MarkCheckedAsync(fact, _db.Time.GetUtcNow(), ChangeContext.Hub, None);
        var f = await FactAsync(fact);
        Assert.Equal((true, $"{a} changed"), (f.IsStale, f.StaleReason));
    }

    [Fact]
    public async Task ChangedWithoutEvent_CatchUpMarksStale()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var other = File("other.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        await FullRunAsync();
        System.IO.File.WriteAllText(a, "changed offline");
        System.IO.File.WriteAllText(other, "two");
        await BatchAsync(other);
        Assert.False((await FactAsync(fact)).IsStale);
        await FullRunAsync();
        Assert.True((await FactAsync(fact)).IsStale);
    }

    [Fact]
    public async Task DeletedSource_MarksStale()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        await FullRunAsync();
        System.IO.File.Delete(a);
        await FullRunAsync();
        Assert.Equal($"{a} gone", (await FactAsync(fact)).StaleReason);
    }

    [Fact]
    public async Task UnrelatedChange_NoStale()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var b = File("b.cs", "one");
        var citesA = await FactCitingAsync("A is one.", FileNode(a));
        var citesB = await FactCitingAsync("B is one.", FileNode(b));
        await FullRunAsync();
        File("b.cs", "two");
        await FullRunAsync();
        Assert.False((await FactAsync(citesA)).IsStale);
        Assert.True((await FactAsync(citesB)).IsStale);
    }

    [Fact]
    public async Task RetiredFact_NotMarked()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        await FullRunAsync();
        await _memory.RetireFactAsync(new FactRef(fact), null, ChangeContext.Owner, None);
        File("a.cs", "two");
        await FullRunAsync();
        Assert.False((await FactAsync(fact)).IsStale);
    }

    [Fact]
    public async Task StaleThenVerified_OnlyTheNextChangeCountsAgain()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        await FullRunAsync();
        File("a.cs", "two");
        await FullRunAsync();
        await _memory.MarkVerifiedAsync(fact, _db.Time.GetUtcNow(), ChangeContext.Owner, None);
        await FullRunAsync();
        Assert.False((await FactAsync(fact)).IsStale);
        File("a.cs", "one");
        await FullRunAsync();
        Assert.True((await FactAsync(fact)).IsStale);
    }

    [Fact]
    public async Task CommitGone_MarksStale()
    {
        await StartAsync();
        _commits.Present.Add("6954082");
        var commit = new NodeRef(NodeKinds.Commit, TextRefScan.NormalizePath(_mem) + "@6954082");
        var fact = await FactCitingAsync("Fixed in 6954082.", commit);
        await FullRunAsync();
        Assert.False((await FactAsync(fact)).IsStale);
        _commits.Present.Clear();
        await FullRunAsync();
        Assert.Equal($"{commit.Key} gone", (await FactAsync(fact)).StaleReason);
    }

    private async Task<long> CardAsync(string realPath, string hash)
    {
        return await _db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var c = db.Cards.Add(new Card
            { OrgId = _org, RealPath = realPath, Slug = "kettle", ContentHash = hash, ImportedAt = s.Now }).Entity;
            await db.SaveChangesAsync(ct);
            return c.Id;
        }, None);
    }

    private Task SetCardHashAsync(long card, string hash)
    {
        return _db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            db.Cards.Single(c => c.Id == card).ContentHash = hash;
            await db.SaveChangesAsync(ct);
            return 0;
        }, None);
    }

    [Fact]
    public async Task LinkedCardEdited_FactStaysFresh()
    {
        await StartAsync();
        var path = Path.Combine(_mem, "kettle.md");
        var card = await CardAsync(path, "h1");
        var fact = await FactCitingAsync("Related: [[kettle]]",
            new NodeRef(NodeKinds.Card, CardFingerprinter.NodeKey(path)));
        await FullRunAsync();
        await SetCardHashAsync(card, "h2");
        var run = await FullRunAsync();
        Assert.Equal(1,
            run.DriftedEdges);
        Assert.False((await FactAsync(fact)).IsStale);
        Assert.Empty(await _graph.DriftedEdgesAsync(EdgeKinds.Cites, None));
    }

    [Fact]
    public async Task LinkedCardGone_FactStale_Gone_AndBackMarksNothing()
    {
        await StartAsync();
        var path = Path.Combine(_mem, "kettle.md");
        var card = await CardAsync(path, "h1");
        var key = CardFingerprinter.NodeKey(path);
        var fact = await FactCitingAsync("Related: [[kettle]]", new NodeRef(NodeKinds.Card, key));
        await FullRunAsync();
        await SetCardHashAsync(card, "h2");
        await FullRunAsync();
        await SetCardHashAsync(card, ""); // the import clears a gone card's hash
        await FullRunAsync();
        var f = await FactAsync(fact);
        Assert.Equal((true, $"{key} gone"), (f.IsStale, f.StaleReason));
        await _memory.MarkVerifiedAsync(fact, _db.Time.GetUtcNow(), ChangeContext.Owner, None);
        await SetCardHashAsync(card, "h3");
        await FullRunAsync();
        Assert.False((await FactAsync(fact)).IsStale);
    }

    [Fact]
    public async Task FactCitingACardAndAFile_BothEdited_OnlyTheFileMarks()
    {
        await StartAsync();
        var path = Path.Combine(_mem, "kettle.md");
        var card = await CardAsync(path, "h1");
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one, see [[kettle]].",
            new NodeRef(NodeKinds.Card, CardFingerprinter.NodeKey(path)), FileNode(a));
        await FullRunAsync();
        await SetCardHashAsync(card, "h2");
        File("a.cs", "two");
        await FullRunAsync();
        var f = await FactAsync(fact);
        Assert.Equal((true, $"{a} changed"), (f.IsStale, f.StaleReason));
    }

    [Fact]
    public async Task CardKey_WindowsStyleRealPath_Found()
    {
        await StartAsync();
        // stored with back slashes as Windows gives it; the node key has forward slashes (NormalizePath) - the lookup, not the disk
        var stored = Path.Combine(_mem, "kettle.md").Replace('/', '\\');
        await CardAsync(stored, "h1");
        var key = CardFingerprinter.NodeKey(stored);
        Assert.DoesNotContain('\\', key);
        Assert.Equal("h1",
            await new CardFingerprinter(_db.Reader).FingerprintAsync(new NodeRef(NodeKinds.Card, key), None));
    }

    [Fact]
    public async Task ObserverFailsOrCancelled_NextRunStillMarks()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        await FullRunAsync();
        var flaky = new Flaky(new FreshnessService(_memory)) { Next = new InvalidOperationException("observer down") };
        File("a.cs", "two");
        var failed = await FullRunAsync(flaky);
        Assert.Contains(failed.Errors, e => e.Contains("observer down", StringComparison.Ordinal));
        Assert.False((await FactAsync(fact)).IsStale);
        flaky.Next = new OperationCanceledException();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FullRunAsync(flaky));
        Assert.False((await FactAsync(fact)).IsStale);
        await FullRunAsync(flaky);
        Assert.Equal($"{a} changed", (await FactAsync(fact)).StaleReason);
    }

    [Fact]
    public async Task WatcherBatch_EndToEnd_MarksStale()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        await FullRunAsync();
        File("a.cs", "two");
        var run = await BatchAsync(a);
        Assert.Equal([FileNode(a)], run.ChangedSources);
        Assert.Equal($"{a} changed", (await FactAsync(fact)).StaleReason);
    }

    [Fact]
    public async Task ProbeThrows_ErrorNotGone()
    {
        await StartAsync();
        _commits.Present.Add("6954082");
        var commit = new NodeRef(NodeKinds.Commit, TextRefScan.NormalizePath(_mem) + "@6954082");
        var fact = await FactCitingAsync("Fixed in 6954082.", commit);
        await FullRunAsync();
        _commits.Broken = true;
        var run = await FullRunAsync();
        Assert.Contains(run.Errors, e => e.Contains("dubious ownership", StringComparison.Ordinal));
        Assert.False((await FactAsync(fact)).IsStale);
        Assert.Equal("6954082", (await _graph.NodeAsync(commit, None))!.Fingerprint);
    }

    [Fact]
    public async Task VerifiedWhileGone_ThenBack_Stale()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var fact = await FactCitingAsync("A is one.", FileNode(a));
        await FullRunAsync();
        System.IO.File.Delete(a);
        await FullRunAsync();
        Assert.Equal($"{a} gone", (await FactAsync(fact)).StaleReason);
        await _memory.MarkVerifiedAsync(fact, _db.Time.GetUtcNow(), ChangeContext.Owner, None);
        await FullRunAsync();
        Assert.False((await FactAsync(fact)).IsStale);
        File("a.cs", "one");
        await FullRunAsync();
        Assert.Equal($"{a} changed", (await FactAsync(fact)).StaleReason);
    }

    [Fact]
    public async Task TwoSourcesChanged_FactMarkedOnce_WithBothReasons()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        var b = File("b.cs", "one");
        var fact = await FactCitingAsync("A and B are one.", FileNode(a), FileNode(b));
        await FullRunAsync();
        File("a.cs", "two");
        System.IO.File.Delete(Path.Combine(_dir, "b.cs"));
        await FullRunAsync();
        Assert.Equal(string.Join("; ", new[] { $"{a} changed", $"{b} gone" }.Order(StringComparer.Ordinal)),
            (await FactAsync(fact)).StaleReason);
    }

    [Fact]
    public async Task FactNodeWithoutFactId_SkippedWithError()
    {
        await StartAsync();
        var a = File("a.cs", "one");
        await _graph.ReplaceEdgesAsync(_org, "parser:paths", TextRefScan.NormalizePath(Path.Combine(_mem, "odd.md"))!,
            [new EdgeDraft(new NodeRef(NodeKinds.Fact, "not-a-fact"), EdgeKinds.Cites, FileNode(a))], ChangeContext.Hub,
            None);
        await FullRunAsync();
        File("a.cs", "two");
        var run = await FullRunAsync();
        Assert.Contains(run.Errors, e => e.Contains("not a fact id", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RelativeCitation_NeverStale()
    {
        await StartAsync();
        var fact = await FactCitingAsync("See docs/spec.md.", FileNode("docs/spec.md"));
        await FullRunAsync();
        await FullRunAsync();
        Assert.False((await FactAsync(fact)).IsStale);
        Assert.Null((await _graph.NodeAsync(FileNode("docs/spec.md"), None))!.Fingerprint);
    }

    private sealed class FakeCommits : ICommitProbe
    {
        public HashSet<string> Present { get; } = [];
        public bool Broken { get; set; }

        public Task<bool> ExistsAsync(string repoPath, string hash, CancellationToken ct)
        {
            return Broken
                ? throw new InvalidOperationException("git failed (128): dubious ownership")
                : Task.FromResult(Present.Contains(hash));
        }
    }

    private sealed class Flaky(IFingerprintObserver inner) : IFingerprintObserver
    {
        public Exception? Next { get; set; }

        public Task<DriftOutcome> EdgesDriftedAsync(IReadOnlyList<CitingEdge> drifted, ChangeContext ctx,
            CancellationToken ct)
        {
            if (Next is { } ex)
            {
                Next = null;
                throw ex;
            }

            return inner.EdgesDriftedAsync(drifted, ctx, ct);
        }
    }
}