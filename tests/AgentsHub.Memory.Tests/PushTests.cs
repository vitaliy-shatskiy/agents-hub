using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Memory.Push;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class PushTests : IAsyncDisposable
{
    private const string Typed = "how do I keep the heating from going cold at night";
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Hook = new("s-1", null, null, "hook", null);

    private static int _source;

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-push-").FullName;
    private TempHubDb _db = null!;
    private GraphService _graph = null!;
    private string _home = "", _acme = "", _elsewhere = "";
    private MemoryService _memory = null!;
    private long _personal, _work;
    private UbtService _ubt = null!;

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
            await _db.DisposeAsync();
        TempDirs.DeleteTree(_root);
    }

    private async Task<FactPushService> StartAsync(PushBudget? budget = null, IFactMeaning? meaning = null)
    {
        _db = await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived);
        _ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        // the writer's clock, as the hub shares one: a fact's age is read against it
        _memory = new MemoryService(_db.Writer, _db.Reader, _ubt, WorkTermMatcher.None, time: _db.Time);
        _graph = new GraphService(_db.Writer, _db.Reader, _ubt);
        _personal = await _ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
        _work = await _ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, None);
        _home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        _acme = Directory.CreateDirectory(Path.Combine(_root, "acme")).FullName;
        _elsewhere = Directory.CreateDirectory(Path.Combine(_root, "elsewhere")).FullName;
        await _ubt.CreateProjectAsync(_personal, "HOME", "Home", ChangeContext.Owner, None);
        await _ubt.CreateProjectAsync(_work, "ACME", "Acme", ChangeContext.Owner, None);
        await _ubt.AddRepoAsync("HOME", _home, ChangeContext.Owner, None);
        await _ubt.AddRepoAsync("ACME", _acme, ChangeContext.Owner, None);
        return new FactPushService(_db.Writer, _db.Reader, _memory, _graph, _ubt, budget, _db.Time, meaning);
    }

    private async Task<(int Pushed, int Hinted, int Usage)> RecordedAsync(string session)
    {
        return await _db.Reader.ReadAsync<MemoryDbContext, (int, int, int)>(async (db, c) => (
            await db.PushedFacts.CountAsync(x => x.SessionKey == session, c),
            await db.HintedFacts.CountAsync(x => x.SessionKey == session, c), await db.FactUsages.CountAsync(c)), None);
    }

    private static NodeRef FileNode(string path)
    {
        return new NodeRef(NodeKinds.File, TextRefScan.NormalizePath(path)!);
    }

    private static NodeRef FactNode(FactView f)
    {
        return new NodeRef(NodeKinds.Fact, f.DisplayId);
    }

    private async Task<FactView> FactAsync(string text, long? org = null, string? why = null)
    {
        return await _memory.AddFactAsync(new NewFact(org ?? _personal, null, FactType.Feedback, text, why),
            ChangeContext.Owner, None);
    }

    private Task CiteAsync(NodeRef target, params FactView[] facts)
    {
        return EdgesAsync(facts[0].OrgId, [.. facts.Select(f => new EdgeDraft(FactNode(f), EdgeKinds.Cites, target))],
            [.. facts.Select(f => new NodeDraft(FactNode(f), f.DisplayId)), new NodeDraft(target, target.Key)]);
    }

    private async Task EdgesAsync(long org, IReadOnlyList<EdgeDraft> edges, IReadOnlyList<NodeDraft> nodes)
    {
        await _graph.ReplaceEdgesAsync(org, "parser:test", $"/src-{Interlocked.Increment(ref _source)}.md", edges,
            ChangeContext.Hub, None, nodes);
    }

    private static PushQuery Touch(string session, string cwd, params string[] paths)
    {
        return new PushQuery(session, cwd, paths, [], []);
    }

    private async Task<(int Turn, int Facts, int Chars)> TurnAsync(string session)
    {
        return await _db.Reader.ReadAsync<MemoryDbContext, (int, int, int)>(async (db, c) =>
        {
            var t = await db.PushTurns.SingleAsync(x => x.SessionKey == session, c);
            return (t.Turn, t.FactsSent, t.CharsSent);
        }, None);
    }

    private async Task<List<PushedFact>> PushedAsync(string session)
    {
        return await _db.Reader.ReadAsync<MemoryDbContext, List<PushedFact>>(
            (db, c) => db.PushedFacts.Where(x => x.SessionKey == session).OrderBy(x => x.Id).ToListAsync(c), None);
    }

    private async Task<FactUsage> UsageAsync(long factId)
    {
        return await _db.Reader.ReadAsync<MemoryDbContext, FactUsage>(
            (db, c) => db.FactUsages.AsNoTracking().SingleAsync(x => x.FactId == factId, c), None);
    }

    [Fact]
    public async Task Burst_RespectsTurnBudget()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "src", "boiler.cs");
        var facts = new List<FactView>();
        for (var i = 0; i < 30; i++)
            facts.Add(await FactAsync(
                $"Boiler fact number {i} with some words to take room in the budget, {new string('x', 40)}."));
        await CiteAsync(FileNode(file), [.. facts]);
        await push.NextTurnAsync("s1", Hook, None);

        var all = new List<long>();
        var chars = 0;
        for (var call = 0; call < 40; call++)
        {
            var r = await push.PushAsync(Touch("s1", _home, file), Hook, None);
            Assert.InRange(r.FactIds.Count, 0, PushBudget.Default.FactsPerCall);
            Assert.InRange(r.Text.Length, 0, PushBudget.Default.CharsPerCall);
            all.AddRange(r.FactIds);
            chars += r.Text.Length;
        }

        Assert.Equal(PushBudget.Default.FactsPerTurn,
            all.Count);
        Assert.InRange(chars, 1, PushBudget.Default.CharsPerTurn);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal((1, all.Count, chars), await TurnAsync("s1"));
        Assert.Equal(all, (await PushedAsync("s1")).Select(p => p.FactId));
        var tight = new FactPushService(_db.Writer, _db.Reader, _memory, _graph, _ubt, new PushBudget(5, 400, 3, 250));
        var t = 0;
        for (var call = 0; call < 10; call++)
        {
            var r = await tight.PushAsync(Touch("s2", _home, file), Hook, None);
            Assert.InRange(r.Text.Length, 0, 250);
            t += r.Text.Length;
        }

        Assert.InRange(t, 1, 400);
        Assert.Equal(2, (await PushedAsync("s2")).Count);
    }

    [Fact]
    public async Task SameFact_NeverTwiceInSession()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "a.txt");
        var a = await FactAsync("The a file is generated.");
        var b = await FactAsync("Never edit the a file by hand.");
        await CiteAsync(FileNode(file), a, b);
        await push.NextTurnAsync("s1", Hook, None);
        Assert.Equal([a.Id, b.Id], (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds.Order());
        Assert.Empty((await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds);
        await push.NextTurnAsync("s1", Hook, None);
        var again = await push.PushAsync(Touch("s1", _home, file), Hook, None);
        Assert.Equal(("", 0), (again.Text, again.FactIds.Count));
        Assert.Equal(2, (await push.PushAsync(Touch("s2", _home, file), Hook, None)).FactIds.Count);
    }

    [Fact]
    public async Task NewTurn_ResetsTurnBudget_NotSessionDedupe()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "b.txt");
        var facts = new List<FactView>();
        for (var i = 0; i < 9; i++)
            facts.Add(await FactAsync($"Short fact {i}."));
        await CiteAsync(FileNode(file), [.. facts]);
        Assert.Equal(1, await push.NextTurnAsync("s1", Hook, None));
        var first = (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds;
        var second = (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds;
        var third = await push.PushAsync(Touch("s1", _home, file), Hook, None);
        Assert.Equal((3, 2), (first.Count, second.Count));
        Assert.Empty(third.FactIds);
        Assert.True(third.Truncated);
        Assert.Equal(2, await push.NextTurnAsync("s1", Hook, None));
        Assert.Equal((2, 0, 0), await TurnAsync("s1"));
        var next = (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds;
        Assert.Equal(3, next.Count);
        Assert.Empty(next.Intersect(first.Concat(second)));
        Assert.All((await PushedAsync("s1")).Where(p => next.Contains(p.FactId)), p => Assert.Equal(2, p.Turn));
    }

    [Fact]
    public async Task StaleFact_PushedWithCheck()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "c.txt");
        var stale = await FactAsync("The c file lists the fuses.");
        _db.Time.Advance(TimeSpan.FromMinutes(1));
        var fresh = await FactAsync("The c file is sorted.", why: "the loader bisects it");
        var far = await FactAsync("Cards about c are kept short.");
        await CiteAsync(FileNode(file), stale, fresh);
        var card = new NodeRef(NodeKinds.Card, "/cards/c.md");
        await EdgesAsync(_personal,
            [new EdgeDraft(FactNode(far), EdgeKinds.Cites, card), new EdgeDraft(card, EdgeKinds.Cites, FileNode(file))],
            [new NodeDraft(FactNode(far), far.DisplayId), new NodeDraft(card, "c")]);
        await _memory.MarkStaleAsync([stale.Id], "c.txt changed", ChangeContext.Hub, None);
        _db.Time.Advance(TimeSpan.FromMinutes(1));
        var r = await push.PushAsync(Touch("s1", _home, file), Hook, None);
        Assert.Equal([fresh.Id, stale.Id, far.Id], r.FactIds);
        var rows = Rows(r.Text);
        Assert.Equal([fresh.DisplayId, "The c file is sorted.", "the loader bisects it"], rows[0]);
        Assert.Equal([stale.DisplayId, "check: The c file lists the fuses.", null], rows[1]);
    }

    [Fact]
    public async Task HostileFactText_StaysValidToonWithinBudget()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "d.txt");
        var hostile = await FactAsync("Comma, \"quote\" and: colon\nsecond line \\ back\nтретій рядок, кирилиця",
            why: "why, with \"quotes\"\tand a tab");
        var cyrillic = await FactAsync("Котел вмикається о 6:00 - не чіпати.");
        var longText = await FactAsync(string.Concat(Enumerable.Repeat("long-", 100)) + "end");
        var emoji = await FactAsync(new string('a', 198) + "😀tail");
        await CiteAsync(FileNode(file), hostile, cyrillic, longText, emoji);
        var budget = new PushBudget(10, 5000, 10, 5000);
        var big = new FactPushService(_db.Writer, _db.Reader, _memory, _graph, _ubt, budget);
        var r = await big.PushAsync(Touch("s1", _home, file), Hook, None);
        Assert.Equal(4, r.FactIds.Count);
        var rows = Rows(r.Text).ToDictionary(x => x[0]!);
        Assert.Equal("Comma, \"quote\" and: colon\nsecond line \\ back\nтретій рядок, кирилиця",
            rows[hostile.DisplayId][1]);
        Assert.Equal("why, with \"quotes\"\tand a tab", rows[hostile.DisplayId][2]);
        Assert.Equal("Котел вмикається о 6:00 - не чіпати.", rows[cyrillic.DisplayId][1]);
        Assert.Equal(200, rows[longText.DisplayId][1]!.Length);
        Assert.EndsWith("…", rows[longText.DisplayId][1], StringComparison.Ordinal);
        Assert.StartsWith("long-long-", rows[longText.DisplayId][1], StringComparison.Ordinal);
        var cut = rows[emoji.DisplayId][1]!;
        Assert.Equal(new string('a', 198) + "…", cut);
        Assert.True(Encoding.UTF8.GetByteCount(cut) > 0 && !cut.Any(char.IsSurrogate));

        var d = await push.PushAsync(Touch("s2", _home, file), Hook, None);
        Assert.InRange(d.Text.Length, 1, PushBudget.Default.CharsPerCall);
        Assert.Equal(d.FactIds.Count, Rows(d.Text).Count);
    }

    [Fact]
    public async Task NothingLinked_EmptyText()
    {
        var push = await StartAsync();
        var linked = await FactAsync("Linked elsewhere.");
        await CiteAsync(FileNode(Path.Combine(_home, "other.txt")), linked);
        foreach (var q in new[]
                 {
                     Touch("s1", _home, Path.Combine(_home, "nothing.txt")),
                     Touch("s1", _home),
                     new PushQuery("s1", _home, [], ["HOME-99", "not an id", ""], []),
                     new PushQuery("s1", _home, ["", "   "], [], ["the", "gas", "a"])
                 })
        {
            var r = await push.PushAsync(q, Hook, None);
            Assert.Equal(("", 0, false), (r.Text, r.FactIds.Count, r.Truncated));
        }

        Assert.Empty(await PushedAsync("s1"));
        Assert.Equal([linked.Id], (await push.PushAsync(Touch("s1", _home, "other.txt"), Hook, None)).FactIds);
        await Assert.ThrowsAsync<ArgumentException>(() => push.PushAsync(Touch(" ", _home), Hook, None));
    }

    [Fact]
    public async Task TaskId_PushesFactsCitingTheTask()
    {
        var push = await StartAsync();
        var task = await _ubt.CreateTaskAsync(new NewTask("HOME", "Fix the boiler"), ChangeContext.Owner, None);
        var f = await FactAsync("HOME-1 needs the spare valve.");
        await CiteAsync(new NodeRef(NodeKinds.Task, task.DisplayId), f);
        Assert.Equal([f.Id],
            (await push.PushAsync(new PushQuery("s1", _home, [], ["home-1"], []), Hook, None)).FactIds);
    }

    [Fact]
    public async Task NoProject_WorkFactsNeverCrowdOutThePersonalOne()
    {
        var push = await StartAsync();
        var file = Path.Combine(_acme, "deploy.yml");
        var mine = await FactAsync("I review deploy.yml on Mondays.");
        var work = new List<FactView>();
        for (var i = 0; i < 12; i++)
        {
            _db.Time.Advance(TimeSpan.FromMinutes(1));
            work.Add(await FactAsync($"Deploy rule number {i} of the work project.", _work));
        }

        await CiteAsync(FileNode(file), [.. work]);
        await CiteAsync(FileNode(file), mine);
        Assert.Equal([mine.Id], (await push.PushAsync(Touch("no-project", _elsewhere, file), Hook, None)).FactIds);
    }

    [Fact]
    public async Task WorkFact_PushedOnlyToItsOrgProjects()
    {
        var push = await StartAsync();
        var file = Path.Combine(_acme, "deploy.yml");
        var work = await FactAsync("Deploys freeze on Fridays.", _work);
        var mine = await FactAsync("I review deploy.yml on Mondays.");
        await CiteAsync(FileNode(file), work);
        await CiteAsync(FileNode(file), mine);
        Assert.Equal([mine.Id], (await push.PushAsync(Touch("home-session", _home, file), Hook, None)).FactIds);
        Assert.Equal([mine.Id],
            (await push.PushAsync(Touch("no-project", _elsewhere, file), Hook, None)).FactIds);
        Assert.Equal([mine.Id], (await push.PushAsync(Touch("no-cwd", "", file), Hook, None)).FactIds);
        Assert.Equal([work.Id],
            (await push.PushAsync(Touch("acme-session", Path.Combine(_acme, "sub"), file), Hook, None)).FactIds);
        await FactAsync("Acme deploys freeze before releases.", _work);
        Assert.Empty(
            (await push.PushAsync(new PushQuery("no-project-words", _elsewhere, [], [], ["deploys freeze releases"]),
                Hook, None)).FactIds);
    }

    [Fact]
    public async Task NoTurnYet_StartsTurnOne()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "e.txt");
        var f = await FactAsync("The e file is empty on purpose.");
        await CiteAsync(FileNode(file), f);
        var r = await push.PushAsync(Touch("fresh", _home, file), Hook, None);
        Assert.Equal([f.Id], r.FactIds);
        Assert.Equal(1, Assert.Single(await PushedAsync("fresh")).Turn);
        Assert.Equal((1, 1, r.Text.Length), await TurnAsync("fresh"));
        Assert.Equal(2, await push.NextTurnAsync("fresh", Hook, None));
        await push.PushAsync(Touch("quiet", _home, Path.Combine(_home, "none.txt")), Hook, None);
        Assert.Empty(await _db.Reader.ReadAsync<MemoryDbContext, List<PushTurn>>(
            (db, c) => db.PushTurns.Where(x => x.SessionKey == "quiet").ToListAsync(c), None));
        Assert.Equal(1, await push.NextTurnAsync("quiet", Hook, None));
    }

    [Fact]
    public async Task WordFact_OnlyOneThatQuotesThePrompt_TheRestIsAHint()
    {
        var push = await StartAsync();
        var quote = await FactAsync("Boiler pressure drops when the radiators are bled in winter.");
        var two = await FactAsync(
            "Boiler pressure drops are logged monthly.");
        await FactAsync(
            "Pressure washer and boiler live in the shed.");
        await FactAsync("Acme boiler pressure drops when radiators are bled.", _work);
        await push.NextTurnAsync("s1", Hook, None);
        var words = new PushQuery("s1", _home, [], [], ["Why boiler pressure drops when radiators bled?"]);
        var first = await push.PushAsync(words, Hook, None);
        Assert.Equal([quote.Id], first.FactIds);
        Assert.Equal([two.Id], first.HintIds);
        Assert.Single(Rows(first.Text));
        Assert.EndsWith(
            $"memory: {two.DisplayId} \"Boiler pressure drops are logged monthly.\" - aghub fact show <id>, aghub find \"when radiators bled drops\"\n",
            first.Text, StringComparison.Ordinal);
        Assert.Equal(FactPushService.AnchorWord, (await PushedAsync("s1")).Single().Anchor);
        var again = await push.PushAsync(words, Hook, None);
        Assert.Equal(("", 0, 0), (again.Text, again.FactIds.Count, again.HintIds.Count));
        await push.NextTurnAsync("s1", Hook, None);
        var next = await push.PushAsync(words, Hook, None);
        Assert.Empty(next.HintIds);
        Assert.Equal([two.Id], next.FactIds);
        await push.NextTurnAsync("s1", Hook, None);
        var last = await push.PushAsync(words, Hook, None);
        Assert.Equal(("", 0, 0),
            (last.Text, last.FactIds.Count, last.HintIds.Count));
        await push.NextTurnAsync("s2", Hook, None);
        var third = await push.PushAsync(
            new PushQuery("s2", _home, [], [], ["boiler pressure drops gamma delta epsilon lambda"]), Hook, None);
        Assert.Empty(third.FactIds);
        Assert.Equal([quote.Id, two.Id], third.HintIds.Order());
        await push.NextTurnAsync("s3", Hook, None);
        var pair = await push.PushAsync(new PushQuery("s3", _home, [], [], ["boiler pressure"]), Hook, None);
        Assert.Equal(("", 0, 0), (pair.Text, pair.FactIds.Count, pair.HintIds.Count));
        await push.NextTurnAsync("s4", Hook, None);
        var shortWords = await push.PushAsync(new PushQuery("s4", _home, [], [], ["the bar is one"]), Hook, None);
        Assert.Equal(("", 0, 0), (shortWords.Text, shortWords.FactIds.Count, shortWords.HintIds.Count));
    }

    [Fact]
    public async Task Hint_TwoTitles_NothingPushed_OnceASession_StillPushableWhole()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "h.txt");
        var a = await FactAsync("Garden hose valve leaks \"slowly\" after frost.\nSecond line " + new string('z', 80));
        var b = await FactAsync("Garden hose valve spare is stored in the cellar.");
        var c = await FactAsync("Garden hose valve was replaced in spring.");
        await CiteAsync(FileNode(file), a);
        var prompt = new PushQuery("s1", _home, [], [], ["garden hose valve problem since yesterday morning maybe"])
        { StartsTurn = true };

        var first = await push.PushAsync(prompt, Hook, None);

        Assert.Empty(first.FactIds);
        Assert.False(first.Truncated);
        Assert.Equal(FactPushService.HintFacts, first.HintIds.Count);
        Assert.Matches(
            "^memory: F-\\d+ \"[^\"\\n]{1,60}\"; F-\\d+ \"[^\"\\n]{1,60}\" - aghub fact show <id>, aghub find \"garden hose valve\"\\n$",
            first.Text);
        Assert.Empty(await PushedAsync("s1"));
        Assert.Equal((1, 0, first.Text.Length),
            await TurnAsync("s1"));
        var second = await push.PushAsync(prompt, Hook, None);
        Assert.Equal([a.Id, b.Id, c.Id],
            first.HintIds.Concat(second.HintIds).Order());
        Assert.Contains($"{a.DisplayId} \"Garden hose valve leaks 'slowly' after frost. Second line z",
            first.Text + second.Text, StringComparison.Ordinal);
        var third = await push.PushAsync(prompt, Hook, None);
        Assert.Equal(("", 0), (third.Text, third.HintIds.Count));
        Assert.Equal([a.Id], (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds);
        var usage = await UsageAsync(a.Id);
        Assert.Equal((1, 1, 0), (usage.PushCount, usage.HintCount, usage.UseCount));
    }

    [Fact]
    public async Task Truncation_NamesWhatWasCutAndLeftOut_WithTheCommandThatShowsIt()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "t2.txt");
        var shorts = new List<FactView>();
        for (var i = 0; i < 4; i++)
        {
            shorts.Add(await FactAsync($"Short t fact {i}."));
            _db.Time.Advance(TimeSpan.FromMinutes(1));
        }

        var cut = await FactAsync(new string('c', 300));
        await CiteAsync(FileNode(file), [.. shorts, cut]);

        var r = await push.PushAsync(Touch("s1", _home, file), Hook, None);

        Assert.Equal([cut.Id, shorts[3].Id, shorts[2].Id], r.FactIds);
        Assert.True(r.Truncated);
        Assert.EndsWith(
            $"\ncut: {cut.DisplayId}; more: {shorts[1].DisplayId} {shorts[0].DisplayId} - aghub fact show <id>\n",
            r.Text, StringComparison.Ordinal);
        Assert.Equal(3, Rows(r.Text).Count);
        Assert.InRange(r.Text.Length, 1, PushBudget.Default.CharsPerCall);
        Assert.Equal((1, 3, r.Text.Length), await TurnAsync("s1"));
        var rest = await push.PushAsync(Touch("s1", _home, file), Hook, None);
        Assert.Equal([shorts[1].Id, shorts[0].Id], rest.FactIds);
        Assert.False(rest.Truncated);
        Assert.DoesNotContain("aghub fact show", rest.Text, StringComparison.Ordinal);
        var tight = new FactPushService(_db.Writer, _db.Reader, _memory, _graph, _ubt, new PushBudget(5, 1000, 5, 120));
        var t = await tight.PushAsync(Touch("s2", _home, file), Hook, None);
        Assert.InRange(t.Text.Length, 1, 120);
        Assert.Matches(@"\nmore: F-\d+( F-\d+)? - aghub fact show <id>\n$", t.Text);
        Assert.DoesNotContain(cut.Id, t.FactIds);
    }

    [Fact]
    public async Task Usage_ANamedFactGoesFirst_OneSentOftenAndNeverNamedGoesLast()
    {
        var push = await StartAsync();
        var (all, one) = (Path.Combine(_home, "u.txt"), Path.Combine(_home, "u-one.txt"));
        var old = await FactAsync("The u file is old.");
        _db.Time.Advance(TimeSpan.FromMinutes(1));
        var mid = await FactAsync("The u file is mid.");
        _db.Time.Advance(TimeSpan.FromMinutes(1));
        var recent = await FactAsync($"The u file is new. {new string('y', 250)}");
        await CiteAsync(FileNode(all), old, mid, recent);
        await CiteAsync(FileNode(one), recent);
        for (var i = 0; i < FactPushService.IgnoredAfter; i++)
            Assert.Equal([recent.Id], (await push.PushAsync(Touch($"one-{i}", _home, one), Hook, None)).FactIds);
        Assert.Equal((FactPushService.IgnoredAfter, FactPushService.IgnoredAfter),
            ((await UsageAsync(recent.Id)).PushCount, (await UsageAsync(recent.Id)).CutCount));

        Assert.Equal([mid.Id, old.Id, recent.Id], (await push.PushAsync(Touch("s1", _home, all), Hook, None)).FactIds);

        Assert.Equal(0, await push.UsedAsync("s1", [long.MaxValue], Hook, None));
        Assert.Equal(0, await push.UsedAsync("elsewhere", [old.Id], Hook, None));
        Assert.Equal(1, await push.UsedAsync("s1", [old.Id, old.Id], Hook, None));
        Assert.Equal(0, await push.UsedAsync("s1", [old.Id], Hook, None));
        var rows = await PushedAsync("s1");
        Assert.All(rows, p => Assert.Equal(FactPushService.AnchorPath, p.Anchor));
        Assert.Equal([old.Id], rows.Where(p => p.ReferencedAt is not null).Select(p => p.FactId));
        var usage = await UsageAsync(old.Id);
        Assert.Equal((1, 1), (usage.PushCount, usage.UseCount));
        Assert.NotNull(usage.LastUsedAt);

        Assert.Equal([old.Id, mid.Id, recent.Id],
            (await push.PushAsync(Touch("s2", _home, all), Hook, None)).FactIds);

        var named = await push.PushAsync(
            new PushQuery("s2", _home, [], [], []) { StartsTurn = true, FactRefs = [mid.Id, long.MaxValue] }, Hook,
            None);
        Assert.Equal("", named.Text);
        Assert.Equal([mid.Id], (await PushedAsync("s2")).Where(p => p.ReferencedAt is not null).Select(p => p.FactId));
        Assert.Equal(1, (await UsageAsync(mid.Id)).UseCount);
    }

    [Fact]
    public async Task Usage_AFactPushedWholeFiveTimesIsNotIgnored_ItGaveNoReasonToOpenIt()
    {
        var push = await StartAsync();
        var (all, one) = (Path.Combine(_home, "w.txt"), Path.Combine(_home, "w-one.txt"));
        var older = await FactAsync("The w file is old.");
        _db.Time.Advance(TimeSpan.FromMinutes(1));
        var newer = await FactAsync("The w file is new.");
        await CiteAsync(FileNode(all), older, newer);
        await CiteAsync(FileNode(one), newer);
        for (var i = 0; i < FactPushService.IgnoredAfter; i++)
            Assert.Equal([newer.Id], (await push.PushAsync(Touch($"one-{i}", _home, one), Hook, None)).FactIds);

        var usage = await UsageAsync(newer.Id);
        Assert.Equal((FactPushService.IgnoredAfter, 0, 0), (usage.PushCount, usage.CutCount, usage.UseCount));
        Assert.Equal([newer.Id, older.Id], (await push.PushAsync(Touch("s1", _home, all), Hook, None)).FactIds);
    }

    [Fact]
    public async Task SameHops_NewestWordingFirst_NotNewestMark()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "f.txt");
        var older = await FactAsync("The f file is append-only.");
        _db.Time.Advance(TimeSpan.FromHours(1));
        var newer = await FactAsync("The f file rotates weekly.");
        _db.Time.Advance(TimeSpan.FromHours(1));
        await _memory.MarkVerifiedAsync(older.Id, _db.Time.GetUtcNow(), ChangeContext.Owner,
            None);
        await CiteAsync(FileNode(file), older, newer);
        Assert.Equal([newer.Id, older.Id], (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds);
    }

    [Fact]
    public async Task RowThatDoesNotFit_WhyDroppedOrSkipped_SmallerOnesStillFit()
    {
        var push = await StartAsync(new PushBudget(5, 1000, 5, 160));
        var file = Path.Combine(_home, "g.txt");
        var small = await FactAsync("Short g fact.");
        _db.Time.Advance(TimeSpan.FromMinutes(1));
        var withWhy = await FactAsync("The g file is copied at night.", why: new string('w', 150));
        _db.Time.Advance(TimeSpan.FromMinutes(1));
        var big = await FactAsync(new string('b', 180));
        await CiteAsync(FileNode(file), small, withWhy, big);
        var r = await push.PushAsync(Touch("s1", _home, file), Hook, None);
        Assert.Equal([withWhy.Id, small.Id], r.FactIds);
        Assert.True(r.Truncated);
        Assert.InRange(r.Text.Length, 1, 160);
        Assert.Null(Rows(r.Text)[0][2]);
    }

    [Fact]
    public async Task ConcurrentPushes_OneSession_NoRepeat_BudgetHolds()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "h.txt");
        var facts = new List<FactView>();
        for (var i = 0; i < 9; i++)
            facts.Add(await FactAsync($"Concurrent fact {i}."));
        await CiteAsync(FileNode(file), [.. facts]);
        var results = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => push.PushAsync(Touch("s1", _home, file), Hook, None)));
        var ids = results.SelectMany(r => r.FactIds).ToList();
        Assert.Equal(5, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal((1, 5, results.Sum(r => r.Text.Length)), await TurnAsync("s1"));
    }

    [Fact]
    public async Task WordFact_TakesTheLastSlot_NeverALinkedOne()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "i.txt");
        var linked = new List<FactView>();
        for (var i = 0; i < 3; i++)
            linked.Add(await FactAsync($"Linked fact {i} about the heating pump."));
        await CiteAsync(FileNode(file), [.. linked]);
        var word = await FactAsync("The heating pump hums at night.");
        await push.NextTurnAsync("s1", Hook, None);
        var r = await push.PushAsync(new PushQuery("s1", _home, [file], [], ["heating pump hums night"]), Hook, None);
        Assert.Equal(3, r.FactIds.Count);
        Assert.Equal(word.Id, r.FactIds[2]);
        Assert.Equal(2, r.FactIds.Intersect(linked.Select(f => f.Id)).Count());
    }

    [Fact]
    public async Task Paths_DotDotResolved_TaskIdZerosDropped()
    {
        var push = await StartAsync();
        var f = await FactAsync("The x file is generated.");
        await CiteAsync(FileNode(Path.Combine(_home, "x.txt")), f);
        Assert.Equal([f.Id],
            (await push.PushAsync(Touch("s1", Path.Combine(_home, "sub"), Path.Combine("..", "x.txt")), Hook, None))
            .FactIds);
        Assert.Equal([f.Id],
            (await push.PushAsync(Touch("s2", _home, Path.Combine(_home, "sub", "..", ".", "x.txt")), Hook, None))
            .FactIds);
        var task = await _ubt.CreateTaskAsync(new NewTask("HOME", "Fix x"), ChangeContext.Owner, None);
        var t = await FactAsync("HOME-1 waits for the part.");
        await CiteAsync(new NodeRef(NodeKinds.Task, task.DisplayId), t);
        Assert.Equal([t.Id],
            (await push.PushAsync(new PushQuery("s3", _home, [], ["home-01", "#1", "HOME-?abc"], []), Hook, None))
            .FactIds);
        Assert.Equal((FactPushService.AnchorPath, FactPushService.AnchorTask),
            ((await PushedAsync("s1")).Single().Anchor, (await PushedAsync("s3")).Single().Anchor));
    }

    [Fact]
    public async Task LongStaleText_CutTo200WithThePrefix()
    {
        var push = await StartAsync(new PushBudget(5, 2000, 5, 2000));
        var file = Path.Combine(_home, "j.txt");
        var f = await FactAsync(new string('s', 300));
        await CiteAsync(FileNode(file), f);
        await _memory.MarkStaleAsync([f.Id], "j changed", ChangeContext.Hub, None);
        var cell = Rows((await push.PushAsync(Touch("s1", _home, file), Hook, None)).Text)[0][1]!;
        Assert.Equal(200, cell.Length);
        Assert.StartsWith("check: sss", cell, StringComparison.Ordinal);
        Assert.EndsWith("s…", cell, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartsTurn_TheTurnStartsInThePushsOwnStep_EvenWithNothingToPush()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "t.txt");
        var facts = new List<FactView>();
        for (var i = 0; i < 6; i++)
            facts.Add(await FactAsync($"Turn fact {i}."));
        await CiteAsync(FileNode(file), [.. facts]);

        var start = await push.PushAsync(new PushQuery("s1", _home, [], [], ["go", "on"]) { StartsTurn = true }, Hook,
            None);
        Assert.Equal(("", 0), (start.Text, start.FactIds.Count));
        Assert.Equal((1, 0, 0), await TurnAsync("s1"));
        Assert.Equal(3, (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds.Count);
        Assert.Equal(2, (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds.Count);
        Assert.Empty((await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds);

        var next = await push.PushAsync(Touch("s1", _home, file) with { StartsTurn = true }, Hook, None);

        Assert.Single(next.FactIds);
        Assert.Equal((2, 1), ((await TurnAsync("s1")).Turn, (await TurnAsync("s1")).Facts));
        Assert.All((await PushedAsync("s1")).Where(p => next.FactIds.Contains(p.FactId)), p => Assert.Equal(2, p.Turn));
    }

    [Fact]
    public async Task Cancelled_RecordsNothing()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "k.txt");
        var f = await FactAsync("The k file is cached.");
        await CiteAsync(FileNode(file), f);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            push.PushAsync(Touch("s1", _home, file), Hook, cts.Token));
        Assert.Empty(await PushedAsync("s1"));
        Assert.Equal([f.Id], (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds);
    }

    [Fact]
    public async Task Acks_NeverAcknowledged_RecordsNothing_TheNextPromptPushesTheFactAgain()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "late.txt");
        var linked =
            await FactAsync("The late file is rebuilt nightly. " + new string('y', 220));
        await FactAsync("Garden hose valve spare is stored in the cellar.");
        await FactAsync("Garden hose valve was replaced in spring.");
        await CiteAsync(FileNode(file), linked);
        var prompt = new PushQuery("s1", _home, [file], [], ["garden hose valve problem since yesterday morning maybe"])
        { StartsTurn = true, Acks = true };

        var lost = await push.PushAsync(prompt, Hook, None);

        Assert.Equal([linked.Id], lost.FactIds);
        Assert.Equal(FactPushService.HintFacts, lost.HintIds.Count);
        Assert.NotEqual(0, lost.PushId);
        Assert.Equal((0, 0, 0), await RecordedAsync("s1"));
        Assert.Equal((1, 0, 0), await TurnAsync("s1"));

        var again = await push.PushAsync(prompt, Hook, None);

        Assert.Equal(lost.Text, again.Text);
        Assert.Equal(lost.FactIds, again.FactIds);
        Assert.Equal(lost.HintIds, again.HintIds);
        Assert.NotEqual(lost.PushId, again.PushId);
        Assert.False(push.Delivered("s1", lost.PushId));
        Assert.Equal(0, await push.RecordAsync("s1", lost.PushId, Hook, None));
        Assert.Equal((0, 0, 0), await RecordedAsync("s1"));
    }

    [Fact]
    public async Task Acks_Acknowledged_RecordsRowsUsageAndTheTurn_Once()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "ack.txt");
        var linked = await FactAsync("The ack file is rebuilt nightly. " + new string('y', 220));
        await FactAsync("Garden hose valve spare is stored in the cellar.");
        await FactAsync("Garden hose valve was replaced in spring.");
        await CiteAsync(FileNode(file), linked);
        var prompt = new PushQuery("s1", _home, [file], [], ["garden hose valve problem since yesterday morning maybe"])
        { StartsTurn = true, Acks = true };
        var sent = await push.PushAsync(prompt, Hook, None);

        Assert.False(push.Delivered("another-session", sent.PushId));
        Assert.False(push.Delivered("s1", sent.PushId + 1));
        Assert.Equal(0, await push.RecordAsync("s1", sent.PushId, Hook, None));
        Assert.True(push.Delivered("s1", sent.PushId));
        _db.Time.Advance(FactPushService.HeldFor * 2);
        Assert.Empty((await push.PushAsync(Touch("s1", _home, file) with { Acks = true }, Hook, None))
            .FactIds);
        Assert.Equal(1, await push.RecordAsync("s1", sent.PushId, Hook, None));
        Assert.Equal(0, await push.RecordAsync("s1", sent.PushId, Hook, None));

        var row = Assert.Single(await PushedAsync("s1"));
        Assert.Equal((linked.Id, 1, FactPushService.AnchorPath), (row.FactId, row.Turn, row.Anchor));
        Assert.Equal((1, 2, 3), await RecordedAsync("s1"));
        var usage = await UsageAsync(linked.Id);
        Assert.Equal((1, 1, 0), (usage.PushCount, usage.CutCount, usage.HintCount));
        Assert.Equal(1, (await UsageAsync(sent.HintIds[0])).HintCount);
        Assert.Equal((1, 1, sent.Text.Length), await TurnAsync("s1"));
        var next = await push.PushAsync(prompt, Hook, None);
        Assert.Empty(next.FactIds);
        Assert.Empty(next.HintIds.Intersect(sent.HintIds));
    }

    [Fact]
    public async Task Acks_HeldPush_IsKeptFromOtherPushes_UntilItExpires()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "held.txt");
        var f = await FactAsync("The held file is cached.");
        await CiteAsync(FileNode(file), f);
        var touch = Touch("s1", _home, file) with { Acks = true };

        var first = await push.PushAsync(touch, Hook, None);
        Assert.Equal([f.Id], first.FactIds);
        Assert.Empty((await push.PushAsync(touch, Hook, None))
            .FactIds);
        Assert.Empty((await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds);
        Assert.Equal([f.Id],
            (await push.PushAsync(Touch("s2", _home, file) with { Acks = true }, Hook, None))
            .FactIds);

        _db.Time.Advance(FactPushService.HeldFor);
        Assert.False(push.Delivered("s1", first.PushId));
        var second = await push.PushAsync(touch, Hook, None);
        Assert.Equal([f.Id], second.FactIds);
        Assert.Equal((0, 0, 0), await RecordedAsync("s1"));

        Assert.True(push.Delivered("s1", second.PushId));
        Assert.Empty((await push.PushAsync(touch with { StartsTurn = true }, Hook, None)).FactIds);
        Assert.Equal(1, await push.RecordAsync("s1", second.PushId, Hook, None));
        Assert.Equal(1, Assert.Single(await PushedAsync("s1")).Turn);
        Assert.Equal((2, 0, 0), await TurnAsync("s1"));
    }

    [Fact]
    public async Task Acks_ConcurrentPushes_OneSession_NoRepeat_BudgetHolds()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "p.txt");
        var facts = new List<FactView>();
        for (var i = 0; i < 9; i++)
            facts.Add(await FactAsync($"Parallel fact {i}."));
        await CiteAsync(FileNode(file), [.. facts]);

        var results = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => push.PushAsync(Touch("s1", _home, file) with { Acks = true }, Hook, None)));

        var ids = results.SelectMany(r => r.FactIds).ToList();
        Assert.Equal(5, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Empty(await PushedAsync("s1"));
        foreach (var r in results.Where(r => r.PushId != 0))
        {
            Assert.True(push.Delivered("s1", r.PushId));
            Assert.Equal(r.FactIds.Count, await push.RecordAsync("s1", r.PushId, Hook, None));
        }

        Assert.Equal(ids.Order(), (await PushedAsync("s1")).Select(p => p.FactId).Order());
        Assert.Equal((1, 5, results.Sum(r => r.Text.Length)), await TurnAsync("s1"));
    }

    [Fact]
    public async Task NoAcks_OlderCaller_RecordsAtOnce_NamesNoPush()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "old.txt");
        var f = await FactAsync("The old file is cached.");
        await CiteAsync(FileNode(file), f);

        var r = await push.PushAsync(Touch("s1", _home, file), Hook, None);

        Assert.Equal([f.Id], r.FactIds);
        Assert.Equal(0, r.PushId);
        Assert.Equal((1, 0, 1), await RecordedAsync("s1"));
        Assert.Equal((1, 1, r.Text.Length), await TurnAsync("s1"));
    }

    /// <summary>Parses a <c>facts[N]{id,text,why}:</c> TOON table and asserts its shape: the header's N equals the rows, every row has three cells.</summary>
    private static List<string?[]> Rows(string toon)
    {
        var lines = toon.Split('\n');
        Assert.Equal("", lines[^1]);
        var header = Regex.Match(lines[0], @"^facts\[(\d+)\]\{id,text,why\}:$");
        Assert.True(header.Success, lines[0]);
        var rows = lines[1..^1].TakeWhile(l => l.StartsWith("  ", StringComparison.Ordinal)).Select(l =>
        {
            Assert.StartsWith("  ", l, StringComparison.Ordinal);
            var cells = new List<string?>();
            var s = l[2..];
            var i = 0;
            while (true)
            {
                var cell = new StringBuilder();
                var quoted = i < s.Length && s[i] == '"';
                if (quoted)
                {
                    for (i++; s[i] != '"'; i++)
                        if (s[i] == '\\')
                        {
                            i++;
                            if (s[i] == 'u')
                            {
                                cell.Append((char)int.Parse(s.AsSpan(i + 1, 4), NumberStyles.HexNumber,
                                    CultureInfo.InvariantCulture));
                                i += 4;
                            }
                            else
                            {
                                cell.Append(s[i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var c => c });
                            }
                        }
                        else
                        {
                            cell.Append(s[i]);
                        }

                    i++;
                }
                else
                {
                    for (; i < s.Length && s[i] != ','; i++)
                        cell.Append(s[i]);
                }

                cells.Add(!quoted && cell.ToString() == "null" ? null : cell.ToString());
                if (i >= s.Length)
                    break;
                Assert.Equal(',', s[i]);
                i++;
            }

            Assert.Equal(3, cells.Count);
            return cells.ToArray();
        }).ToList();
        Assert.Equal(int.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture), rows.Count);
        return rows;
    }

    [Fact]
    public async Task GoalLine_TakesItsCharactersOfTheCall_AndTheAcknowledgedPushCountsThemInTheTurn()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "goal-cap.txt");
        foreach (var n in new[] { "one", "two", "three" })
            await CiteAsync(FileNode(file),
                await FactAsync($"Synthetic fact {n} about the cap file. " + new string('q', 150)));
        var goal = new string('g', 300);
        var line = "goal: ".Length + goal.Length + 1;

        PushQuery Prompt(string session, string? set = null, string? path = null)
        {
            return new PushQuery(session, _home, path is null ? [] : [path], [], [])
            { StartsTurn = true, Acks = true, Goal = set };
        }

        var plain = await push.PushAsync(Prompt("control", path: file), Hook,
            None);
        await push.PushAsync(Prompt("s1", goal), Hook, None);
        for (var turn = 2; turn <= 9; turn++)
            await push.PushAsync(Prompt("s1"), Hook, None);
        var tenth = await push.PushAsync(Prompt("s1", path: file), Hook, None);

        Assert.Equal(goal, tenth.Goal);
        Assert.NotEmpty(tenth.FactIds);
        Assert.True(plain.Text.Length + line > PushBudget.Default.CharsPerCall,
            "the control must not fit beside the goal line, or this proves nothing");
        Assert.True(tenth.Text.Length + line <= PushBudget.Default.CharsPerCall,
            $"{tenth.Text.Length} + {line} is over the call's cap");
        Assert.True(tenth.FactIds.Count < plain.FactIds.Count);
        Assert.Equal((10, 0, 0), await TurnAsync("s1"));
        Assert.True(push.Delivered("s1", tenth.PushId));
        Assert.Equal(tenth.FactIds.Count, await push.RecordAsync("s1", tenth.PushId, Hook, None));
        Assert.Equal((10, tenth.FactIds.Count, tenth.Text.Length + line), await TurnAsync("s1"));
        Assert.Null((await push.PushAsync(Prompt("s1"), Hook, None))
            .Goal);
    }

    private PushQuery Typing(string session, params string[] paths)
    {
        return new PushQuery(session, _home, paths, [], []) { StartsTurn = true, Prompt = Typed };
    }

    [Theory]
    [InlineData(FactPushService.DefaultMeaningThreshold, true)]
    [InlineData(FactPushService.DefaultMeaningThreshold - 0.01, false)]
    public async Task Meaning_TopFactAtThreshold_PushedBelowNot(double cosine, bool pushed)
    {
        long id = 0;
        var meaning = new StubMeaning(() => (id, cosine));
        var push = await StartAsync(meaning: meaning);
        id = (await FactAsync("The boiler's night setback is 16 degrees.")).Id;

        var r = await push.PushAsync(Typing("s1"), Hook, None);

        Assert.Equal([Typed], meaning.Asked);
        Assert.Equal(pushed ? [id] : [], r.FactIds);
        Assert.Equal(pushed ? [FactPushService.AnchorMeaning] : [], (await PushedAsync("s1")).Select(p => p.Anchor));
    }

    [Fact]
    public async Task Meaning_AlreadyPushedToTheSession_NotAgain()
    {
        long id = 0;
        var push = await StartAsync(meaning: new StubMeaning(() => (id, 0.9)));
        id = (await FactAsync("The boiler's night setback is 16 degrees.")).Id;

        Assert.Equal([id], (await push.PushAsync(Typing("s1"), Hook, None)).FactIds);
        Assert.Empty((await push.PushAsync(Typing("s1"), Hook, None)).FactIds);
        Assert.Equal([id], (await push.PushAsync(Typing("s2"), Hook, None)).FactIds);
    }

    [Fact]
    public async Task Meaning_TopFactAlreadyLinked_PushedOnce()
    {
        long id = 0;
        var push = await StartAsync(meaning: new StubMeaning(() => (id, 0.9)));
        var file = Path.Combine(_home, "boiler.cs");
        var linked = await FactAsync("The boiler's night setback is 16 degrees.");
        await CiteAsync(FileNode(file), linked);
        id = linked.Id;

        Assert.Equal([id], (await push.PushAsync(Typing("s1", file), Hook, None)).FactIds);
        Assert.Equal([FactPushService.AnchorPath], (await PushedAsync("s1")).Select(p => p.Anchor));
    }

    [Fact]
    public async Task Meaning_FactOutOfTheSessionsScope_NotPushed()
    {
        long id = 0;
        var push = await StartAsync(meaning: new StubMeaning(() => (id, 0.9)));
        id = (await FactAsync("Acme's boilers are set back at night.", _work)).Id;

        Assert.Empty((await push.PushAsync(Typing("s1"), Hook, None))
            .FactIds);
    }

    [Fact]
    public async Task Meaning_Unavailable_TodaysPush()
    {
        var meaning = new StubMeaning(() => null);
        var push = await StartAsync(meaning: meaning);
        var file = Path.Combine(_home, "boiler.cs");
        var linked = await FactAsync("The boiler's night setback is 16 degrees.");
        await CiteAsync(FileNode(file), linked);
        await FactAsync("Radiators are bled in October.");

        Assert.Equal([linked.Id], (await push.PushAsync(Typing("s1", file), Hook, None)).FactIds);
        Assert.Equal([Typed], meaning.Asked);
        await push.PushAsync(Touch("s1", _home, file), Hook, None);
        Assert.Single(meaning.Asked);
    }

    [Fact]
    public async Task Meaning_Slow_GivenUp_TodaysPush()
    {
        long id = 0;
        var meaning = new StubMeaning(() => (id, 0.9), true);
        var push = await StartAsync(meaning: meaning);
        var file = Path.Combine(_home, "boiler.cs");
        var linked = await FactAsync("The boiler's night setback is 16 degrees.");
        await CiteAsync(FileNode(file), linked);
        id = (await FactAsync("Radiators are bled in October.")).Id;

        var pending = push.PushAsync(Typing("s1", file), Hook, None);
        await meaning.Entered.Task;
        _db.Time.Advance(FactPushService.MeaningWait);

        Assert.Equal([linked.Id], (await pending).FactIds);
    }

    [Fact]
    public async Task Meaning_ModelIgnoresItsToken_GivenUpAtTheWait_TodaysPush()
    {
        long id = 0;
        var meaning = new StubMeaning(() => (id, 0.9), deaf: true);
        var push = await StartAsync(meaning: meaning);
        var file = Path.Combine(_home, "boiler.cs");
        var linked = await FactAsync("The boiler's night setback is 16 degrees.");
        await CiteAsync(FileNode(file), linked);
        id = (await FactAsync("Radiators are bled in October.")).Id;

        var pending = push.PushAsync(Typing("s1", file), Hook, None);
        await meaning.Entered.Task;
        _db.Time.Advance(FactPushService.MeaningWait);

        Assert.Equal([linked.Id], (await pending).FactIds);
    }

    [Fact]
    public async Task Meaning_LookupThrows_TodaysPush()
    {
        var meaning = new StubMeaning(() => null, fails: true);
        var push = await StartAsync(meaning: meaning);
        var file = Path.Combine(_home, "boiler.cs");
        var linked = await FactAsync("The boiler's night setback is 16 degrees.");
        await CiteAsync(FileNode(file), linked);

        Assert.Equal([linked.Id], (await push.PushAsync(Typing("s1", file), Hook, None)).FactIds);
    }

    [Fact]
    public async Task Meaning_CallersOwnCancellation_StillPropagates()
    {
        var meaning = new StubMeaning(() => null, true);
        var push = await StartAsync(meaning: meaning);
        using var cancel = new CancellationTokenSource();

        var pending = push.PushAsync(Typing("s1"), Hook, cancel.Token);
        await meaning.Entered.Task;
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task Meaning_BesideAFullCall_AddsToItNeverDisplacesALinkedFact()
    {
        long id = 0;
        var push = await StartAsync(meaning: new StubMeaning(() => (id, 0.9)));
        var file = Path.Combine(_home, "boiler.cs");
        var linked = new List<FactView>();
        for (var i = 0; i < PushBudget.Default.FactsPerCall; i++)
            linked.Add(await FactAsync($"Linked boiler rule {i} stands apart."));
        await CiteAsync(FileNode(file), [.. linked]);
        var close = await FactAsync("The boiler's night setback is 16 degrees.");
        id = close.Id;

        var r = await push.PushAsync(Typing("s1", file), Hook, None);

        Assert.Equal(PushBudget.Default.FactsPerCall + 1, r.FactIds.Count);
        Assert.Equal(close.Id, r.FactIds[^1]);
        Assert.Equal(linked.Select(f => f.Id).Order(), r.FactIds.Take(PushBudget.Default.FactsPerCall).Order());
        Assert.False(r.Truncated);
    }

    [Fact]
    public async Task Meaning_BesideAWordFactAndLinkedFacts_AllPrinted()
    {
        long id = 0;
        var push = await StartAsync(meaning: new StubMeaning(() => (id, 0.9)));
        var file = Path.Combine(_home, "boiler.cs");
        var one = await FactAsync("Linked valve one stands apart.");
        var two = await FactAsync("Linked valve two stands apart.");
        await CiteAsync(FileNode(file), one, two);
        var word = await FactAsync("Boiler pressure drops when the radiators are bled in winter.");
        id = (await FactAsync("The setback at night is 16 degrees.")).Id;

        var r = await push.PushAsync(
            new PushQuery("s1", _home, [file], [], ["Why boiler pressure drops when radiators bled?"])
            { StartsTurn = true, Prompt = Typed },
            Hook, None);

        Assert.Equal(4, r.FactIds.Count);
        Assert.Equal(id, r.FactIds[^1]);
        Assert.Equal(new[] { one.Id, two.Id, word.Id }.Order(), r.FactIds.Take(3).Order());
        Assert.Equal([FactPushService.AnchorMeaning],
            (await PushedAsync("s1")).Select(p => p.Anchor).Where(a => a == FactPushService.AnchorMeaning));
        Assert.False(r.Truncated);
    }

    private static PackQuery Pack(string cwd, string[]? paths = null, long[]? named = null, long[]? found = null,
        int budget = 0)
    {
        return new PackQuery(cwd, paths ?? [], [], named ?? [], found ?? [], budget);
    }

    [Fact]
    public async Task Pack_NamedThenLinkedThenFound_EachOnce_TaggedWithTheOrgClass()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "pump.cs");
        var named = await FactAsync("The pump is named in the brief.");
        var linked = await FactAsync("The pump file is generated.");
        var found = await FactAsync("Pumps fail when the filter clogs.");
        await CiteAsync(FileNode(file), linked);

        var r = await push.PackAsync(Pack(_home, [file], [named.Id], [linked.Id, found.Id, named.Id]), None);

        Assert.Equal(
            [
                (named.Id, FactPushService.AnchorFact), (linked.Id, FactPushService.AnchorPath),
                (found.Id, FactPushService.AnchorFind)
            ],
            r.Facts.Select(f => (f.Id, f.Anchor)));
        Assert.All(r.Facts, f => Assert.Equal("personal", f.Class));
        Assert.StartsWith("facts[3]{id,class,text,why}:", r.Text, StringComparison.Ordinal);
        Assert.Contains($"{named.DisplayId},personal,", r.Text, StringComparison.Ordinal);
        Assert.False(r.Truncated);
        Assert.Equal(0, r.PushId);
        Assert.Equal((0, 0, 0), await RecordedAsync("s1"));
    }

    [Fact]
    public async Task Pack_Budget_TextNeverLonger_NoteNamesWhatWasLeftOut()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "valve.cs");
        var facts = new List<FactView>();
        for (var i = 0; i < 12; i++)
            facts.Add(await FactAsync($"Valve fact {i}: {new string('v', 120)}", why: new string('w', 80)));
        await CiteAsync(FileNode(file), [.. facts]);

        var whole = await push.PackAsync(Pack(_home, [file], budget: FactPushService.MaxPackChars), None);
        Assert.Equal(12, whole.Facts.Count);
        Assert.False(whole.Truncated);
        // every budget short of the whole pack, so some budget lands just past a table and short of its note
        for (var budget = 40; budget < whole.Text.Length; budget += 9)
        {
            var r = await push.PackAsync(Pack(_home, [file], budget: budget), None);
            Assert.InRange(r.Text.Length, 0, budget);
            Assert.True(r.Truncated);
            if (r.Facts.Count > 0)
                Assert.Contains("aghub fact show <id>", r.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Pack_Class_KeepsOnlyThatClass_PublicMatchesNoFactYet()
    {
        var push = await StartAsync();
        var file = Path.Combine(_acme, "billing.cs");
        var work = await FactAsync("Billing runs nightly.", _work);
        await CiteAsync(FileNode(file), work);

        Assert.Equal([work.Id],
            (await push.PackAsync(Pack(_acme, [file]) with { Class = "work" }, None)).Facts.Select(f => f.Id));
        Assert.Equal(["work"], (await push.PackAsync(Pack(_acme, [file]), None)).Facts.Select(f => f.Class));
        Assert.Empty((await push.PackAsync(Pack(_acme, [file]) with { Class = "personal" }, None)).Facts);
        var none = await push.PackAsync(Pack(_acme, [file]) with { Class = "public" }, None);
        Assert.Equal(("", 0), (none.Text, none.Facts.Count));
    }

    [Fact]
    public async Task Pack_NoProject_WorkFactNeverPacked()
    {
        var push = await StartAsync();
        var work = await FactAsync("Acme billing runs nightly.", _work);
        var mine = await FactAsync("My boiler runs nightly.");

        var r = await push.PackAsync(Pack(_elsewhere, named: [work.Id, mine.Id], found: [work.Id]), None);

        Assert.Equal([mine.Id], r.Facts.Select(f => f.Id));
    }

    [Fact]
    public async Task Pack_HeldForAnAgentKey_RecordedThere_NotForTheMainSession_OutsideTheTurnBudget()
    {
        var push = await StartAsync();
        var file = Path.Combine(_home, "tank.cs");
        var a = await FactAsync("The tank is filled on Mondays.");
        var b = await FactAsync("The tank valve sticks in frost.");
        await CiteAsync(FileNode(file), a, b);
        const string agent = "s1/agent-a1";

        var r = await push.PackAsync(Pack(_home, [file]) with { SessionKey = agent }, None);
        Assert.NotEqual(0, r.PushId);
        Assert.Empty((await push.PackAsync(Pack(_home, [file]) with { SessionKey = agent }, None)).Facts);
        Assert.True(push.Delivered(agent, r.PushId));
        Assert.Equal(2, await push.RecordAsync(agent, r.PushId, Hook, None));

        Assert.Equal([a.Id, b.Id], (await PushedAsync(agent)).Select(p => p.FactId).Order());
        Assert.Empty((await push.PushAsync(Touch(agent, _home, file), Hook, None)).FactIds);
        Assert.Equal((0, 0),
            await TurnFactsAsync(agent));
        Assert.Equal(2, (await push.PushAsync(Touch("s1", _home, file), Hook, None)).FactIds.Count);
    }

    private async Task<(int Facts, int Chars)> TurnFactsAsync(string session)
    {
        return await _db.Reader.ReadAsync<MemoryDbContext, (int, int)>(async (db, c) =>
            await db.PushTurns.Where(x => x.SessionKey == session)
                .Select(t => new ValueTuple<int, int>(t.FactsSent, t.CharsSent)).SingleOrDefaultAsync(c), None);
    }

    /// <summary>The vector lookup as the push sees it: an answer, none, a hang (<paramref name="hangs" /> watches its token, <paramref name="deaf" /> does not) or a throw.</summary>
    private sealed class StubMeaning(
        Func<(long FactId, double Score)?> nearest,
        bool hangs = false,
        bool deaf = false,
        bool fails = false) : IFactMeaning
    {
        public List<string> Asked { get; } = [];

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<(long FactId, double Score)?> NearestAsync(string text, ProjectView? project,
            CancellationToken ct)
        {
            Asked.Add(text);
            Entered.TrySetResult();
            if (fails)
                throw new InvalidOperationException("the index could not be read");
            if (hangs)
                await Task.Delay(Timeout.Infinite, ct);
            if (deaf)
                await new TaskCompletionSource().Task;
            return nearest();
        }
    }
}