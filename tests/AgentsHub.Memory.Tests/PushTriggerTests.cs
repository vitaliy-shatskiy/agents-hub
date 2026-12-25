using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Memory.Push;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

/// <summary>
///     Rule triggers: a fact with a trigger is pushed at the PreToolUse call it governs - the tool its pattern
///     names, the
///     arguments its regex finds - once per session, scoped like every push, within the push budget; and the trigger is
///     set, kept and
///     refused by the fact writes.
/// </summary>
public sealed class PushTriggerTests : IAsyncDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Hook = new("s-1", null, null, "hook", null);

    /// <summary>
    ///     What fires, not how fast: the hub's time limits would refuse a write or skip a rule on a loaded
    ///     machine.
    /// </summary>
    private static readonly TriggerLimits Unhurried = TriggerLimits.Unbounded;

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-trigger-").FullName;
    private TempHubDb _db = null!;
    private string _home = "", _acme = "";
    private MemoryService _memory = null!;
    private long _personal, _work;
    private UbtService _ubt = null!;

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
            await _db.DisposeAsync();
        TempDirs.DeleteTree(_root);
    }

    /// <summary>Orgs Personal (project HOME, repo <c>home</c>) and Acme (work, project ACME, repo <c>acme</c>).</summary>
    private async Task<FactPushService> StartAsync(PushBudget? budget = null)
    {
        _db = await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived);
        _ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        _memory = new MemoryService(_db.Writer, _db.Reader, _ubt, WorkTermMatcher.None, triggerLimits: Unhurried);
        var graph = new GraphService(_db.Writer, _db.Reader, _ubt);
        _personal = await _ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
        _work = await _ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, None);
        _home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        _acme = Directory.CreateDirectory(Path.Combine(_root, "acme")).FullName;
        await _ubt.CreateProjectAsync(_personal, "HOME", "Home", ChangeContext.Owner, None);
        await _ubt.CreateProjectAsync(_work, "ACME", "Acme", ChangeContext.Owner, None);
        await _ubt.AddRepoAsync("HOME", _home, ChangeContext.Owner, None);
        await _ubt.AddRepoAsync("ACME", _acme, ChangeContext.Owner, None);
        return new FactPushService(_db.Writer, _db.Reader, _memory, graph, _ubt, budget, _db.Time,
            triggerLimits: Unhurried);
    }

    private Task<FactView> RuleAsync(string text, string? tool, string? match, long? org = null, bool subagents = false)
    {
        return _memory.AddFactAsync(
            new NewFact(org ?? _personal, null, FactType.Feedback, text)
            { TriggerTool = tool, TriggerMatch = match, TriggerSubagents = subagents },
            ChangeContext.Owner, None);
    }

    /// <summary>A rule goes once per session, once more after the session's compaction, then never again.</summary>
    [Fact]
    public async Task ToolPush_AfterCompaction_PushedOnceMore_ThenNotAgain()
    {
        var push = await StartAsync();
        var rule = await RuleAsync("Search an indexed repo through the graph, not grep.", "Bash", @"\bgrep\b");

        var first = await push.PushAsync(Call("s1", _home, "Bash", "grep a"), Hook, None);
        var again = await push.PushAsync(Call("s1", _home, "Bash", "grep b"), Hook, None);
        await push.NewEpochAsync("s1", Hook, None);
        var afterCompact = await push.PushAsync(Call("s1", _home, "Bash", "grep c"), Hook, None);
        var thenAgain = await push.PushAsync(Call("s1", _home, "Bash", "grep d"), Hook, None);

        Assert.Equal([rule.Id], first.FactIds);
        Assert.Empty(again.FactIds);
        Assert.Equal([rule.Id], afterCompact.FactIds);
        Assert.Empty(thenAgain.FactIds);
        Assert.Equal(2, (await PushedAsync("s1")).Count); // the history row of the first epoch stays
    }

    /// <summary>Sessions are independent - one session's compaction re-arms nothing in another.</summary>
    [Fact]
    public async Task ToolPush_AnotherSessionsCompaction_LeavesThisSessionSilent()
    {
        var push = await StartAsync();
        var rule = await RuleAsync("Search an indexed repo through the graph, not grep.", "Bash", @"\bgrep\b");
        await push.PushAsync(Call("s1", _home, "Bash", "grep a"), Hook, None);
        await push.PushAsync(Call("s2", _home, "Bash", "grep a"), Hook, None);

        await push.NewEpochAsync("s2", Hook, None);

        Assert.Empty((await push.PushAsync(Call("s1", _home, "Bash", "grep b"), Hook, None)).FactIds);
        Assert.Equal([rule.Id], (await push.PushAsync(Call("s2", _home, "Bash", "grep b"), Hook, None)).FactIds);
    }

    /// <summary>
    ///     A compaction drops the session's held pushes - printed before it, they are gone from the context - and an
    ///     acknowledgement of one that comes after it records nothing.
    /// </summary>
    [Fact]
    public async Task ToolPush_HeldPushAcrossCompaction_DroppedAndPushedAgain()
    {
        var push = await StartAsync();
        var rule = await RuleAsync("Search an indexed repo through the graph, not grep.", "Bash", @"\bgrep\b");
        var held = await push.PushAsync(Call("s1", _home, "Bash", "grep a") with { Acks = true }, Hook, None);

        await push.NewEpochAsync("s1", Hook, None);

        Assert.False(push.Delivered("s1", held.PushId));
        var again = await push.PushAsync(Call("s1", _home, "Bash", "grep b") with { Acks = true }, Hook, None);
        Assert.Equal([rule.Id], again.FactIds);
    }

    /// <summary>
    ///     A subagent (key <c>session/agent_id</c>) gets a rule marked for subagents once per agent, never an
    ///     unmarked
    ///     one; the main session gets both, unaffected by what its subagents were shown.
    /// </summary>
    [Fact]
    public async Task ToolPush_Subagent_FlaggedRuleOncePerAgent_UnflaggedNever()
    {
        var push = await StartAsync();
        var habit = await RuleAsync("Search an indexed repo through the graph, not grep.", "Bash", @"\bgrep\b");
        var meant = await RuleAsync("Own tools are extensible: one module per concern.", "Bash", @"\bgrep\b",
            subagents: true);

        var agent = await push.PushAsync(Call("s1/a1", _home, "Bash", "grep a"), Hook, None);
        var agentAgain = await push.PushAsync(Call("s1/a1", _home, "Bash", "grep b"), Hook, None);
        var other = await push.PushAsync(Call("s1/a2", _home, "Bash", "grep a"), Hook, None);
        var main = await push.PushAsync(Call("s1", _home, "Bash", "grep a"), Hook, None);

        Assert.Equal([meant.Id], agent.FactIds);
        Assert.Empty(agentAgain.FactIds);
        Assert.Equal([meant.Id], other.FactIds);
        Assert.Equal([habit.Id, meant.Id], main.FactIds);
    }

    /// <summary>The audience flag is set by add, changed in place by update, and kept through a new wording.</summary>
    [Fact]
    public async Task Update_TriggerSubagents_ChangedInPlace_KeptThroughANewWording()
    {
        await StartAsync();
        var rule = await RuleAsync("Own tools are extensible.", "Edit", "x");
        Assert.False(rule.TriggerSubagents);

        var flagged = await _memory.UpdateFactAsync(new FactRef(rule.Id), new FactPatch { TriggerSubagents = true },
            rule.Revision, ChangeContext.Owner, None);
        var reworded = await _memory.UpdateFactAsync(new FactRef(flagged.Id),
            new FactPatch("Own tools are extensible: one module per concern."),
            flagged.Revision, ChangeContext.Owner, None);

        Assert.Equal((rule.Id, true), (flagged.Id, flagged.TriggerSubagents));
        Assert.NotEqual(rule.Id, reworded.Id);
        Assert.True(reworded.TriggerSubagents);
    }

    private static PushQuery Call(string session, string cwd, string tool, string input)
    {
        return new PushQuery(session, cwd, [], [], []) { Tool = tool, ToolInput = input };
    }

    private async Task<List<PushedFact>> PushedAsync(string session)
    {
        return await _db.Reader.ReadAsync<MemoryDbContext, List<PushedFact>>(
            (db, c) => db.PushedFacts.Where(x => x.SessionKey == session).OrderBy(x => x.Id).ToListAsync(c), None);
    }

    [Fact]
    public async Task ToolPush_TriggerMatches_PushesTheRuleAnchoredTrigger()
    {
        var push = await StartAsync();
        var rule = await RuleAsync("Search an indexed repo through the graph, not grep.", "Bash|PowerShell",
            @"\b(grep|rg|Select-String)\b");
        await RuleAsync("Unrelated rule about builds.", "Bash", @"\bdotnet build\b");

        var r = await push.PushAsync(Call("s1", _home, "PowerShell", "Select-String -Path src -Pattern Foo"), Hook,
            None);

        Assert.Equal([rule.Id], r.FactIds);
        Assert.Contains("Search an indexed repo through the graph", r.Text, StringComparison.Ordinal);
        var row = Assert.Single(await PushedAsync("s1"));
        Assert.Equal((rule.Id, FactPushService.AnchorTrigger), (row.FactId, row.Anchor));
    }

    [Theory]
    [InlineData("Read", "grep -rn Foo src")] // a tool the trigger does not name
    [InlineData("BashOutput", "grep -rn Foo src")] // the tool pattern matches the whole name, not a part of it
    [InlineData("Bash", "git status")] // the arguments do not match
    public async Task ToolPush_NoTriggerMatches_PushesNothingRecordsNothing(string tool, string input)
    {
        var push = await StartAsync();
        await RuleAsync("Search an indexed repo through the graph, not grep.", "Bash|PowerShell", @"\bgrep\b");

        var r = await push.PushAsync(Call("s1", _home, tool, input), Hook, None);

        Assert.Equal(("", 0), (r.Text, r.FactIds.Count));
        Assert.Empty(await PushedAsync("s1"));
    }

    [Fact]
    public async Task ToolPush_ArgumentCaseIgnored_ToolCaseKept()
    {
        var push = await StartAsync();
        var rule = await RuleAsync("Count lines with Measure-Object -Line only when blank lines do not matter.",
            "PowerShell", "measure-object -line");

        var wrongCase = await push.PushAsync(Call("s1", _home, "powershell", "Get-Content x | Measure-Object -Line"),
            Hook, None);
        var hit = await push.PushAsync(Call("s1", _home, "PowerShell", "Get-Content x | Measure-Object -Line"), Hook,
            None);

        Assert.Empty(wrongCase.FactIds);
        Assert.Equal([rule.Id], hit.FactIds);
    }

    [Fact]
    public async Task ToolPush_SameSession_PushedOnce_AnotherSessionGetsItToo()
    {
        var push = await StartAsync();
        var rule = await RuleAsync("Search an indexed repo through the graph, not grep.", "Bash", @"\bgrep\b");

        var first = await push.PushAsync(Call("s1", _home, "Bash", "grep -rn Foo src"), Hook, None);
        var again = await push.PushAsync(Call("s1", _home, "Bash", "grep -rn Bar src"), Hook, None);
        var other = await push.PushAsync(Call("s2", _home, "Bash", "grep -rn Foo src"), Hook, None);

        Assert.Equal([rule.Id], first.FactIds);
        Assert.Equal(("", 0), (again.Text, again.FactIds.Count));
        Assert.Equal([rule.Id], other.FactIds);
    }

    [Fact]
    public async Task ToolPush_HeldUnacknowledged_NotPushedTwice()
    {
        var push = await StartAsync();
        var rule = await RuleAsync("Search an indexed repo through the graph, not grep.", "Bash", @"\bgrep\b");

        var first = await push.PushAsync(Call("s1", _home, "Bash", "grep a") with { Acks = true }, Hook, None);
        var second = await push.PushAsync(Call("s1", _home, "Bash", "grep b") with { Acks = true }, Hook, None);

        Assert.Equal([rule.Id], first.FactIds);
        Assert.NotEqual(0, first.PushId);
        Assert.Empty(second.FactIds);
    }

    [Fact]
    public async Task ToolPush_WorkRule_NeverReachesAPersonalSession()
    {
        var push = await StartAsync();
        var rule = await RuleAsync("Acme builds run through the Acme gate script.", "Bash", @"\bdotnet build\b", _work);

        var personal = await push.PushAsync(Call("s1", _home, "Bash", "dotnet build"), Hook, None);
        var nowhere = await push.PushAsync(Call("s2", _root, "Bash", "dotnet build"), Hook, None);
        var work = await push.PushAsync(Call("s3", _acme, "Bash", "dotnet build"), Hook, None);

        Assert.Equal((0, 0), (personal.FactIds.Count, nowhere.FactIds.Count));
        Assert.Equal([rule.Id], work.FactIds);
    }

    [Fact]
    public async Task ToolPush_RetiredRule_NotPushed_NewWordingKeepsTheTrigger()
    {
        var push = await StartAsync();
        var retired = await RuleAsync("Old rule about grep.", "Bash", @"\bgrep\b");
        await _memory.RetireFactAsync(new FactRef(retired.Id), "gone", ChangeContext.Owner, None);
        var kept = await RuleAsync("Rule about rg, first wording.", "Bash", @"\brg\b");
        var reworded = await _memory.UpdateFactAsync(new FactRef(kept.Id),
            new FactPatch("Rule about rg, second wording."), kept.Revision, ChangeContext.Owner, None);

        var grep = await push.PushAsync(Call("s1", _home, "Bash", "grep x"), Hook, None);
        var rg = await push.PushAsync(Call("s1", _home, "Bash", "rg x"), Hook, None);

        Assert.Empty(grep.FactIds);
        Assert.NotEqual(kept.Id, reworded.Id);
        Assert.Equal((@"\brg\b", "Bash"), (reworded.TriggerMatch, reworded.TriggerTool));
        Assert.Equal([reworded.Id], rg.FactIds);
    }

    [Fact]
    public async Task ToolPush_TurnBudgetSpent_PushesNothing_RuleStaysPushable()
    {
        var push = await StartAsync(new PushBudget(1));
        var first = await RuleAsync("Rule one about grep.", "Bash", @"\bgrep\b");
        var second = await RuleAsync("Rule two about rg.", "Bash", @"\brg\b");

        await push.NextTurnAsync("s1", Hook, None);
        var one = await push.PushAsync(Call("s1", _home, "Bash", "grep x"), Hook, None);
        var spent = await push.PushAsync(Call("s1", _home, "Bash", "rg x"), Hook, None);
        await push.NextTurnAsync("s1", Hook, None);
        var next = await push.PushAsync(Call("s1", _home, "Bash", "rg x"), Hook, None);

        Assert.Equal([first.Id], one.FactIds);
        Assert.Empty(spent.FactIds);
        Assert.Equal([second.Id], next.FactIds);
    }

    [Fact]
    public async Task ToolPush_ThreeMatch_CallCapHolds_RestNamedInTheNote()
    {
        var push = await StartAsync();
        var rules = new List<FactView>();
        for (var i = 0; i < 4; i++)
            rules.Add(await RuleAsync($"Rule {i} about grep.", "Bash", @"\bgrep\b"));

        var r = await push.PushAsync(Call("s1", _home, "Bash", "grep x"), Hook, None);

        Assert.Equal(PushBudget.Default.FactsPerCall, r.FactIds.Count);
        Assert.True(r.Truncated);
        Assert.Contains("more: " + rules[3].DisplayId, r.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolPush_WithoutTool_ReadsNoTrigger()
    {
        var push = await StartAsync();
        await RuleAsync("Search an indexed repo through the graph, not grep.", "Bash", ".");

        var r = await push.PushAsync(new PushQuery("s1", _home, [], [], []) { ToolInput = "grep x" }, Hook, None);

        Assert.Empty(r.FactIds);
    }

    [Theory]
    [InlineData("Bash", null)]
    [InlineData(null, "grep")]
    [InlineData("Bash", "(unclosed")]
    [InlineData("Bash", @"(?<=x)grep")] // lookbehind: the non-backtracking engine refuses it
    [InlineData("Bash", @"(a)\1")] // backreference
    [InlineData("Ba(sh", "grep")]
    [InlineData("Bash)|(.*", "grep")] // the tool list is never a regex: no escape out of it
    [InlineData("Ba.h", "grep")]
    [InlineData("Bash||Grep", "grep")]
    public async Task AddFact_TriggerTheHubCannotRun_Refused(string? tool, string? match)
    {
        await StartAsync();

        await Assert.ThrowsAsync<RefusedException>(() => RuleAsync("A rule.", tool, match));
    }

    [Fact]
    public async Task UpdateFact_TriggerSetInPlace_ThenCleared()
    {
        var push = await StartAsync();
        var fact = await RuleAsync("Search through the graph, not grep.", null, null);

        var set = await _memory.UpdateFactAsync(new FactRef(fact.Id),
            new FactPatch { TriggerTool = "Bash", TriggerMatch = @"\bgrep\b" }, fact.Revision, ChangeContext.Owner,
            None);
        var hit = await push.PushAsync(Call("s1", _home, "Bash", "grep x"), Hook, None);
        var matchOnly = await _memory.UpdateFactAsync(new FactRef(fact.Id), new FactPatch { TriggerMatch = @"\brg\b" },
            set.Revision, ChangeContext.Owner, None);
        var cleared = await _memory.UpdateFactAsync(new FactRef(fact.Id), new FactPatch { TriggerTool = "" },
            matchOnly.Revision, ChangeContext.Owner, None);
        var none = await push.PushAsync(Call("s2", _home, "Bash", "rg x"), Hook, None);

        Assert.Equal((fact.Id, "Bash", @"\bgrep\b"),
            (set.Id, set.TriggerTool, set.TriggerMatch)); // in place: no new fact
        Assert.Equal([fact.Id], hit.FactIds);
        Assert.Equal(("Bash", @"\brg\b"), (matchOnly.TriggerTool, matchOnly.TriggerMatch));
        Assert.Equal((fact.Id, null, null), (cleared.Id, cleared.TriggerTool, cleared.TriggerMatch));
        Assert.Empty(none.FactIds);
    }

    [Theory]
    [InlineData("Bash", "Bash|PowerShell", true)]
    [InlineData("PowerShell", "Bash|PowerShell", true)]
    [InlineData("BashOutput", "Bash|PowerShell", false)]
    [InlineData("bash", "Bash", false)]
    [InlineData("mcp__ldr__search", "mcp__ldr__*", true)]
    [InlineData("mcp__ldr", "mcp__ldr__*", false)]
    [InlineData("mcp__x__ldr__y", "mcp__*__y", true)]
    public void ToolMatches_NamesAndGlobs(string tool, string list, bool fires)
    {
        Assert.Equal(fires, FactTriggers.ToolMatches(tool, list));
    }

    /// <summary>A call's matching stops at its budget: the rules not matched by then do not fire and are counted (fail open).</summary>
    [Fact]
    public void FiredBy_BudgetSpent_NothingFires_TheToolsRulesCounted()
    {
        var triggers = new FactTriggers(Unhurried);
        (long, string, string)[] rules = [(1, "Bash", "grep"), (2, "Grep", "."), (3, "Bash|PowerShell", "grep")];

        var spent = triggers.FiredBy("Bash", "grep x", rules, TimeSpan.Zero);
        var open = triggers.FiredBy("Bash", "grep x", rules, TimeSpan.FromSeconds(5));

        Assert.Empty(spent.Fired);
        Assert.Equal(2, spent.Skipped);
        Assert.Equal([1L, 3L], open.Fired);
        Assert.Equal(0, open.Skipped);
    }

    /// <summary>
    ///     A pattern that runs past the probe's time is refused, by name of the limit. The engine checks its timeout
    ///     in
    ///     whole milliseconds, so a one-tick limit trips only on a run past about 1 ms: this pattern takes tens of
    ///     milliseconds on the probe
    ///     (a pattern found at once, like \bgrep\b, never trips it).
    /// </summary>
    [Fact]
    public void Invalid_ProbeRunsOutOfTime_RefusedWithTheLimit()
    {
        var why = FactTriggers.Invalid("Bash", "(.*[a-s]){60}zzzq", TimeSpan.FromTicks(1));

        Assert.NotNull(why);
        Assert.Contains("takes longer than", why, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Trigger limits are positive; the timeouts may also be
    ///     <see cref="System.Text.RegularExpressions.Regex.InfiniteMatchTimeout" />.
    /// </summary>
    [Theory]
    [InlineData(0, 25, 50)]
    [InlineData(-5, 25, 50)] // -1 ms is Regex.InfiniteMatchTimeout
    [InlineData(250, 0, 50)]
    [InlineData(250, -2, 50)]
    [InlineData(250, 25, 0)]
    [InlineData(250, 25, -1)]
    public void TriggerLimits_ZeroOrNegative_Refused(int probeMs, int matchMs, int budgetMs)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TriggerLimits(TimeSpan.FromMilliseconds(probeMs), TimeSpan.FromMilliseconds(matchMs),
                TimeSpan.FromMilliseconds(budgetMs)));
    }

    [Fact]
    public void TriggerLimits_DefaultsAndUnbounded_Accepted()
    {
        Assert.Equal((TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50)),
            (TriggerLimits.Default.ProbeTimeout, TriggerLimits.Default.MatchTimeout, TriggerLimits.Default.CallBudget));
        Assert.Equal(Regex.InfiniteMatchTimeout, TriggerLimits.Unbounded.ProbeTimeout);
    }

    /// <summary>
    ///     The tracked example trigger set (Fixtures/rule-triggers.example.json, the shape a machine's own set takes) holds
    ///     only patterns the hub takes (the probe run without a time limit: what the patterns are, not how fast this machine
    ///     is), and the PreToolUse matcher in deploy/hooks.settings.json names exactly its tools (D3).
    /// </summary>
    [Fact]
    public void Matcher_ReadsTrackedExampleTriggerSet()
    {
        var root = RepoRoot.Find();
        using var set = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "AgentsHub.Memory.Tests",
            "Fixtures", "rule-triggers.example.json")));
        var rules = set.RootElement.GetProperty("rules").EnumerateArray().Select(r => (
            Row: r.GetProperty("row").GetString()!,
            Tool: r.GetProperty("tool").GetString()!, Match: r.GetProperty("match").GetString()!)).ToList();
        using var settings =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "deploy", "hooks.settings.json")));
        var matcher = settings.RootElement.GetProperty("hooks").GetProperty("PreToolUse")[0].GetProperty("matcher")
            .GetString()!;

        Assert.NotEmpty(rules);
        Assert.All(rules,
            r => Assert.True(FactTriggers.Invalid(r.Tool, r.Match, Unhurried.ProbeTimeout) is null,
                $"{r.Row}: {FactTriggers.Invalid(r.Tool, r.Match, Unhurried.ProbeTimeout)}"));
        Assert.Equal(rules.SelectMany(r => r.Tool.Split('|')).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            matcher.Split('|').Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task UpdateFact_MatchWithoutAnyTrigger_Refused()
    {
        await StartAsync();
        var fact = await RuleAsync("A rule.", null, null);

        await Assert.ThrowsAsync<RefusedException>(() =>
            _memory.UpdateFactAsync(new FactRef(fact.Id), new FactPatch { TriggerMatch = "grep" }, fact.Revision,
                ChangeContext.Owner, None));
    }

    /// <summary>
    ///     The hub's share of a PreToolUse call, timed, run alone (the runner's explicit switch): 3,000 live facts,
    ///     60 of
    ///     them with a trigger; a call that fires none, and one that fires a rule the session has already been shown. p50/p95
    ///     go to the test
    ///     output; the bar is a quarter of the hook's 300 ms.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task ToolPush_Latency_p95()
    {
        var push = await StartAsync();
        for (var i = 0; i < 3000; i++)
            await _memory.AddFactAsync(new NewFact(_personal, null, FactType.Project,
                $"Plain fact number {i} about the hub and its parts.")
            {
                TriggerTool = i % 50 == 0 ? "Bash|PowerShell" : null,
                TriggerMatch = i % 50 == 0 ? $@"\bverb{i}\b|(grep|rg|Select-String)\s+-r" : null
            }, ChangeContext.Owner, None);
        Assert.Single((await push.PushAsync(Call("warm", _home, "Bash", "run verb0"), Hook, None)).FactIds);
        foreach (var (name, input, fresh) in new[]
                 {
                     ("none fires", "git status --short", false),
                     ("one fires, already shown", "run verb0 again", false),
                     ("60 fire, 3 pushed and recorded", "grep -r x", true)
                 })
        {
            var times = new List<double>();
            for (var i = 0; i < 200; i++)
            {
                var session = fresh ? $"fresh-{i}" : "warm";
                var clock = Stopwatch.StartNew();
                await push.PushAsync(Call(session, _home, "Bash", input), Hook, None);
                times.Add(clock.Elapsed.TotalMilliseconds);
            }

            times.Sort();
            var (p50, p95) = (times[99], times[189]);
            TestContext.Current.TestOutputHelper!.WriteLine(
                string.Create(CultureInfo.InvariantCulture, $"{name}: p50 {p50:F2} ms, p95 {p95:F2} ms, max {times[^1]:F2} ms"));
            Assert.True(p95 < 75, $"{name}: p95 {p95:F2} ms");
        }
    }

    [Fact]
    public async Task MergeFacts_DroppedRuleTrigger_MovesToTheKeptFact()
    {
        var push = await StartAsync();
        var kept = await RuleAsync("Search through the graph.", null, null);
        var dropped = await RuleAsync("Search through the graph, never grep.", "Bash", @"\bgrep\b");

        await _memory.MergeFactsAsync(new FactRef(kept.Id), new FactRef(dropped.Id), ChangeContext.Owner, None);
        var r = await push.PushAsync(Call("s1", _home, "Bash", "grep x"), Hook, None);

        Assert.Equal([kept.Id], r.FactIds);
    }
}