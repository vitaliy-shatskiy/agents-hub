using System.ComponentModel;
using System.Text.Json;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>Watcher batches, deletions, refused writes, observers, overlapping runs, the index job and the commit probe.</summary>
public sealed partial class IndexerTests
{
    [Fact]
    public async Task WatcherBatch_ReadsAndFingerprintsOnlyItsPaths()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var x = Write("x.cs", "1");
        var y = Write("y.cs", "1");
        Write("card.md", $"{x} {y}");
        await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        await File.WriteAllTextAsync(x, "2", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(y, "2", TestContext.Current.CancellationToken);
        var run = await Make(h)
            .IndexAsync(new IndexRequest([new IndexRoot(_root, h.Personal)], [x, Path.Combine(_outside, "z.cs")]),
                ChangeContext.Hub, None);
        Assert.Equal([new NodeRef(NodeKinds.File, Key("x.cs"))], run.ChangedSources);
        Assert.Contains(run.Errors, e => e.Contains("under no index root", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeletedFile_InABatch_LosesItsEdges()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var card = Write("card.md", "[[gone-soon]]");
        await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        File.Delete(card);
        var run = await Make(h).IndexAsync(new IndexRequest([new IndexRoot(_root, h.Personal)], [card]),
            ChangeContext.Hub, None);
        Assert.Equal(1, run.EdgesRemoved);
    }

    [Fact]
    public async Task MissingRoot_IsAnError()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var run = await Make(h).IndexAsync(new IndexRequest([new IndexRoot(Path.Combine(_root, "nope"), h.Personal)]),
            ChangeContext.Hub, None);
        Assert.Contains("does not exist", Assert.Single(run.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FullRun_FileDeletedUnwatched_LosesItsEdges()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var card = Write("notes/card.md", "[[gone-soon]] and [[other]]");
        Write("keep.md", "[[kept]]");
        await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        File.Delete(card); // no watcher saw it
        var run = await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(2, run.EdgesRemoved);
        Assert.Empty(await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.File, Key("notes/card.md")), 1, null, 10,
            None));
        Assert.Single(await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.File, Key("keep.md")), 1, null, 10, None));
        // a file that is now excluded loses its edges too
        var excluded = await Make(h).IndexAsync(new IndexRequest([new IndexRoot(_root, h.Personal, ["keep.md"])]),
            ChangeContext.Hub, None);
        Assert.Equal(1, excluded.EdgesRemoved);
    }

    [Fact]
    public async Task WatcherBatch_DeletedDirectory_LosesTheEdgesUnderIt()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("sub/a.md", "[[x]]");
        Write("sub/deeper/b.md", "[[y]]");
        await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        TempDirs.DeleteTree(Path.Combine(_root, "sub"));
        var run = await Make(h)
            .IndexAsync(new IndexRequest([new IndexRoot(_root, h.Personal)], [Path.Combine(_root, "sub")]),
                ChangeContext.Hub, None);
        Assert.Equal(2, run.EdgesRemoved);
        Assert.Empty(run.Errors);
    }

    [Fact]
    public async Task RefusedEdgeWrite_ErrorListed_RunContinues_ParserNodesUpserted()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("refused.md", "x");
        Write("fine.md", "x");
        var run = await new Indexer(h.Graph, h.Ubt, [new Opinions()], [], []).IndexAsync(Full(h), ChangeContext.Hub,
            None);
        Assert.Contains("no-such-kind", Assert.Single(run.Errors), StringComparison.Ordinal);
        Assert.Equal(1, run.EdgesAdded);
        var node = await h.Graph.NodeAsync(new NodeRef(NodeKinds.CardRef, "labelled"), None);
        Assert.Equal(("A label", true), (node!.Label, node.IsUnresolved));
    }

    [Fact]
    public async Task CitedNodes_Keyed_IgnoreCase()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var x = Write("X.cs", "1");
        Write("card.md", x);
        await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        var lower = new NodeRef(NodeKinds.File, Key("X.cs").Replace("X.cs", "x.cs", StringComparison.Ordinal));
        Assert.Empty(await h.Graph.CitedNodesAsync([lower], false, None));
        Assert.Equal(Key("X.cs"), Assert.Single(await h.Graph.CitedNodesAsync([lower], true, None)).Ref.Key);
    }

    [Fact]
    public async Task LargeFile_NotRead_Noted()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("big.md", "[[x]] " + new string('a', (int)Indexer.MaxFileBytes));
        var run = await Make(h).IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal((0, 0), (run.EdgesAdded, run.Errors.Count));
        Assert.Contains("byte cap", Assert.Single(run.Notes!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ObserverThrows_NextRunTellsAgain()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("x.cs", "1");
        Write("card.md", Path.Combine(_root, "x.cs"));
        var observer = new Observer { ThrowTimes = 1 };
        var first = await Make(h, observer).IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Contains("observer down", Assert.Single(first.Errors), StringComparison.Ordinal);
        var second = await Make(h, observer).IndexAsync(Full(h), ChangeContext.Hub, None); // nothing changed in between
        Assert.Empty(second.Errors);
        Assert.Equal(2, observer.Calls.Count);
        Assert.Equal(observer.Calls[0].Select(e => e.EdgeId), observer.Calls[1].Select(e => e.EdgeId));
        await Make(h, observer).IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(2, observer.Calls.Count); // recorded after the call that returned
    }

    [Fact]
    public async Task UnchangedRerun_WritesNoLogRows()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Write("x.cs", "1");
        Write("card.md", $"{Path.Combine(_root, "x.cs")} [[y]]");
        await Make(h, new Observer()).IndexAsync(Full(h), ChangeContext.Hub, None);
        var before = (await h.Db.LogAsync()).Count;
        await Make(h, new Observer()).IndexAsync(Full(h), ChangeContext.Hub, None);
        Assert.Equal(before, (await h.Db.LogAsync()).Count);
    }

    [Fact]
    public async Task Runs_NeverOverlap()
    {
        await using var h = await GraphTestHost.CreateAsync();
        for (var i = 0; i < 3; i++)
            Write($"f{i}.md", "x");
        var reentrant = new Reentrant();
        var indexer = new Indexer(h.Graph, h.Ubt, [reentrant], [], []);
        // two more runs start from inside the first run's first parse: the gate parks them before they read their roots
        var later = new WatchedRoots(new IndexRoot(_root, h.Personal));
        reentrant.During = () =>
        [
            indexer.IndexAsync(new IndexRequest(later), ChangeContext.Hub, None),
            indexer.IndexAsync(new IndexRequest(later), ChangeContext.Hub, None)
        ];
        reentrant.Witness = () => later.Reads;
        await indexer.IndexAsync(Full(h), ChangeContext.Hub, None);
        await Task.WhenAll(reentrant.Started);
        Assert.Equal(0, reentrant.WitnessedDuringParse); // the later runs did nothing while the first one ran
        Assert.True(later.Reads > 0); // and ran once it ended
        Assert.Equal(1, reentrant.Max);
    }

    // a cancelled run must not take every remaining snapshot first: a snapshot reads its roots with no token
    [Fact]
    public async Task Snapshots_ACancelledRunTakesNoFurtherSnapshot()
    {
        await using var h = await GraphTestHost.CreateAsync();
        using var stop = new CancellationTokenSource();
        CancellingSnapshot first = new(stop), second = new(stop);
        var indexer = new Indexer(h.Graph, h.Ubt, [], [], [], [first, second]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            indexer.IndexAsync(Full(h), ChangeContext.Hub, stop.Token));

        Assert.Equal((1, 0), (first.Taken, second.Taken));
    }

    [Fact]
    public async Task IndexJob_Arguments()
    {
        var indexer = new Recording();
        var configured = new IndexRoot(_root, 1);
        var job = new IndexJob(indexer, () => [configured]);
        Assert.True((await job.RunAsync(null, None)).Ok);
        Assert.True((await job.RunAsync("[]", None)).Ok);
        Assert.All(indexer.Requests, r => Assert.Equal([configured], r.Roots));
        var inside = Path.Combine(_root, "sub");
        var json = JsonSerializer.Serialize(new[] { new { path = inside, ORGID = 2, exclude = new[] { "docs" } } });
        Assert.True((await job.RunAsync(json, None)).Ok);
        var given = Assert.Single(indexer.Requests[^1].Roots);
        Assert.Equal((inside, 2L, "docs"), (given.Path, given.OrgId, given.Exclude!.Single()));
        // a root the configuration does not name is refused: a job's arguments never widen what the hub walks
        foreach (var path in new[]
                 {
                     _outside, _root + "-sibling", Path.Combine(_root, "..", Path.GetFileName(_outside)),
                     "relative/root"
                 })
        {
            var refused = await job.RunAsync(JsonSerializer.Serialize(new[] { new { path, orgId = 2 } }), None);
            Assert.False(refused.Ok, path);
            Assert.Contains("not a configured index root", refused.Detail, StringComparison.Ordinal);
        }

        var bad = await job.RunAsync("{not json", None);
        Assert.False(bad.Ok);
        Assert.StartsWith("bad arguments", bad.Detail, StringComparison.Ordinal);
        Assert.False((await job.RunAsync("[{\"orgId\": 1}]", None)).Ok); // no path
        Assert.Equal(3, indexer.Requests.Count);
    }

    // a forced full index must be reachable from a job's arguments
    [Fact]
    public async Task IndexJob_ObjectArguments_ForceReachesTheIndexer()
    {
        var indexer = new Recording();
        var job = new IndexJob(indexer, () => [new IndexRoot(_root, 1)]);
        var inside = Path.Combine(_root, "sub");

        Assert.True((await job.RunAsync("{\"force\": true}", None)).Ok);
        Assert.True((await job.RunAsync(
            JsonSerializer.Serialize(new { roots = new[] { new { path = inside, orgId = 2 } }, FORCE = true }),
            None)).Ok);
        Assert.True((await job.RunAsync("{}", None)).Ok);

        Assert.Equal(
            [(true, _root), (true, inside), (false, _root)],
            indexer.Requests.Select(r => (r.Force, Assert.Single(r.Roots).Path)));
    }

    // the object form must not break the list form stored schedules carry
    [Fact]
    public async Task IndexJob_ListArguments_StillParse_WithoutForce()
    {
        var indexer = new Recording();
        var job = new IndexJob(indexer, () => [new IndexRoot(_root, 1)]);
        var inside = Path.Combine(_root, "sub");

        Assert.True((await job.RunAsync(JsonSerializer.Serialize(new[] { new { path = inside, orgId = 2 } }), None))
            .Ok);

        Assert.Equal([(false, inside)], indexer.Requests.Select(r => (r.Force, Assert.Single(r.Roots).Path)));
    }

    // the object form passes the same checks as the list form
    [Fact]
    public async Task IndexJob_ObjectArguments_RefusedLikeTheListForm()
    {
        var indexer = new Recording();
        var job = new IndexJob(indexer, () => [new IndexRoot(_root, 1)]);

        var outside = await job.RunAsync(
            JsonSerializer.Serialize(new { roots = new[] { new { path = _outside, orgId = 2 } }, force = true }), None);
        Assert.False(outside.Ok);
        Assert.Contains("not a configured index root", outside.Detail, StringComparison.Ordinal);
        foreach (var bad in new[] { "{\"force\": \"yes\"}", "\"text\"", "{\"roots\": [{\"orgId\": 1}]}", "{\"rots\": []}" })
            Assert.StartsWith("bad arguments", (await job.RunAsync(bad, None)).Detail, StringComparison.Ordinal);
        Assert.Empty(indexer.Requests);
    }

    [Fact]
    public async Task RepoWatcher_Burst_EveryPathOnce()
    {
        var batches = new List<IReadOnlyList<string>>();
        await using (new RepoWatcher(_root, TimeSpan.FromMilliseconds(500), (b, _) =>
                     {
                         lock (batches)
                         {
                             batches.Add(b);
                         }

                         return Task.CompletedTask;
                     }))
        {
            Directory.CreateDirectory(Path.Combine(_root, "obj"));
            for (var i = 0; i < 20; i++)
                Write($"f{i}.md", "x");
            Write("obj/skipped.md", "x");
            await Poll.UntilAsync(() =>
            {
                lock (batches)
                {
                    return batches.SelectMany(b => b).Count(p => Path.GetFileName(p).StartsWith('f')) >= 20;
                }
            }, "the watcher's batches to carry the 20 written files", TestTimeouts.Hang, None);
        }

        var all = batches.SelectMany(b => b).ToList();
        Assert.All(Enumerable.Range(0, 20), i => Assert.Single(all, p => string.Equals(Path.GetFileName(p), $"f{i}.md", StringComparison.Ordinal)));
        // segments under the root: the random temp root's own name may contain "obj"
        Assert.DoesNotContain(all,
            p => Path.GetRelativePath(_root, p).Split(['\\', '/'], StringSplitOptions.None).Contains("obj", StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GitCommitProbe_RealRepository()
    {
        if (GitOnPath.Value is not { } gitPath || !GitAvailable())
        {
            Assert.Skip(
                "git is not installed here"); // the outcomes without git: FingerprintTests.Git_NotUsable_Unknown_NothingStarted
            return;
        }

        var repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        Git(repo, "init", "-q");
        await File.WriteAllTextAsync(Path.Combine(repo, "a.txt"), "a", TestContext.Current.CancellationToken);
        Git(repo, "add", "a.txt");
        Git(repo, "-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "a");
        var hash = Git(repo, "rev-parse", "HEAD").Trim();
        GitTestContainer.Grant(repo);
        var probe = new GitCommitProbe(
            GitTestContainer.Process(gitPath, Path.Combine(_root, "hub-data", "git-scratch")));
        Assert.Null(await probe.ProblemAsync(None));
        Assert.True(await probe.ExistsAsync(repo, hash, None));
        Assert.True(await probe.ExistsAsync(repo, hash[..7], None));
        Assert.False(await probe.ExistsAsync(repo, "0000000000000000000000000000000000000000", None));
        Assert.False(await probe.ExistsAsync(repo, new string('0', 64),
            None)); // a SHA-256 name is accepted (and missing here)
        await Assert.ThrowsAsync<ArgumentException>(() => probe.ExistsAsync(repo, "HEAD; rm -rf /", None));
        // not a repository: an error, never "gone" - and the repository above it never answers for it (the ceiling)
        var plain = Directory.CreateDirectory(Path.Combine(repo, "plain")).FullName;
        await Assert.ThrowsAsync<InvalidOperationException>(() => probe.ExistsAsync(plain, hash, None));
        Assert.Equal(SourceState.Unknown, Assert.Single(await probe.StatesAsync(plain, [hash], None)).State);
        Assert.Equal(SourceState.Unknown,
            Assert.Single(await probe.StatesAsync(Path.Combine(_root, "no-such-repo"), [hash], None)).State);
        // a run's commits: one process, three outcomes
        var states = await probe.StatesAsync(repo, [hash, hash[..7], new string('0', 40), "HEAD"], None);
        Assert.Equal([SourceState.Present, SourceState.Present, SourceState.Gone, SourceState.Unknown],
            states.Select(s => s.State));
        Assert.Equal((hash, hash[..7]), (states[0].Fingerprint, states[1].Fingerprint));
        // git by its bare name is never started, though this machine has one on PATH
        var bare = new GitCommitProbe(new GitOptions("git"));
        Assert.Equal(SourceState.Unknown, Assert.Single(await bare.StatesAsync(repo, [hash], None)).State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bare.ExistsAsync(repo, hash, None));
        var branch = Git(repo, "rev-parse", "--abbrev-ref", "HEAD").Trim();
        Assert.True(await probe.RefExistsAsync(repo, branch, None));
        Assert.True(await probe.RefExistsAsync(repo, hash, None));
        Assert.False(await probe.RefExistsAsync(repo, "no-such-branch", None));
        foreach (var bad in new[] { "-x", "a..b", "a b", "main~1", "x@{0}", "refs/", "" })
            await Assert.ThrowsAsync<ArgumentException>(() => probe.RefExistsAsync(repo, bad, None));
    }

    private static bool GitAvailable()
    {
        try
        {
            Git(Path.GetTempPath(), "--version");
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private static string Git(string dir, params string[] args)
    {
        return TestGit.Run("git", dir, args).Output;
    }
}
