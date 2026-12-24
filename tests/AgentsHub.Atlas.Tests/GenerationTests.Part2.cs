using System.Text.Json;
using AgentsHub.Atlas.Domain;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas.Tests;

public sealed partial class GenerationTests
{
    [Fact]
    public async Task Refresh_ThatWrote_IsAGeneration_CountedOnlyForASingleOrg_ANoOpRefreshIsNone()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var tmp = Directory.CreateTempSubdirectory("atlas-gen-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(tmp, "A"));
            Directory.CreateDirectory(Path.Combine(tmp, "B"));
            await File.WriteAllTextAsync(Path.Combine(tmp, "A", "A.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup><ProjectReference Include=\"..\\B\\B.csproj\" /></ItemGroup>\n</Project>\n", Ct);
            await File.WriteAllTextAsync(Path.Combine(tmp, "B", "B.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n", Ct);
            var sources = new AtlasSources(new AtlasOptions(new HarnessOptions(tmp), new ProjectOptions(), h.Personal,
                [new IndexRoot(tmp, h.Work)]));
            var indexer = new Indexer(h.Graph, h.Ubt, sources.Parsers, [], [], sources.Snapshots);

            await new AtlasRefreshJob(indexer, sources, h.Generations).RunAsync(null, Ct);

            // a run over a work tree and the personal harness cannot split its totals: every scope sees that it ran, and no number
            foreach (var scope in (long[][])[[h.Personal], [h.Work], [h.Personal, h.Work]])
            {
                var seen = Assert.Single((await h.Generations.PageAsync(scope, null, 10, Ct)).Items);
                Assert.Equal((AtlasGeneration.ByRefresh, false, 0, 0), (seen.By, seen.Counted, seen.Slots, seen.Added));
                Assert.Equal(AtlasViews.Of(sources.Parsers.Select(x => "parser:" + x.Name)), seen.Views);
                Assert.Contains(AtlasView.Matrix, seen.Views);
            }

            Assert.Equal(2, await h.Db.ScalarAsync("SELECT count(*) FROM atlas_GenerationOrg WHERE Counted = 0"));
            var again = await new AtlasRefreshJob(indexer, sources, h.Generations).RunAsync(null, Ct);
            Assert.Equal(1, await GenerationRowsAsync(h));
            Assert.Contains("+0/-0 edges", again.Detail, StringComparison.Ordinal);
            await File.WriteAllTextAsync(Path.Combine(tmp, "B", "B.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup><ProjectReference Include=\"..\\A\\A.csproj\" /></ItemGroup>\n</Project>\n", Ct);
            await new AtlasRefreshJob(indexer, sources).RunAsync(null, Ct);
            Assert.Equal(1, await GenerationRowsAsync(h));

            var workOnly = new AtlasSources(new AtlasOptions(new HarnessOptions(tmp), new ProjectOptions(), h.Work,
                [new IndexRoot(tmp, h.Work)]));
            await File.WriteAllTextAsync(Path.Combine(tmp, "B", "B.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n", Ct);
            await new AtlasRefreshJob(new Indexer(h.Graph, h.Ubt, workOnly.Parsers, [], [], workOnly.Snapshots),
                workOnly, h.Generations).RunAsync(null, Ct);
            var counted = (await h.Generations.PageAsync([h.Work], null, 1, Ct)).Items[0];
            Assert.Equal((true, 1), (counted.Counted, counted.Removed));
            Assert.DoesNotContain(counted.Id,
                (await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items.Select(g => g.Id));
        }
        finally
        {
            TempDirs.DeleteTree(tmp);
        }
    }

    [Fact]
    public async Task Refresh_ThatChangedOnlyNodeAttrs_IsAGeneration_OneThatChangedNothingIsNone()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var tmp = Directory.CreateTempSubdirectory("atlas-gen-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(tmp, "A"));
            var file = Path.Combine(tmp, "A", "A.csproj");
            await File.WriteAllTextAsync(file, "first\n", Ct);
            var sources = new AtlasSources(new AtlasOptions(new HarnessOptions(tmp), new ProjectOptions(), h.Personal,
                [new IndexRoot(tmp, h.Personal)]));
            var indexer = new Indexer(h.Graph, h.Ubt, [new AttrsOnly()], [], [], sources.Snapshots);

            await new AtlasRefreshJob(indexer, sources, h.Generations).RunAsync(null, Ct);
            Assert.Equal(1,
                await h.Db.ScalarAsync(
                    "SELECT count(*) FROM graph_NodeAttr WHERE Origin = 'parser:attrs-only' AND IsRemoved = 0"));
            Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Edge"));
            Assert.Equal(1, await GenerationRowsAsync(h));

            await new AtlasRefreshJob(indexer, sources, h.Generations).RunAsync(null, Ct);
            Assert.Equal(1, await GenerationRowsAsync(h));

            await File.WriteAllTextAsync(file, "second, longer\n", Ct);
            await new AtlasRefreshJob(new Indexer(h.Graph, h.Ubt, [new AttrsOnly()], [], [], sources.Snapshots),
                sources, h.Generations).RunAsync(null, Ct);
            Assert.Equal(2, await GenerationRowsAsync(h));
            Assert.Equal(1,
                await h.Db.ScalarAsync(
                    "SELECT count(*) FROM graph_NodeAttr WHERE Origin = 'parser:attrs-only' AND Json LIKE '%second%'"));
        }
        finally
        {
            TempDirs.DeleteTree(tmp);
        }
    }

    [Fact]
    public async Task RefreshFailingAfterItWrote_StillAGeneration_WithoutANumber_ARunThatWroteNothingIsNone()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var tmp = Directory.CreateTempSubdirectory("atlas-gen-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(tmp, "A"));
            Directory.CreateDirectory(Path.Combine(tmp, "B"));
            await File.WriteAllTextAsync(Path.Combine(tmp, "A", "A.csproj"), "<Project />\n", Ct);
            await File.WriteAllTextAsync(Path.Combine(tmp, "B", "B.csproj"), "<Project />\n", Ct);
            var sources = new AtlasSources(new AtlasOptions(new HarnessOptions(tmp), new ProjectOptions(), h.Personal,
                [new IndexRoot(tmp, h.Personal)]));

            using var stopping = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new AtlasRefreshJob(new Indexer(h.Graph, h.Ubt, [new CutShort(stopping)], [], [], sources.Snapshots),
                    sources, h.Generations).RunAsync(null, stopping.Token));

            var generation = Assert.Single((await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items);
            Assert.Equal((AtlasGeneration.ByRefresh, false, 1),
                (generation.By, generation.Counted, generation.Problems));
            Assert.Equal(1,
                await h.Db.ScalarAsync(
                    "SELECT count(*) FROM graph_Edge WHERE Origin = 'parser:cut-short' AND IsRemoved = 0"));

            await using var fresh = await AtlasTestHost.CreateAsync();
            var freshSources = new AtlasSources(new AtlasOptions(new HarnessOptions(tmp), new ProjectOptions(),
                fresh.Personal, [new IndexRoot(tmp, fresh.Personal)]));
            using var stopped = new CancellationTokenSource();
            await stopped.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new AtlasRefreshJob(
                        new Indexer(fresh.Graph, fresh.Ubt, [new CutShort(stopped)], [], [], freshSources.Snapshots),
                        freshSources, fresh.Generations)
                    .RunAsync(null, stopped.Token));
            Assert.Equal(0, await GenerationRowsAsync(fresh));

            using var inside = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new AtlasRefreshJob(
                        new Indexer(fresh.Graph, fresh.Ubt, [new CutShort(inside, 1)], [], [], freshSources.Snapshots),
                        freshSources, fresh.Generations)
                    .RunAsync(null, inside.Token));
            Assert.Equal(0, await GenerationRowsAsync(fresh));
            Assert.Equal(0, await fresh.Db.ScalarAsync("SELECT count(*) FROM graph_Edge"));
        }
        finally
        {
            TempDirs.DeleteTree(tmp);
        }
    }

    private sealed class FixedRun(IndexRun run) : IIndexer
    {
        public Task<IndexRun> IndexAsync(IndexRequest request, ChangeContext ctx, CancellationToken ct)
        {
            return Task.FromResult(run);
        }
    }

    private sealed class AttrsOnly : IGraphParser
    {
        public string Name => "attrs-only";

        public bool Accepts(string path)
        {
            return path.EndsWith(".csproj", StringComparison.Ordinal);
        }

        public ParseResult Parse(ParseInput input)
        {
            return new ParseResult([], [],
            [
                new NodeAttrDraft(new NodeRef("file", input.Path),
                    JsonSerializer.Serialize(new { text = input.Text.Trim() }))
            ]);
        }
    }

    /// <summary>
    ///     An edge per file; while file number <paramref name="at" /> is parsed the hub begins to stop (the run's token is
    ///     cancelled),
    ///     so that file's write is cut short, as a shutdown inside the run would cut it.
    /// </summary>
    private sealed class CutShort(CancellationTokenSource stopping, int at = 2) : IGraphParser
    {
        private int _parsed;

        public string Name => "cut-short";

        public bool Accepts(string path)
        {
            return path.EndsWith(".csproj", StringComparison.Ordinal);
        }

        public ParseResult Parse(ParseInput input)
        {
            if (++_parsed == at)
                stopping.Cancel();
            return new ParseResult([],
            [
                new EdgeDraft(new NodeRef("file", input.Path), "references", new NodeRef("file", input.Path + ".user"))
            ]);
        }
    }
}
