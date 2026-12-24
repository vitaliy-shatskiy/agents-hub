using System.Text.Json;
using AgentsHub.Graph;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Sessions;

namespace AgentsHub.Search.Tests;

public sealed class SessionSearchTests
{
    private static readonly CancellationToken None = SearchTestHost.None;

    private static SessionText S(string key, string text, string date = "2026-10-15")
    {
        return new SessionText(new NodeRef("session-summary", key), key, 1,
            $$"""{"text":{{JsonSerializer.Serialize(text)}},"date":"{{date}}","title":"Run","heading":"Done"}""");
    }

    [Fact]
    public void Rank_StemsAndStopWords_HalfTheWordsAtLeast()
    {
        var docs = new[]
        {
            S("a", "- 08:22 DM-1135 switched the embedding model to Gemma: recall up."),
            S("b", "- 09:00 the switch of the drive letters."),
            S("c", "- 10:00 Gemma is a model family.")
        };

        var hits = SessionRanking.Rank("why did DM-1135 switch to Gemma?", docs, 10, out var matched);

        // words: dm-1135, switch, gemma (why, did, to are left out); two of three needed
        Assert.Equal(["a"], hits.Select(h => h.Session.Ref.Key));
        Assert.Equal(1, matched);
        Assert.Contains("switched the embedding model to Gemma", hits[0].Snippet, StringComparison.Ordinal);
        Assert.Equal(new DateTimeOffset(2026, 10, 15, 0, 0, 0, TimeSpan.Zero), hits[0].ChangedAt);
        Assert.Equal(["b", "a"],
            SessionRanking.Rank("switches", docs, 10, out _).Select(h => h.Session.Ref.Key)
                .Order(StringComparer.Ordinal).Reverse());
        Assert.Empty(SessionRanking.Rank("gemma drive", docs, 10, out _));
        Assert.Empty(SessionRanking.Rank("why did we", docs, 10, out _));
        Assert.Equal(["DM-1135", "SWITCH", "GEMMA", "DRIVE", "DECISION"],
            SessionRanking.Terms("Why did DM-1135 switching Gemma drives decisions"));
    }

    [Fact]
    public async Task Find_ASessionsWords_ItsNodeWithTheSourcePath_AndTheTaskItNames()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var task = await h.TaskAsync("HOME", "Pick the boiler");
        const string Ledger = "/repo/docs/reports/2026-10-15-autonomous-run-abc.md";
        await PushAsync(h, h.Personal, Ledger,
            $"# Run abc\n## Decisions\n- D1. Vaillant over Baxi for {task.DisplayId}: quieter pump, cheaper service.\n");

        var page = await h.Search().FindAsync(new HybridQuery("why Vaillant over Baxi", "HOME", false), None);

        var session = Assert.Single(page.Hits, x => x.Kind == HitKind.Session);
        Assert.Equal($"{Ledger}#1", session.Id);
        Assert.Equal("Run abc - Decisions", session.Title);
        Assert.Contains("Vaillant over Baxi", session.Snippet, StringComparison.Ordinal);
        Assert.Contains(HitSources.Fts, session.Sources);
        // a summary seeds no graph ranking: one section names many tasks, so the task it names is not pulled in by it
        Assert.DoesNotContain(page.Hits, x => x.Id == task.DisplayId);
        Assert.DoesNotContain(
            (await h.Search()
                .FindAsync(new HybridQuery("Vaillant Baxi", "HOME", false, Kinds: [HitKind.Task, HitKind.Fact]), None))
            .Hits,
            x => x.Kind == HitKind.Session);
    }

    [Fact]
    public async Task Find_AWorkSession_OnlyInItsProjectOrOrganisation()
    {
        await using var h = await SearchTestHost.CreateAsync();
        await PushAsync(h, h.Work, "/work/docs/reports/2026-10-14-autonomous-run-w.md",
            "# Work run\n## Done\n- the tariff export moved to the nightly batch\n");
        await PushAsync(h, h.Personal, "/repo/docs/reports/2026-10-14-autonomous-run-p.md",
            "# Home run\n## Done\n- the tariff of the boiler service rose\n");

        static HybridQuery Q(string? project, bool all = false, long? org = null)
        {
            return new HybridQuery("tariff", project, all, 10, null, org);
        }

        var personal = await h.Search().FindAsync(Q(null, true), None);
        var home = await h.Search().FindAsync(Q("HOME"), None);
        var acme = await h.Search().FindAsync(Q("ACME"), None);
        var named = await h.Search().FindAsync(Q(null, org: h.Work), None);

        static IEnumerable<string> Sessions(HybridPage p)
        {
            return p.Hits.Where(x => x.Kind == HitKind.Session)
                .Select(x => x.Id[..x.Id.IndexOf("/docs", StringComparison.Ordinal)]);
        }

        Assert.Equal(["/repo"], Sessions(personal));
        Assert.Equal(["/repo"], Sessions(home));
        Assert.Equal(["/work"], Sessions(acme));
        Assert.Equal(["/work"], Sessions(named));
    }

    private static async Task PushAsync(SearchTestHost h, long org, string path, string text)
    {
        var keys = (await h.Ubt.ProjectsAsync(None)).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var parsed = new SessionSummaryParser(["/**/*-autonomous-run-*.md"]).Parse(new ParseInput(path, text, org, keys,
            path[..path.IndexOf("/docs", StringComparison.Ordinal)]));
        await h.Graph.ReplaceEdgesAsync(org, SessionSummaryParser.Origin, path, parsed.Edges, parsed.Nodes,
            parsed.Attrs, ChangeContext.Owner, None);
    }

    [Fact]
    public void Words_AlternatingScopesKeepEachOther_AKnownRevisionIsReadFromTheCache()
    {
        var words = new SessionWords();

        static SessionText Row(long id, string text, long rev = 1, bool json = true)
        {
            return new SessionText(new NodeRef("session-summary", $"/r.md#{id}"), "Run", 1,
                json ? $$"""{"text":"{{text}}"}""" : null, id, rev);
        }

        var personal = Enumerable.Range(1, 200).Select(i => Row(i, $"personal {i}")).ToList();
        var work = Enumerable.Range(1001, 5).Select(i => Row(i, $"work {i}")).ToList();

        for (var i = 0; i < 10; i++)
        {
            words.Of(personal);
            words.Of(work);
        }

        Assert.Equal(205, words.Count);
        Assert.Equal(205, words.Known.Count);

        // the graph skips the JSON of known revisions: the cache answers
        var cached = words.Of([.. personal.Select(r => r with { Json = null })]);
        Assert.Equal("personal 7", cached[6].Text);
        Assert.Equal("edited", words.Of([Row(7, "edited", 2)])[0].Text);
        Assert.Equal(2, words.Known[7]);
        for (var i = 0; i <= SessionWords.KeepCalls; i++)
            words.Of(work);
        words.Of([.. Enumerable.Range(2001, 200).Select(i => Row(i, "b"))]);
        words.Of([.. Enumerable.Range(3001, 200).Select(i => Row(i, "c"))]);
        Assert.False(words.Known.ContainsKey(1));
        Assert.True(words.Known.ContainsKey(2001) && words.Known.ContainsKey(3001) && words.Known.ContainsKey(1001));
        Assert.Equal(405, words.Count);
    }
}