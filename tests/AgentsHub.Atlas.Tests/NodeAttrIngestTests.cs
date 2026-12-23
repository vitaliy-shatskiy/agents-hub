using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Atlas.Tests;

public sealed class NodeAttrIngestTests
{
    private const string Hooks = "parser:settings-hooks";
    private const string Skills = "parser:skills";
    private const string Probe = "parser:deploy-probe";
    private const string Settings = "/t/settings.json";

    private static readonly NodeRef Hook = new("hook", "Stop:x");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef Script(string name)
    {
        return new NodeRef("script", $"/t/{name}.js");
    }

    private static NodeRef FileOf(string name)
    {
        return new NodeRef("file", $"/t/{name}");
    }

    private static AtlasSlot Big(AtlasTestHost h)
    {
        return new AtlasSlot(h.Personal, Hooks, Settings,
            [
                new EdgeDraft(Hook, "runs", Script("a"), 1, 4), new EdgeDraft(Hook, "runs", Script("b"), 1, 5),
                new EdgeDraft(Hook, "runs", Script("c"), 1, 6)
            ], [],
            Attrs: [new NodeAttrDraft(Hook, """{"event":"Stop","order":1}""", 3)]);
    }

    private static AtlasSlot Small(AtlasTestHost h)
    {
        return new AtlasSlot(h.Personal, Skills, "/t/SKILL.md",
            [new EdgeDraft(new NodeRef("skill", "steep"), "implements", FileOf("SKILL.md"))], [],
            Attrs: [new NodeAttrDraft(new NodeRef("skill", "steep"), """{"description":"tea"}""")]);
    }

    private static AtlasSlot Git(AtlasTestHost h)
    {
        return new AtlasSlot(h.Personal, Probe, "git:C:/t/repo", [], [],
            Attrs: [new NodeAttrDraft(new NodeRef("repo", "C:/t/repo"), """{"lastCommitAt":"2026-10-01"}""")]);
    }

    private static Task<AtlasIngestResult> PushAsync(AtlasTestHost h, params AtlasSlot[] slots)
    {
        return PushAsync(h, false, slots);
    }

    private static Task<AtlasIngestResult> PushAsync(AtlasTestHost h, bool allowLargeDrop, params AtlasSlot[] slots)
    {
        return AtlasIngest.IngestAsync(h.Graph, new AtlasSnapshot([], slots, 0, [], [], [], null, h.Personal),
            ChangeContext.Owner, Ct, allowLargeDrop);
    }

    private static Task<List<GraphNodeAttr>> AttrsAsync(AtlasTestHost h)
    {
        return h.Db.Reader.ReadAsync<GraphDbContext, List<GraphNodeAttr>>(
            (db, c) => db.NodeAttrs.AsNoTracking().Where(a => !a.IsRemoved).OrderBy(a => a.Id).ToListAsync(c), Ct);
    }

    private static Task<IReadOnlyList<ParsedSlot>> SlotsAsync(AtlasTestHost h)
    {
        return h.Graph.ParsedSourcesOfAsync([.. AtlasIngest.Origins], Ct);
    }

    [Fact]
    public async Task Push_WritesAttrs_ARePushWritesNothing()
    {
        await using var h = await AtlasTestHost.CreateAsync();

        var first = await PushAsync(h, Big(h), Small(h), Git(h));
        var seen = (await h.Db.LogAsync()).Count;
        var again = await PushAsync(h, Big(h), Small(h), Git(h));

        Assert.Empty(first.Errors);
        Assert.Equal((3, 4, 0, 0), (first.Slots, first.Added, first.Removed, first.Dropped));
        Assert.Equal((3, 0, 0, 0), (again.Slots, again.Added, again.Removed, again.Dropped));
        Assert.Equal(seen, (await h.Db.LogAsync()).Count);
        Assert.Equal(
            ["""{"event":"Stop","order":1}""", """{"description":"tea"}""", """{"lastCommitAt":"2026-10-01"}"""],
            (await AttrsAsync(h)).Select(a => a.Json), StringComparer.Ordinal);
    }

    [Fact]
    public async Task CatchUp_DropsAttrsWithTheSlot()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushAsync(h, Big(h), Small(h));

        var after = await PushAsync(h, Big(h));

        Assert.Empty(after.Errors);
        Assert.Equal((1, 1), (after.Dropped, after.Removed));
        var left = Assert.Single(await AttrsAsync(h));
        Assert.Equal((Hooks, Settings), (left.Origin, left.SourcePath));
        Assert.Equal([new ParsedSlot(Hooks, Settings, 3, 1)], await SlotsAsync(h));
    }

    [Fact]
    public async Task CatchUp_DropsAnAttrOnlySlot()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushAsync(h, Big(h), Git(h));
        Assert.Contains(new ParsedSlot(Probe, "git:C:/t/repo", 0, 1),
            await SlotsAsync(h));

        var after = await PushAsync(h, Big(h));
        var third = await PushAsync(h, Big(h));

        Assert.Empty(after.Errors);
        Assert.Equal((1, 0), (after.Dropped, third.Dropped));
        Assert.Equal(Settings, Assert.Single(await AttrsAsync(h)).SourcePath);
        Assert.Equal([new ParsedSlot(Hooks, Settings, 3, 1)], await SlotsAsync(h));
    }

    [Fact]
    public async Task CatchUp_ASlotThatKeepsItsEdges_LosesTheAttrsThePushNoLongerHolds()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushAsync(h, Big(h));

        await Assert.ThrowsAsync<RefusedException>(() => PushAsync(h, Big(h) with { Attrs = null }));
        await PushAsync(h, true, Big(h) with { Attrs = null });

        Assert.Empty(await AttrsAsync(h));
        Assert.Equal([new ParsedSlot(Hooks, Settings, 3)], await SlotsAsync(h));
    }

    [Fact]
    public async Task LargeDrop_CountsAttrRows()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var one = new AtlasSlot(h.Personal, Hooks, Settings, [new EdgeDraft(Hook, "runs", Script("a"))], []);
        var facts = new AtlasSlot(h.Personal, Probe, "probe:pc", [], [], Attrs:
        [
            new NodeAttrDraft(FileOf("a"), """{"state":"observed"}"""),
            new NodeAttrDraft(FileOf("b"), """{"state":"observed"}"""),
            new NodeAttrDraft(FileOf("c"), """{"state":"observed"}""")
        ]);
        await PushAsync(h, one, facts);

        var ex = await Assert.ThrowsAsync<RefusedException>(() => PushAsync(h, one));

        Assert.Contains("would drop 0 of the hub's 1 Atlas edges and 3 of its 3 attribute rows", ex.Message,
            StringComparison.Ordinal);
        Assert.Contains("nothing was written", ex.Message, StringComparison.Ordinal);
        Assert.Equal(3, (await AttrsAsync(h)).Count);
        var thinner = facts with { Attrs = [facts.Attrs![0], facts.Attrs[1]] };
        Assert.Equal(new ParsedSlot(Probe, "probe:pc", 0, 3), (await SlotsAsync(h))[^1]);
        await PushAsync(h, one, thinner);
        Assert.Equal(2, (await AttrsAsync(h)).Count);
        await PushAsync(h, one, facts);
        await Assert.ThrowsAsync<RefusedException>(() => PushAsync(h, one, facts with { Attrs = [] }));
        var allowed = await PushAsync(h, true, one);
        Assert.Equal((1, 0), (allowed.Dropped, (await AttrsAsync(h)).Count));
    }

    [Fact]
    public async Task LargeDrop_EveryEdgeLost_IsRefused_HoweverManyAttrRowsStay()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var ten = new AtlasSlot(h.Personal, Hooks, Settings,
            [.. Enumerable.Range(0, 10).Select(i => new EdgeDraft(Hook, "runs", Script($"s{i}")))], []);
        var thirty = new AtlasSlot(h.Personal, Probe, "probe:pc", [], [],
            Attrs:
            [
                .. Enumerable.Range(0, 30).Select(i => new NodeAttrDraft(FileOf($"f{i}"), """{"state":"observed"}"""))
            ]);
        await PushAsync(h, ten, thirty);

        var ex = await Assert.ThrowsAsync<RefusedException>(() => PushAsync(h, ten with { Edges = [] }, thirty));

        Assert.Contains("would drop 10 of the hub's 10 Atlas edges and 0 of its 30 attribute rows", ex.Message,
            StringComparison.Ordinal);
        Assert.Equal((10, 30), ((await SlotsAsync(h)).Sum(s => s.Edges), (await SlotsAsync(h)).Sum(s => s.Attrs)));
        // half of a class is not more than half
        var half = await PushAsync(h, ten with { Edges = [.. ten.Edges.Take(5)] },
            thirty with { Attrs = [.. thirty.Attrs!.Take(15)] });
        Assert.Equal((5, 15), (half.Removed, (await AttrsAsync(h)).Count));
    }

    [Fact]
    public async Task Ingest_RefusesUnlistedKind()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var nine = new[]
        {
            "system", "container", "component", "scenario", "service", "account", "directory", "endpoint",
            "registry-key"
        };

        AtlasSlot Of(string kind)
        {
            return new AtlasSlot(h.Personal, Skills, "/t/SKILL.md",
                [new EdgeDraft(new NodeRef("skill", "steep"), "references", new NodeRef(kind, "k"))], []);
        }

        foreach (var unlisted in (string[])["guard", "doc", "card-ref", "made-up"])
        {
            var ex = await Assert.ThrowsAsync<RefusedException>(() => PushAsync(h, Of(unlisted)));
            Assert.Contains("nothing was written", ex.Message, StringComparison.Ordinal);
        }

        Assert.Empty(await SlotsAsync(h));
        Assert.Subset(NodeKinds.All.ToHashSet(StringComparer.Ordinal), AtlasIngest.NodeKinds.ToHashSet(StringComparer.Ordinal));
        foreach (var kind in nine)
            Assert.Contains(kind, AtlasIngest.NodeKinds);
        var result = await PushAsync(h, true, [.. nine.Select((k, i) => Of(k) with { SourcePath = $"/t/{i}/SKILL.md" })]);
        Assert.Equal((9, 9), (result.Slots, result.Added));
    }

    [Theory]
    [InlineData("task", "DM-1")]
    [InlineData("fact", "F-1")]
    [InlineData("card", "C:/memory/card.md")]
    public async Task Ingest_AttrOfATask_Refused(string kind, string key)
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var bad = new AtlasSlot(h.Personal, Skills, "/t/SKILL.md", [], [],
            Attrs: [new NodeAttrDraft(new NodeRef(kind, key), """{"owner":"the push"}""")]);

        var ex = await Assert.ThrowsAsync<RefusedException>(() => PushAsync(h, Big(h), bad));

        Assert.Contains("nothing was written", ex.Message, StringComparison.Ordinal);
        Assert.Contains($"{kind}:{key}", ex.Message, StringComparison.Ordinal);
        Assert.Empty(await SlotsAsync(h));
        Assert.Empty(await AttrsAsync(h));
        Assert.Null(await h.Graph.NodeAsync(new NodeRef(kind, key), Ct));
    }

    [Fact]
    public async Task Ingest_NonParserOrigin_Accepted_UnknownRefused()
    {
        await using var h = await AtlasTestHost.CreateAsync();

        var result = await PushAsync(h, false, Git(h));

        Assert.Empty(result.Errors);
        Assert.Equal(1, result.Slots);
        Assert.Single(await AttrsAsync(h));
        Assert.Equal(["parser:deploy-probe"], AtlasIngest.NonParserOrigins);
        Assert.Subset(AtlasIngest.Origins.ToHashSet(StringComparer.Ordinal), AtlasIngest.NonParserOrigins.ToHashSet(StringComparer.Ordinal));
        foreach (var origin in (string[])["parser:overlay-commits", "parser:made-up", "parser:path"])
        {
            var ex = await Assert.ThrowsAsync<RefusedException>(() => PushAsync(h, Git(h) with { Origin = origin }));
            Assert.Contains(origin, ex.Message, StringComparison.Ordinal);
        }

        Assert.Single(await AttrsAsync(h));
    }

    [Fact]
    public async Task Ingest_AnAttrOverItsCap_RefusesThatSlotWithItsPath_TheOthersAreWritten()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var huge = Small(h) with
        {
            Attrs =
            [
                new NodeAttrDraft(new NodeRef("skill", "steep"),
                    "{\"v\":\"" + new string('a', AttrJson.MaxNodeBytes) + "\"}")
            ]
        };

        var result = await PushAsync(h, Big(h), huge);

        Assert.Contains("/t/SKILL.md", Assert.Single(result.Errors), StringComparison.Ordinal);
        Assert.Equal(1, result.Slots);
        Assert.Equal([new ParsedSlot(Hooks, Settings, 3, 1)], await SlotsAsync(h));
    }

    [Fact]
    public void Build_KeepsTheParsersAttrs_AndPassesAList()
    {
        var tmp = Directory.CreateTempSubdirectory("atlas-attrs-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(tmp, "Tea.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
            var sources = new AtlasSources(new AtlasOptions(new HarnessOptions(tmp), new ProjectOptions(), 1,
                [new IndexRoot(tmp, 1)]), [new Attributing()]);

            var snapshot = AtlasSnapshot.Build(sources, Ct);

            var slot = Assert.Single(snapshot.Slots, s => string.Equals(s.Origin, "parser:attr-test", StringComparison.Ordinal));
            var attr = Assert.Single(slot.Attrs!);
            Assert.Equal((new NodeRef("file", slot.SourcePath), """{"sdk":true}""", 1),
                (attr.Node, attr.Json, attr.Line));
            Assert.Equal(("""{"quiet":true}""", 2), (Assert.Single(slot.Edges).Attrs, Assert.Single(slot.Edges).Line));
            Assert.True(snapshot.Slots.Count > 1);
            Assert.All(snapshot.Slots, s => Assert.NotNull(s.Attrs));
        }
        finally
        {
            TempDirs.DeleteTree(tmp);
        }
    }

    private sealed class Attributing : IGraphParser
    {
        public string Name => "attr-test";

        public bool Accepts(string path)
        {
            return path.EndsWith(".csproj", StringComparison.Ordinal);
        }

        public ParseResult Parse(ParseInput input)
        {
            var file = new NodeRef("file", input.Path);
            return new ParseResult([],
                [
                    new EdgeDraft(file, "references", new NodeRef("file", input.Path + ".user"), 1, 2,
                        """{"quiet":true}""")
                ],
                [new NodeAttrDraft(file, """{"sdk":true}""", 1)]);
        }
    }
}