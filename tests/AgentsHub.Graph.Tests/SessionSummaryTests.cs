using System.Text.Json;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Sessions;

namespace AgentsHub.Graph.Tests;

/// <summary>The <c>session-summary</c> parser and the store's scoped read of its nodes.</summary>
public sealed class SessionSummaryTests
{
    private const string Ledger = "/repo/docs/reports/2026-10-15-autonomous-run-abc.md";

    private const string Text = """
                                # Autonomous run abc (15.10.2026)

                                | Field | Value |
                                |---|---|
                                | Deadline | 22:30 |

                                ## Done
                                - 06:56 Armed. DEMO-12 merged; see docs/plan.md and repo@1a2b3c4d; commit 9f8e7d6c is another repository's.
                                - 07:02 Review of APP-3: FIX-THEN-SHIP. XX-5 is no project's key; F-7 still holds.

                                ```
                                ## not a heading in a fence
                                ```

                                ## Decisions taken without the owner
                                - D1. Gemma replaces e5 (DEMO-1135): measured recall.
                                """;

    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly HashSet<string> Keys = ["DEMO", "APP"];

    private static ParseResult Parse(string text = "", string path = Ledger)
    {
        return new SessionSummaryParser(["/repo/docs/reports/*-autonomous-run-*.md"]).Parse(new ParseInput(path,
            text.Length > 0 ? text : Text, 1, Keys, "/repo"));
    }

    private static JsonElement Attrs(ParseResult r, int n)
    {
        return JsonElement.Parse(r.Attrs!.Single(a => a.Node.Key == $"{Ledger}#{n}").Json);
    }

    [Fact]
    public void Parse_OneNodePerSection_LabelsWordsAndDate()
    {
        var r = Parse();

        var sessions = r.Nodes.Where(n => n.Ref.Kind == NodeKinds.SessionSummary).ToList();
        Assert.Equal([$"{Ledger}#1", $"{Ledger}#2", $"{Ledger}#3"], sessions.Select(n => n.Ref.Key));
        Assert.Equal(
            [
                "Autonomous run abc (15.10.2026)", "Autonomous run abc (15.10.2026) - Done",
                "Autonomous run abc (15.10.2026) - Decisions taken without the owner"
            ],
            sessions.Select(n => n.Label));
        var done = Attrs(r, 2);
        Assert.Equal("2026-10-15", done.GetProperty("date").GetString());
        Assert.Equal("Done", done.GetProperty("heading").GetString());
        Assert.Equal(Ledger, done.GetProperty("source").GetString());
        Assert.Equal(8, done.GetProperty("line").GetInt32()); // the section's first line after its heading
        Assert.Contains("06:56 Armed.", done.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Contains("## not a heading in a fence", done.GetProperty("text").GetString(),
            StringComparison.Ordinal); // a fence holds no heading
        Assert.Equal(JsonValueKind.Null, Attrs(r, 1).GetProperty("heading").ValueKind);
    }

    [Fact]
    public void Parse_ReferencesWhatASectionNames_NeverCites()
    {
        var r = Parse();

        Assert.All(r.Edges, e => Assert.Equal(EdgeKinds.References, e.Kind));
        Assert.All(r.Edges, e => Assert.Equal(NodeKinds.SessionSummary, e.From.Kind));
        var done = r.Edges.Where(e => e.From.Key == $"{Ledger}#2").Select(e => (e.To.Kind, e.To.Key, e.Line)).ToList();
        Assert.Contains((NodeKinds.Task, "DEMO-12", 8), done);
        Assert.Contains((NodeKinds.Task, "APP-3", 9), done);
        Assert.Contains((NodeKinds.Fact, "F-7", 9), done);
        Assert.Contains((NodeKinds.File, "/repo/docs/plan.md", 8), done);
        Assert.Contains((NodeKinds.Commit, "/repo@1a2b3c4d", 8), done);
        Assert.DoesNotContain(done,
            d => d.Key.EndsWith("9f8e7d6c", StringComparison.Ordinal)); // a bare commit: not tied to this repository
        Assert.DoesNotContain(done, d => d.Key == "XX-5"); // not a project key: no task id
        Assert.Equal([(NodeKinds.Task, "DEMO-1135")],
            r.Edges.Where(e => e.From.Key == $"{Ledger}#3").Select(e => (e.To.Kind, e.To.Key)));
    }

    [Fact]
    public void Parse_ALongSection_CutIntoPartsUnderTheCap_EveryItemKept()
    {
        var items = Enumerable.Range(1, 60).Select(i => $"- {i:D2}:00 item {i} " + new string('x', 150)).ToList();
        var r = Parse("# Run\n## Done\n" + string.Join('\n', items) + "\n- one line over the cap " +
                      new string('y', SessionSummaryParser.MaxChunkChars + 10));

        var parts = r.Attrs!.Select(a => JsonElement.Parse(a.Json).GetProperty("text").GetString()!)
            .ToList();
        Assert.True(parts.Count >= 4, $"{parts.Count} parts");
        Assert.All(parts, p => Assert.True(p.Length <= SessionSummaryParser.MaxChunkChars, $"{p.Length} chars"));
        Assert.All(items, i => Assert.Single(parts, p => p.Contains(i, StringComparison.Ordinal)));
        Assert.EndsWith($"(1/{parts.Count})", r.Nodes.First(n => n.Ref.Kind == NodeKinds.SessionSummary).Label,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/repo/docs/reports/2026-10-15-autonomous-run-abc.md", true)]
    [InlineData("/repo/DOCS/reports/2026-10-15-autonomous-run-abc.md",
        true)] // case-insensitive as paths are on Windows (the hub's only system)
    [InlineData("/repo/docs/reports/2026-10-15-plan.md", false)]
    [InlineData("/repo/docs/reports/sub/2026-10-15-autonomous-run-abc.md", false)] // * stays in its folder
    [InlineData("/repo/docs/research/2026-10-01-x/report.md", true)]
    [InlineData("/repo/docs/research/2026-10-01-x/deep/comparison.md", true)] // ** any folders
    [InlineData("/repo/docs/research/2026-10-01-x/brief.md", false)]
    public void Accepts_OnlyWhatTheGlobsName(string path, bool accepted)
    {
        var parser = new SessionSummaryParser([
            "/repo/docs/reports/*-autonomous-run-*.md", "/repo/docs/research/**/report.md",
            "/repo/docs/research/**/comparison.md"
        ]);
        Assert.Equal(accepted && (OperatingSystem.IsWindows() || !path.Contains("DOCS", StringComparison.Ordinal)),
            parser.Accepts(path));
        Assert.False(new SessionSummaryParser(null).Accepts(path));
        Assert.False(new SessionSummaryParser([]).Accepts(path));
    }

    [Fact]
    public async Task SessionTexts_OnlyTheAskedOrganisations()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var mine = Parse();
        await h.Graph.ReplaceEdgesAsync(h.Personal, SessionSummaryParser.Origin, Ledger, mine.Edges, mine.Nodes,
            mine.Attrs, ChangeContext.Hub, None);
        const string WorkLedger = "/work/docs/reports/2026-10-14-autonomous-run-w.md";
        var work = new SessionSummaryParser(["/work/**/*.md"]).Parse(new ParseInput(WorkLedger,
            "# Work run\n## Done\n- client text\n", 1, Keys, "/work"));
        await h.Graph.ReplaceEdgesAsync(h.Work, SessionSummaryParser.Origin, WorkLedger, work.Edges, work.Nodes,
            work.Attrs, ChangeContext.Hub, None);

        var personal = await h.Graph.SessionTextsAsync([h.Personal], 100, None);
        var both = await h.Graph.SessionTextsAsync([h.Personal, h.Work], 100, None);
        var onlyWork = await h.Graph.SessionTextsAsync([h.Work], 100, None);

        Assert.Equal(3, personal.Count);
        Assert.All(personal, s => Assert.StartsWith(Ledger, s.Ref.Key, StringComparison.Ordinal));
        Assert.Equal(4, both.Count); // the work file's title section holds no text: one node
        Assert.All(onlyWork, s => Assert.StartsWith(WorkLedger, s.Ref.Key, StringComparison.Ordinal));
        Assert.Contains("client text", Assert.Single(onlyWork).Json, StringComparison.Ordinal);
        Assert.Equal(2, (await h.Graph.SessionTextsAsync([h.Personal], 2, None)).Count);
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.SessionTextsAsync([h.Personal], 0, None));

        // a section gone from the file is gone from the read
        var shorter = Parse("# Autonomous run abc\n## Done\n- only this\n");
        await h.Graph.ReplaceEdgesAsync(h.Personal, SessionSummaryParser.Origin, Ledger, shorter.Edges, shorter.Nodes,
            shorter.Attrs, ChangeContext.Hub, None);
        Assert.Single(await h.Graph.SessionTextsAsync([h.Personal], 100, None));
    }

    [Fact]
    public void Parse_TheStamp_ChangesWithTheSectionOnly()
    {
        static string Stamp(ParseResult r, int n)
        {
            return JsonElement.Parse(r.Attrs!.Single(a => a.Node.Key == $"{Ledger}#{n}").Json)
                .GetProperty("stamp").GetString()!;
        }

        var first = Parse();
        var edited = Parse(Text.Replace("Gemma replaces e5", "Gemma replaces e5 for good", StringComparison.Ordinal));
        var noKeys =
            new SessionSummaryParser(["/repo/**/*.md"]).Parse(new ParseInput(Ledger, Text, 1, new HashSet<string>(),
                "/repo"));

        Assert.Equal(Stamp(first, 2), Stamp(Parse(), 2)); // deterministic
        Assert.Equal(Stamp(first, 2), Stamp(edited, 2));
        Assert.NotEqual(Stamp(first, 3), Stamp(edited, 3)); // its text changed
        Assert.NotEqual(Stamp(first, 2), Stamp(noKeys, 2)); // its references changed (no task ids without the keys)
    }

    [Fact]
    public async Task SessionTexts_AKnownRevision_ComesBackWithoutItsJson()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var r = Parse();
        await h.Graph.ReplaceEdgesAsync(h.Personal, SessionSummaryParser.Origin, Ledger, r.Edges, r.Nodes, r.Attrs,
            ChangeContext.Hub, None);
        var all = await h.Graph.SessionTextsAsync([h.Personal], 100, None);
        var known = new Dictionary<long, long>
        { [all[0].AttrId] = all[0].Revision, [all[1].AttrId] = all[1].Revision + 1 };

        var again = await h.Graph.SessionTextsAsync([h.Personal], 100, None, known);

        Assert.All(all, s => Assert.NotNull(s.Json));
        Assert.Null(again[0].Json);
        Assert.NotNull(again[1].Json); // another revision than the caller holds
        Assert.NotNull(again[2].Json);
        Assert.Equal(all.Select(s => (s.Ref, s.AttrId, s.Revision)), again.Select(s => (s.Ref, s.AttrId, s.Revision)));
    }
}
