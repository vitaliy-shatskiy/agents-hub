using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.Sessions;

namespace AgentsHub.Atlas.Tests;

public sealed class SessionSummaryPushTests : IAsyncLifetime
{
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "atlas-sessions-" + Guid.NewGuid().ToString("N"));
    private AtlasTestHost _h = null!;

    private SessionOrgRule Rule => (org, words) =>
        words.Contains("Contoso", StringComparison.OrdinalIgnoreCase) ? _h.Work : org;

    public async ValueTask InitializeAsync()
    {
        _h = await AtlasTestHost.CreateAsync();
        Write("repo/docs/reports/2026-10-15-autonomous-run-abc.md",
            "# Run abc\n## Decisions\n- D1. Gemma replaces e5 for DM-1135 after the recall bench.\n");
        Write("repo/docs/reports/2026-10-15-plan.md", "# Not a session text\nDM-1\n");
        Write("landscape/landscape.config.local.json", """
                                                       {
                                                         "sources": { "hooks": { "settings": false }, "rules": { "registry": false }, "mcp": { "claudeJson": false } },
                                                         "project": { "root": "../repo", "roles": false, "sessions": [ "../repo/docs/reports/*-autonomous-run-*.md" ] }
                                                       }
                                                       """);
    }

    public async ValueTask DisposeAsync()
    {
        await _h.DisposeAsync();
        TempDirs.DeleteTree(_tmp);
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_tmp, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private AtlasSources Sources(IReadOnlySet<string>? keys)
    {
        var map = LandscapeConfig.Read(Path.Combine(_tmp, "landscape", "landscape.config.local.json"), null,
            Path.Combine(_tmp, "home"), _ => null);
        Assert.Empty(map.Problems);
        return new AtlasSources(new AtlasOptions(map.Harness, map.Project, _h.Personal,
            [.. map.Repos.Select(r => new IndexRoot(r, _h.Personal))], ProjectKeys: keys));
    }

    [Fact]
    public async Task Push_TheConfiguredTexts_SessionNodesReferenceTheirTasks()
    {
        var snapshot = AtlasSnapshot.Build(Sources(new HashSet<string>(["DM"], StringComparer.Ordinal)), None);
        var result = await AtlasIngest.IngestAsync(_h.Graph, snapshot, ChangeContext.Owner, None, sessionOrgs: Rule);

        Assert.Empty(result.Errors);
        var slot = Assert.Single(snapshot.Slots, s => s.Origin == SessionSummaryParser.Origin);
        Assert.EndsWith("2026-10-15-autonomous-run-abc.md#1", slot.SourcePath,
            StringComparison.Ordinal);
        var texts = await _h.Graph.SessionTextsAsync([_h.Personal], 10, None);
        var session = Assert.Single(texts);
        Assert.Contains("Gemma replaces e5", session.Json, StringComparison.Ordinal);
        var near = await _h.Graph.NeighborsAsync(session.Ref, 1, null, 10, None);
        Assert.Contains(near, n => n.Node.Ref == new NodeRef("task", "DM-1135"));
    }

    [Fact]
    public async Task Push_ASectionNamingAWorkTerm_LandsInTheWorkOrganisation_TheOthersStayPersonal()
    {
        Write("repo/docs/reports/2026-10-15-autonomous-run-abc.md",
            "# Run abc\n## Decisions\n- D1. Gemma replaces e5.\n## Client\n- the contoso export moved to the nightly batch\n");
        var snapshot = AtlasSnapshot.Build(Sources(null), None);
        var result = await AtlasIngest.IngestAsync(_h.Graph, snapshot, ChangeContext.Owner, None, sessionOrgs: Rule);

        Assert.Empty(result.Errors);
        var personal = await _h.Graph.SessionTextsAsync([_h.Personal], 10, None);
        var work = await _h.Graph.SessionTextsAsync([_h.Work], 10, None);
        Assert.DoesNotContain(personal, s => s.Json!.Contains("contoso", StringComparison.Ordinal));
        Assert.Single(personal, s => s.Json!.Contains("Gemma", StringComparison.Ordinal));
        Assert.Contains("contoso export", Assert.Single(work).Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Push_APersonalSectionThatNowNamesAWorkTerm_MovesToTheWorkOrganisation()
    {
        var first = AtlasSnapshot.Build(Sources(null), None);
        await AtlasIngest.IngestAsync(_h.Graph, first, ChangeContext.Owner, None, sessionOrgs: Rule);
        Assert.Single(await _h.Graph.SessionTextsAsync([_h.Personal], 10, None));

        Write("repo/docs/reports/2026-10-15-autonomous-run-abc.md",
            "# Run abc\n## Decisions\n- D1. Gemma replaces e5 for CONTOSO.\n");
        await AtlasIngest.IngestAsync(_h.Graph, AtlasSnapshot.Build(Sources(null), None), ChangeContext.Owner, None,
            sessionOrgs: Rule);

        Assert.Empty(await _h.Graph.SessionTextsAsync([_h.Personal], 10, None));
    }

    [Fact]
    public async Task Ingest_NoRuleOrAnUndecidableSection_NotWritten_NeverPersonal()
    {
        var snapshot = AtlasSnapshot.Build(Sources(null), None);

        var none = await AtlasIngest.IngestAsync(_h.Graph, snapshot, ChangeContext.Owner, None);
        var undecided = await AtlasIngest.IngestAsync(_h.Graph, snapshot, ChangeContext.Owner, None,
            sessionOrgs: (_, _) => throw new RefusedException("work term organisation 'Gone' does not exist"));

        Assert.Contains(none.Errors, e => e.Contains("no work-term rule", StringComparison.Ordinal));
        Assert.Contains(undecided.Errors, e => e.Contains("'Gone'", StringComparison.Ordinal));
        Assert.Empty(await _h.Graph.SessionTextsAsync([_h.Personal, _h.Work], 10, None));
    }

    [Fact]
    public async Task Push_UnchangedSectionsGoAsKept_AFileNotReadKeepsItsSections()
    {
        Write("repo/docs/reports/2026-10-15-autonomous-run-abc.md", "# Run abc\n## A\n- one\n## B\n- two\n");
        var first = AtlasSnapshot.Build(Sources(null), None);
        await AtlasIngest.IngestAsync(_h.Graph, first, ChangeContext.Owner, None, sessionOrgs: Rule);
        var held = (await _h.Graph.SessionTextsAsync([_h.Personal], 10, None)).ToDictionary(s => s.Ref.Key,
            s => AtlasSessions.StampOf(s.Json!)!);

        Write("repo/docs/reports/2026-10-15-autonomous-run-abc.md", "# Run abc\n## A\n- one\n## B\n- two, edited\n");
        var second = AtlasSessions.Unchanged(AtlasSnapshot.Build(Sources(null), None), held);
        var sessions = second.Slots.Where(s => s.Origin == SessionSummaryParser.Origin).ToList();
        Assert.Equal([true, false], sessions.Select(s => s.Keep));
        Assert.Empty(sessions[0].Edges.Concat<object>(sessions[0].Nodes));
        Assert.Equal(1, AtlasSessions.Sent(second));
        var result = await AtlasIngest.IngestAsync(_h.Graph, second, ChangeContext.Owner, None, sessionOrgs: Rule);
        Assert.Equal(0, result.Dropped);
        var texts = await _h.Graph.SessionTextsAsync([_h.Personal], 10, None);
        Assert.Equal(2, texts.Count);
        Assert.Contains(texts, s => s.Json!.Contains("two, edited", StringComparison.Ordinal));

        var all = AtlasSessions.KeepAll(AtlasSnapshot.Build(Sources(null), None));
        Assert.Equal(0, AtlasSessions.Sent(all));
        Assert.Equal(0,
            (await AtlasIngest.IngestAsync(_h.Graph, all, ChangeContext.Owner, None, sessionOrgs: Rule)).Dropped);
        var unread = new AtlasSnapshot([],
            [
                new AtlasSlot(_h.Personal, SessionSummaryParser.Origin,
                    texts[0].Ref.Key[..texts[0].Ref.Key.IndexOf('#', StringComparison.Ordinal)], [], [], true)
            ],
            0, [], [], []);
        Assert.Equal(0,
            (await AtlasIngest.IngestAsync(_h.Graph, unread, ChangeContext.Owner, None, true, sessionOrgs: Rule))
            .Dropped);
        Assert.Equal(2, (await _h.Graph.SessionTextsAsync([_h.Personal], 10, None)).Count);
    }

    [Fact]
    public void KeepOldest_TheOlderSectionsWait_TheNewestGo()
    {
        Write("repo/docs/reports/2026-10-01-autonomous-run-old.md", "# Old run\n## A\n- old one\n");
        var snapshot = AtlasSnapshot.Build(Sources(null), None);

        var one = AtlasSessions.KeepOldest(snapshot, 1);

        Assert.Equal(2, AtlasSessions.Sent(snapshot));
        Assert.Equal(1, AtlasSessions.Sent(one));
        var sent = Assert.Single(one.Slots, s => s.Origin == SessionSummaryParser.Origin && !s.Keep);
        Assert.Contains("2026-10-15", sent.SourcePath, StringComparison.Ordinal);
        Assert.Equal(0, AtlasSessions.Sent(AtlasSessions.KeepOldest(snapshot, 5)));
    }

    [Fact]
    public async Task Words_TheStampCheckReadsWhatTheWriteReads_ATermOnlyInACommitsRepoPathCounts()
    {
        var session = new NodeRef("session-summary", "/t/run.md#1");
        var commit = new NodeRef("commit", "C:/work/contoso-api@1a2b3c4d");
        var slot = new AtlasSlot(_h.Personal, SessionSummaryParser.Origin, "/t/run.md#1",
            [
                new EdgeDraft(session, "references", commit),
                new EdgeDraft(session, "references", new NodeRef("task", "DM-1"))
            ],
            [new NodeDraft(session, "Run - Done"), new NodeDraft(commit, "1a2b3c4")],
            Attrs: [new NodeAttrDraft(session, "{\"text\":\"merged 1a2b3c4d\"}")]);
        // written personal on purpose (a rule that ignores terms), then read back as the hub's stamp check reads it
        await AtlasIngest.IngestAsync(_h.Graph, new AtlasSnapshot([], [slot], 0, [], [], []), ChangeContext.Owner, None,
            sessionOrgs: (org, _) => org);
        var held = Assert.Single(await _h.Graph.SessionTextsAsync([_h.Personal], 10, None, withReferences: true));

        var write = AtlasSessions.Words(slot);
        var check = AtlasSessions.Words(held.Label, held.Json,
            (held.References ?? []).Select(r => (r.Kind, r.Key, (string?)r.Label)));

        Assert.Contains("contoso-api", write, StringComparison.Ordinal);
        Assert.Equal(write.Split('\n').Order(StringComparer.Ordinal), check.Split('\n').Order(StringComparer.Ordinal));
        Assert.Equal(_h.Work, Rule(_h.Personal, check));
    }

    [Fact]
    public void Push_WithoutTheHubsKeys_NamesNoTask()
    {
        var slot = Assert.Single(AtlasSnapshot.Build(Sources(null), None).Slots,
            s => s.Origin == SessionSummaryParser.Origin);
        Assert.DoesNotContain(slot.Edges, e => e.To.Kind == "task");
    }

    [Fact]
    public void LandscapeConfig_ProjectSessions_ExpandedAsPaths()
    {
        var map = LandscapeConfig.Read(Path.Combine(_tmp, "landscape", "landscape.config.local.json"), null,
            Path.Combine(_tmp, "home"), _ => null);
        Assert.Equal([Path.GetFullPath(Path.Combine(_tmp, "repo", "docs", "reports", "*-autonomous-run-*.md"))],
            map.Project.SessionSources);
    }

    [Fact]
    public async Task Ingest_ASessionSlotWritesOnlyItsOwnSectionAndReferences_NoOtherSlotWritesASession()
    {
        var session = new NodeRef("session-summary", "/t/run.md#1");
        var task = new NodeRef("task", "DM-1");
        var file = new NodeRef("file", "/t/a.md");
        const string O = SessionSummaryParser.Origin;
        var good = new AtlasSlot(_h.Personal, O, "/t/run.md#1",
            [
                new EdgeDraft(session, "references", task),
                new EdgeDraft(session, "references", new NodeRef("fact", "F-3"))
            ],
            [new NodeDraft(session, "Run - Done"), new NodeDraft(file, "a.md")],
            Attrs: [new NodeAttrDraft(session, "{\"text\":\"done\"}")]);
        var other = new NodeRef("session-summary", "/t/run.md#2");
        var cases = new[]
        {
            good with { Nodes = [new NodeDraft(task, "Another title")] },
            good with { Attrs = [new NodeAttrDraft(new NodeRef("fact", "F-3"), "{}")] },
            good with { Edges = [new EdgeDraft(session, "cites", file)] },
            good with { Edges = [new EdgeDraft(task, "references", session)] },
            good with { Edges = [new EdgeDraft(session, "references", new NodeRef("hook", "Stop:x"))] },
            good with { Nodes = [new NodeDraft(other, "Run - Other")] },
            good with { Attrs = [new NodeAttrDraft(other, "{}")] },
            good with { Edges = [new EdgeDraft(other, "references", task)] },
            good with { SourcePath = "/t/run.md", Edges = [], Nodes = [], Attrs = [] },
            new AtlasSlot(_h.Personal, "parser:skills", "/t/SKILL.md", [], [new NodeDraft(session, "x")]),
            new AtlasSlot(_h.Personal, "parser:skills", "/t/SKILL.md",
                [new EdgeDraft(new NodeRef("skill", "s"), "references", task)], [])
        };
        foreach (var bad in cases)
        {
            var ex = await Assert.ThrowsAsync<RefusedException>(() =>
                AtlasIngest.IngestAsync(_h.Graph, new AtlasSnapshot([], [bad], 0, [], [], []), ChangeContext.Owner,
                    None, sessionOrgs: Rule));
            Assert.Contains("nothing was written", ex.Message, StringComparison.Ordinal);
        }

        Assert.Null(await _h.Graph.NodeAsync(session, None));

        var result = await AtlasIngest.IngestAsync(_h.Graph, new AtlasSnapshot([], [good], 0, [], [], []),
            ChangeContext.Owner, None, sessionOrgs: Rule);
        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Added);
        Assert.Equal("Run - Done", (await _h.Graph.NodeAsync(session, None))!.Label);
    }
}