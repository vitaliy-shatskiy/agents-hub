using System.Reflection;
using AgentsHub.Graph;
using AgentsHub.Graph.Parsing.Sessions;

namespace AgentsHub.Atlas.Tests;

/// <summary>
///     What a push may not name. The graph of these tests fails on any call, so a refusal comes before the first read or
///     write: one bad slot refuses the good one beside it too.
/// </summary>
public sealed class AtlasIngestRefusalTests
{
    private const string Section = "/t/run.md#1";

    private static readonly NodeRef Hook = new("hook", "Stop:x");
    private static readonly NodeRef Script = new("script", "/t/x.js");
    private static readonly NodeRef Skill = new("skill", "steep");
    private static readonly NodeRef HubTask = new("task", "DM-1");
    private static readonly NodeRef Session = new("session-summary", Section);
    private static readonly NodeRef OtherSession = new("session-summary", "/t/run.md#2");

    private static readonly AtlasSlot Good = new(1, "parser:settings-hooks", "/t/settings.json",
        [new EdgeDraft(Hook, "runs", Script)], []);

    private static readonly AtlasSlot GoodSession = new(1, SessionSummaryParser.Origin, Section,
        [new EdgeDraft(Session, "references", HubTask)], [new NodeDraft(Session, "Run - Done")],
        Attrs: [new NodeAttrDraft(Session, "{}")]);

    private static readonly Dictionary<string, AtlasSlot> SessionSlots = new(StringComparer.Ordinal)
    {
        ["labels a task"] = GoodSession with { Nodes = [new NodeDraft(HubTask, "Another title")] },
        ["attributes of a fact"] = GoodSession with { Attrs = [new NodeAttrDraft(new NodeRef("fact", "F-3"), "{}")] },
        ["cites a file"] =
            GoodSession with { Edges = [new EdgeDraft(Session, "cites", new NodeRef("file", "/t/a.md"))] },
        ["a reference from a task"] = GoodSession with { Edges = [new EdgeDraft(HubTask, "references", Session)] },
        ["a reference to a hook"] = GoodSession with { Edges = [new EdgeDraft(Session, "references", Hook)] },
        ["labels another section"] = GoodSession with { Nodes = [new NodeDraft(OtherSession, "Run - Other")] },
        ["attributes of another section"] = GoodSession with { Attrs = [new NodeAttrDraft(OtherSession, "{}")] },
        ["a reference from another section"] =
            GoodSession with { Edges = [new EdgeDraft(OtherSession, "references", HubTask)] },
        ["no section in the path"] = GoodSession with { SourcePath = "/t/run.md", Edges = [], Nodes = [], Attrs = [] },
        ["another parser labels a section"] = Skills([], [new NodeDraft(Session, "x")]),
        ["another parser references a task"] = Skills([new EdgeDraft(Skill, "references", HubTask)])
    };

    public static TheoryData<string> SessionCases => [.. SessionSlots.Keys];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AtlasSlot Skills(IReadOnlyList<EdgeDraft> edges, IReadOnlyList<NodeDraft>? nodes = null,
        IReadOnlyList<NodeAttrDraft>? attrs = null)
    {
        return new AtlasSlot(1, "parser:skills", "/t/SKILL.md", edges, nodes ?? [], Attrs: attrs);
    }

    private static Task IngestAsync(params AtlasSlot[] slots)
    {
        return AtlasIngest.IngestAsync(DispatchProxy.Create<IGraphService, UntouchedGraph>(),
            new AtlasSnapshot([], slots, 0, [], [], []), ChangeContext.Owner, Ct, sessionOrgs: (org, _) => org);
    }

    private static async Task<string> RefusedAsync(AtlasSlot bad)
    {
        return (await Assert.ThrowsAsync<RefusedException>(() => IngestAsync(Good, bad))).Message;
    }

    [Theory]
    [InlineData("parser:fact-path")]
    [InlineData("parser:path")]
    [InlineData("parser:made-up")]
    [InlineData("parser:overlay-commits")] // the hub's own: no push sends it
    public async Task Ingest_AnOriginNoAtlasParserWrites_RefusedByName(string origin)
    {
        var message = await RefusedAsync(Good with { Origin = origin });

        Assert.StartsWith($"origin {origin} (/t/settings.json) is not an Atlas parser's", message,
            StringComparison.Ordinal);
    }

    /// <summary>Wherever the slot names such a node: as a node, an edge's end or an attribute row.</summary>
    [Theory]
    [InlineData("task")]
    [InlineData("fact")]
    [InlineData("card")]
    [InlineData("guard")]
    [InlineData("doc")]
    [InlineData("card-ref")]
    [InlineData("made-up")]
    public async Task Ingest_ANodeKindNoAtlasParserWrites_Refused(string kind)
    {
        var node = new NodeRef(kind, "K-1");
        AtlasSlot[] naming =
        [
            Skills([], [new NodeDraft(node, "text")]), Skills([new EdgeDraft(Skill, "references", node)]),
            Skills([new EdgeDraft(node, "references", Skill)]), Skills([], attrs: [new NodeAttrDraft(node, "{}")])
        ];

        foreach (var slot in naming)
            Assert.Equal(
                $"/t/SKILL.md: parser:skills: node {node} is of a kind no Atlas parser writes; nothing was written",
                await RefusedAsync(slot));
    }

    [Fact]
    public async Task Ingest_AnEdgeKindNoAtlasParserWrites_Refused()
    {
        Assert.Equal("/t/SKILL.md: parser:skills: edge kind holds is not an Atlas parser's; nothing was written",
            await RefusedAsync(Skills([new EdgeDraft(Hook, "holds", Script)])));
    }

    /// <summary>A session slot writes only its own section and references from it; no other slot writes a session.</summary>
    [Theory]
    [MemberData(nameof(SessionCases))]
    public async Task Ingest_BesideASessionsOwnSection_Refused(string slot)
    {
        Assert.EndsWith("; nothing was written", await RefusedAsync(SessionSlots[slot]), StringComparison.Ordinal);
    }

    /// <summary>The control: the good slots are stopped by nothing but the graph of these tests.</summary>
    [Fact]
    public async Task Ingest_GoodSlots_ReachTheGraph()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => IngestAsync(Good, GoodSession));
    }
}
