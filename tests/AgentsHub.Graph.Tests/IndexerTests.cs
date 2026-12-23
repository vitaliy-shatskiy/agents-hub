using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Graph.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph.Tests;

public sealed partial class IndexerTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly string _outside = Directory.CreateTempSubdirectory("aghub-outside-").FullName;
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-index-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
        TempDirs.DeleteTree(_outside);
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private string Key(string relative)
    {
        return TextRefScan.NormalizePath(Path.Combine(_root, relative))!;
    }

    private static Indexer Make(GraphTestHost h, Observer? observer = null, params IGraphParser[] extra)
    {
        return new Indexer(h.Graph, h.Ubt, [new CardLinkParser(), new PathParser(), .. extra],
            [new FileFingerprinter(new NoCommits())], observer is null ? [] : [observer]);
    }

    private IndexRequest Full(GraphTestHost h)
    {
        return new IndexRequest([new IndexRoot(_root, h.Personal)]);
    }

    /// <summary>The live <c>file</c> nodes whose key ends in <paramref name="suffix" />, whatever its case.</summary>
    private static Task<int> FileNodesAsync(GraphTestHost h, string suffix)
    {
        return h.Db.Reader.ReadAsync<GraphDbContext, int>(async (db, c) =>
            (await db.Nodes.Where(n => n.Kind == NodeKinds.File && !n.IsRemoved).Select(n => n.Key).ToListAsync(c))
            .Count(k => k.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)), None);
    }

    /// <summary>A file renamed by case, or a root spelled in another case, gives the same node and edge set.</summary>
    [Fact]
    public async Task RenameByCase_UpdatesTheNode_NeverDuplicates()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "a rename by case is one file on Windows; on Linux it is another file");
        await using var h = await GraphTestHost.CreateAsync();
        var card = Write("Notes.md", "[[a]] and [[b]]");
        await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        var before = await h.Graph.NodeAsync(new NodeRef(NodeKinds.File, Key("Notes.md")), None);
        File.Move(card, Path.Combine(_root, "notes.md"));
        await File.WriteAllTextAsync(Path.Combine(_root, "notes.md"), "[[a]] and [[c]]", TestContext.Current.CancellationToken);
        var run = await Make(h).IndexAsync(new IndexRequest([new IndexRoot(_root.ToUpperInvariant(), h.Personal)]),
            ChangeContext.Hub, None);
        Assert.Empty(run.Errors);
        Assert.Equal((1, 1), (run.EdgesAdded, run.EdgesRemoved));
        var key = Key("notes.md");
        Assert.EndsWith("/notes.md", key, StringComparison.Ordinal);
        var after = await h.Graph.NodeAsync(new NodeRef(NodeKinds.File, key), None);
        Assert.Equal((before!.Id, key), (after!.Id, after.Ref.Key));
        Assert.Equal(1, await FileNodesAsync(h, "/notes.md"));
        var cited = await h.Graph.NeighborsAsync(after.Ref, 1, null, 10, None, WalkDirection.Out);
        Assert.Equal(["a", "c"], cited.Select(n => n.Node.Ref.Key).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.All(cited, n => Assert.Equal(key, n.SourcePath));
        // a watcher batch names the old and the new spelling: one unit of work, the same node again
        File.Move(Path.Combine(_root, "notes.md"), Path.Combine(_root, "NOTES.md"));
        var batch = await Make(h).IndexAsync(new IndexRequest([new IndexRoot(_root, h.Personal)],
            [Path.Combine(_root, "notes.md"), Path.Combine(_root, "NOTES.md")]), ChangeContext.Hub, None);
        Assert.Equal((1, 0, 0), (batch.Files, batch.EdgesAdded, batch.EdgesRemoved));
        Assert.Equal(1, await FileNodesAsync(h, "/notes.md"));
        var renamed = await h.Graph.NodeAsync(new NodeRef(NodeKinds.File, Key("NOTES.md")), None);
        Assert.Equal((after.Id, true), (renamed!.Id, renamed.Ref.Key.EndsWith("/NOTES.md", StringComparison.Ordinal)));
    }

    /// <summary>A second full run over an unchanged tree reads nothing the text parsers alone accept and writes nothing.</summary>
    [Fact]
    public async Task FullRun_UnchangedTree_NoWriterCalls_ChangedFileWritten()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var x = Write("x.cs", "1");
        var card = Write("notes/card.md", $"see [[b]] and {x}");
        Write("notes/other.md", "[[c]]");
        var graph = new CountingGraph(h.Graph);
        var indexer = new Indexer(graph, h.Ubt, [new CardLinkParser(), new PathParser()],
            [new FileFingerprinter(new NoCommits())], [new Observer()]);
        var first = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.True(graph.Writes > 0);
        Assert.Equal(3, first.EdgesAdded);
        var writes = graph.Writes;
        var second = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal((0, 0, 0), (graph.Writes - writes, second.Files, second.Errors.Count));
        // touched, not changed: read again, written never
        File.SetLastWriteTimeUtc(card, File.GetLastWriteTimeUtc(card).AddMinutes(1));
        var touched = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal((0, 1), (graph.Writes - writes, touched.Files));
        // a parser that reads more than its file (not file-only) parses every run, and writes only what changed
        var opinions = new Indexer(graph, h.Ubt, [new Opinions()], [], []);
        await opinions.IndexAsync(Full(h), ChangeContext.Hub, None);
        writes = graph.Writes;
        await opinions.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(0, graph.Writes - writes);
        // a change is written, and the edges follow it
        await File.WriteAllTextAsync(card, "see [[d]]", TestContext.Current.CancellationToken);
        var changed = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal((1, 1, 2), (changed.Files, changed.EdgesAdded, changed.EdgesRemoved));
        // a file deleted while unchanged ones are skipped still loses its edges (the skipped ones keep theirs)
        File.Delete(Path.Combine(_root, "notes", "other.md"));
        var dropped = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal((0, 2), (dropped.Files, dropped.EdgesRemoved)); // its card link and the opinions parser's edge
        var kept = await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.File, Key("notes/card.md")), 1, null, 10, None,
            WalkDirection.Out);
        Assert.Equal(["d", "labelled"], kept.Select(n => n.Node.Ref.Key).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    // ---- an in-memory cache never hides a change ----

    private async Task<List<string>> LinksFromAsync(GraphTestHost h, string relative)
    {
        return
        [
            .. (await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.File, Key(relative)), 1, [EdgeKinds.LinksTo], 10,
                None, WalkDirection.Out))
            .Select(n => n.Node.Ref.Key).Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public async Task ExcludedForOneRun_EdgesComeBackOnceItIsIncludedAgain()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("docs/old/f.md", "see [[b]]");
        var indexer = Make(h);
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(["b"], await LinksFromAsync(h, "docs/old/f.md"));
        await indexer.IndexAsync(new IndexRequest([new IndexRoot(_root, h.Personal, ["docs/old"])]), ChangeContext.Hub,
            None);
        Assert.Empty(await LinksFromAsync(h, "docs/old/f.md"));
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(["b"], await LinksFromAsync(h, "docs/old/f.md"));
    }

    [Fact]
    public async Task DeletedThenRestoredWithItsTime_EdgesComeBack()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var f = Write("f.md", "see [[b]]");
        var indexer = Make(h);
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        var time = File.GetLastWriteTimeUtc(f);
        File.Delete(f);
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Empty(await LinksFromAsync(h, "f.md"));
        await File.WriteAllTextAsync(f, "see [[b]]", TestContext.Current.CancellationToken); // restored from a backup: same bytes, same time
        File.SetLastWriteTimeUtc(f, time);
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(["b"], await LinksFromAsync(h, "f.md"));
    }

    [Fact]
    public async Task AnotherWriterChangesTheSlot_NextFullRunWritesItAgain()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("f.md", "see [[b]] and [[c]]");
        var indexer = Make(h);
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        var file = new NodeRef(NodeKinds.File, Key("f.md"));
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:card-links", Key("f.md"),
            [new EdgeDraft(file, EdgeKinds.LinksTo, new NodeRef(NodeKinds.CardRef, "b"))], ChangeContext.Hub, None);
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(["b", "c"], await LinksFromAsync(h, "f.md"));
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:card-links", Key("f.md"), [], ChangeContext.Hub, None);
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(["b", "c"], await LinksFromAsync(h, "f.md"));
    }

    [Fact]
    public async Task ForcedFullRun_ReadsAndHashesWhatSizeAndTimeHide()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var cited = Write("x.cs", "aaaa");
        var f = Write("f.md", $"see [[b]] and {cited}");
        var indexer = Make(h);
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        var node = new NodeRef(NodeKinds.File, Key("x.cs"));
        var first = (await h.Graph.NodeAsync(node, None))!.Fingerprint;
        // other bytes of the same size under the same time: what a size-and-time cache cannot see
        foreach (var (path, text) in new[] { (cited, "bbbb"), (f, $"see [[c]] and {cited}") })
        {
            var time = File.GetLastWriteTimeUtc(path);
            await File.WriteAllTextAsync(path, text, TestContext.Current.CancellationToken);
            File.SetLastWriteTimeUtc(path, time);
        }

        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(first, (await h.Graph.NodeAsync(node, None))!.Fingerprint);
        Assert.Equal(["b"], await LinksFromAsync(h, "f.md"));
        await indexer.IndexAsync(Full(h) with { Force = true }, ChangeContext.Hub, None);
        Assert.NotEqual(first, (await h.Graph.NodeAsync(node, None))!.Fingerprint, StringComparer.Ordinal);
        Assert.Equal(["c"], await LinksFromAsync(h, "f.md"));
    }

    /// <summary>A source nobody can look at keeps its fingerprint: nothing drifts, the run counts it.</summary>
    [Fact]
    public async Task UnknownSource_KeepsItsFingerprint_NothingDrifts_Counted()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("card.md", Write("x.cs", "1"));
        var (observer, prober) = (new Observer(), new Scripted { Answer = SourceProbe.Present("one") });
        var indexer = new Indexer(h.Graph, h.Ubt, [new PathParser()], [prober], [observer]);
        var node = new NodeRef(NodeKinds.File, Key("x.cs"));
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Single(observer.Calls); // the first sighting
        prober.Answer = SourceProbe.Unknown("the drive is not mounted");
        var run = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal((1, 0, 0, 0), (run.UnknownSources, run.ChangedSources.Count, run.DriftedEdges, run.Errors.Count));
        Assert.Contains(run.Notes!, n => n.Contains("the drive is not mounted", StringComparison.Ordinal));
        Assert.Single(observer.Calls);
        Assert.Equal("one", (await h.Graph.NodeAsync(node, None))!.Fingerprint);
        prober.Answer = SourceProbe.Present("one"); // the drive is back: nothing changed, nothing drifts
        var back = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal((0, 0), (back.UnknownSources, back.DriftedEdges));
        Assert.Single(observer.Calls);
        prober.Answer = SourceProbe.Gone; // gone for certain: a change
        var gone = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal([node], gone.ChangedSources);
        Assert.Equal(1, gone.DriftedEdges);
        Assert.Null((await h.Graph.NodeAsync(node, None))!.Fingerprint);
        Assert.Equal(2, observer.Calls.Count);
    }

    /// <summary>Unreadable for the configured number of runs in a row is an error of the run, never stale.</summary>
    [Fact]
    public async Task SourceUnknownForNRunsInARow_AnError_NeverStale()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("card.md", Write("x.cs", "1"));
        var (observer, prober) = (new Observer(), new Scripted { Answer = SourceProbe.Present("one") });
        var indexer = new Indexer(h.Graph, h.Ubt, [new PathParser()], [prober], [observer],
            options: new IndexerOptions(3));
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        prober.Answer = SourceProbe.Unknown("access denied");
        for (var run = 1; run <= 2; run++)
            Assert.Empty((await indexer.IndexAsync(Full(h), ChangeContext.Hub, None)).Errors);
        var third = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        var error = Assert.Single(third.Errors);
        Assert.Contains("3 runs", error, StringComparison.Ordinal);
        Assert.Contains(Key("x.cs"), error, StringComparison.Ordinal);
        Assert.Equal((1, 0), (third.UnknownSources, third.DriftedEdges));
        Assert.Single(observer.Calls); // the first sighting only: nothing ever drifted
        prober.Answer = SourceProbe.Present("one");
        Assert.Empty((await indexer.IndexAsync(Full(h), ChangeContext.Hub, None)).Errors);
        prober.Answer = SourceProbe.Unknown("access denied");
        Assert.Empty((await indexer.IndexAsync(Full(h), ChangeContext.Hub, None)).Errors); // counted from one again
    }

    /// <summary>A repository that is gone fails one run a day; the runs between note it.</summary>
    [Fact]
    public async Task SameFault_AnErrorOnceADay_ANoteBetween()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("card.md", Write("x.cs", "1"));
        var prober = new Scripted { Answer = SourceProbe.Present("one") };
        var indexer = new Indexer(h.Graph, h.Ubt, [new PathParser()], [prober], [], time: h.Db.Time);
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        prober.Answer = SourceProbe.Unknown("git failed (128): not a git repository", true);
        Assert.Single((await indexer.IndexAsync(Full(h), ChangeContext.Hub, None)).Errors);
        h.Db.Time.Advance(TimeSpan.FromHours(23));
        var later = await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Empty(later.Errors);
        Assert.Contains(later.Notes!, n => n.Contains("not a git repository", StringComparison.Ordinal));
        h.Db.Time.Advance(TimeSpan.FromHours(2));
        Assert.Single((await indexer.IndexAsync(Full(h), ChangeContext.Hub, None)).Errors);
    }

    [Fact]
    public async Task Run_ReplacesEdgesPerFile()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("notes/a.md", "see [[b]] and src/x.cs");
        Write("notes/b.md", "see [[a]]");
        Write("bin/skipped.md", "[[never]]");
        var first = await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal((2, 3, 0), (first.Files, first.EdgesAdded, first.EdgesRemoved));
        Write("notes/a.md", "see [[c]] and src/x.cs");
        var second = await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal((1, 1), (second.EdgesAdded, second.EdgesRemoved));
        Assert.Null(await h.Graph.NodeAsync(new NodeRef(NodeKinds.CardRef, "never"), None));
        var fromA = await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.File, Key("notes/a.md")), 1, null, 10, None,
            WalkDirection.Out);
        Assert.Equal([$"{Key("")}/src/x.cs", "c"], fromA.Select(n => n.Node.Ref.Key).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public async Task ParserThrows_ErrorListed_RunContinues()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("bad.md", "[[x]]");
        Write("good.md", "[[y]]");
        var run = await Make(h, null, new Throwing()).IndexAsync(Full(h), ChangeContext.Hub, None);
        var error = Assert.Single(run.Errors);
        Assert.Contains("parser throws: cannot read this", error, StringComparison.Ordinal);
        Assert.Equal(2, run.EdgesAdded); // card-links ran on both files, the throwing parser on none
    }

    [Fact]
    public async Task ChangedSources_Reported()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("x.cs", "class X {}");
        Write("card.md", $"cites {Path.Combine(_root, "x.cs")} and {Path.Combine(_root, "missing.cs")}");
        var observer = new Observer();
        var first = await Make(h, observer).IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal([new NodeRef(NodeKinds.File, Key("x.cs"))],
            first.ChangedSources); // a first fingerprint is a change of the node
        Assert.Single(observer.Calls); // the first sighting of the edge card.md -> x.cs
        var unchanged = await Make(h, observer).IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Empty(unchanged.ChangedSources);
        Assert.Single(observer.Calls); // nothing drifted: nobody is told
        File.Delete(Path.Combine(_root, "x.cs"));
        Assert.Equal([new NodeRef(NodeKinds.File, Key("x.cs"))],
            (await Make(h, observer).IndexAsync(Full(h), ChangeContext.Hub, None)).ChangedSources);
    }
}
