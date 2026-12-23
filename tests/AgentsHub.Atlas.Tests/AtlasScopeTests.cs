using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using AgentsHub.Graph;
using AgentsHub.Graph.Persistence;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Atlas.Tests;

/// <summary>
/// What a question may see and what it costs: the organisations of its project, a row count bounded in the store, no write.
/// Personal home <c>{H}</c>; work repository <c>{W}</c> (Acme); Globex is a second work organisation.
/// </summary>
public sealed class AtlasScopeTests : IAsyncLifetime
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly string Base = PathKeys.Canonical(Path.Combine(Path.GetTempPath(), "atlas-scope"))!;
    private static readonly string H = Base + "/home";
    private static readonly string W = Base + "/acme";
    private static readonly string I = Base + "/impl";
    private AtlasService _atlas = null!;

    private AtlasTestHost _h = null!;
    private SpyLog _log = null!;

    public async ValueTask InitializeAsync()
    {
        _h = await AtlasTestHost.CreateAsync();
        var globex = await _h.Ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
        await _h.Ubt.CreateProjectAsync(_h.Personal, "HOME", "Home", ChangeContext.Owner, None);
        await _h.Ubt.CreateProjectAsync(_h.Work, "ACME", "Acme", ChangeContext.Owner, None);
        await _h.Ubt.CreateProjectAsync(globex, "GLOB", "Globex", ChangeContext.Owner, None);
        await _h.EdgesAsync(P("{H}/skills/brew/SKILL.md"), "skill:brew -names-> agent:barista",
            P("skill:brew -names-> script:{H}/tools/kettle.js"),
            "agent:barista -names-> agent:taster");
        await _h.EdgesAsync(P("{H}/settings.json"), P("hook:Stop:kettle -runs-> script:{H}/tools/kettle.js"));
        await _h.EdgesAsync(P("{H}/a/Notes.md"), P("file:{H}/a/Notes.md -references-> repo:{H}"),
            P("file:{H}/b/Notes.md -references-> repo:{H}"));
        await _h.EdgesAsync(P("{H}/docs/x.md"), P("file:{H}/docs/x.md -cites-> decision:{H}@D1=D1"));
        await _h.EdgesInAsync(_h.Work, P("{W}/src/Secret.cs"), P("file:{W}/src/Secret.cs -names-> skill:brew"),
            "skill:brew -names-> agent:acme-reviewer",
            "skill:brew -names-> agent:taster", P("script:{H}/tools/kettle.js -runs-> script:{W}/deploy.ps1"));
        await _h.EdgesInAsync(_h.Work, P("{W}/Notes.md"), P("file:{W}/Notes.md -references-> repo:{W}"));
        await _h.EdgesInAsync(_h.Work, P("{H}/docs/w.md"), P("file:{H}/docs/w.md -cites-> decision:{H}@D1=D1"),
            P("file:{H}/docs/w.md -cites-> decision:{W}@D9=D9"));
        // each row is hidden by one filter alone: written as Personal, then moved to Acme behind the writer (which would raise the rows around it too)
        await _h.EdgesAsync(P("{H}/skills/brew/more.md"), "skill:brew -names-> agent:ghost");
        await NodeToWorkAsync("agent:ghost"); // AdjacentAsync: the node
        await _h.EdgesAsync(P("{H}/tools/kettle.js"), P("script:{H}/tools/kettle.js -runs-> script:{H}/tools/ghost.js"),
            P("script:{H}/tools/kettle.js -runs-> script:{H}/tools/quiet.js"));
        await NodeToWorkAsync("script:{H}/tools/ghost.js"); // StepAsync: the node
        await EdgeToWorkAsync("script:{H}/tools/kettle.js", "runs", "script:{H}/tools/quiet.js"); // StepAsync: the edge
        await _h.EdgesAsync(P("{H}/docs/x2.md"), P("file:{H}/docs/x.md -cites-> decision:{H}@D2=D2"),
            P("file:{H}/docs/x.md -cites-> decision:{H}@D3=D3"));
        await EdgeToWorkAsync("file:{H}/docs/x.md", "cites", "decision:{H}@D2"); // CitationsAsync: the edge
        await NodeToWorkAsync("decision:{H}@D3"); // CitationsAsync: the target
        await _h.EdgesAsync(P("{H}/docs/s.md"), P("file:{H}/docs/s.md -cites-> decision:{H}@D4=D4"));
        await NodeToWorkAsync("file:{H}/docs/s.md"); // CitationsAsync: the citing file
        await _h.EdgesAsync(I + "/a.cs", $"file:{I}/a.cs -implements-> skill:grind",
            $"file:{I}/a.cs -cites-> decision:{I}@D5=D5");
        await _h.EdgesAsync(I + "/b.cs", $"file:{I}/b.cs -implements-> skill:grind",
            $"file:{I}/b.cs -cites-> decision:{I}@D6=D6");
        await EdgeToWorkAsync($"file:{I}/b.cs", "implements",
            "skill:grind"); // CitationsAsync, the implementing files: the edge
        _log = new SpyLog();
        _atlas = new AtlasService(Spy.Over<IGraphService>(_h.Graph, _log), Spy.Over<IUbtService>(_h.Ubt, _log));
    }

    public async ValueTask DisposeAsync()
    {
        await _h.DisposeAsync();
    }

    private static string P(string text)
    {
        return text.Replace("{H}", H, StringComparison.Ordinal).Replace("{W}", W, StringComparison.Ordinal);
    }

    private Task NodeToWorkAsync(string spec)
    {
        return _h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<GraphDbContext>();
            var r = Seed.Ref(P(spec));
            (await db.Nodes.SingleAsync(n => n.Kind == r.Kind && n.Key == r.Key, c)).OrgId = _h.Work;
            return await db.SaveChangesAsync(c);
        }, None);
    }

    private Task EdgeToWorkAsync(string from, string kind, string to)
    {
        return _h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<GraphDbContext>();
            var (a, b) = (Seed.Ref(P(from)), Seed.Ref(P(to)));
            var fromId = (await db.Nodes.SingleAsync(n => n.Kind == a.Kind && n.Key == a.Key, c)).Id;
            var toId = (await db.Nodes.SingleAsync(n => n.Kind == b.Kind && n.Key == b.Key, c)).Id;
            (await db.Edges.SingleAsync(e => e.FromId == fromId && e.ToId == toId && e.Kind == kind && !e.IsRemoved, c))
                .OrgId = _h.Work;
            return await db.SaveChangesAsync(c);
        }, None);
    }

    private Task<AtlasAnswer> Ask(AtlasQuestion q, string subject, string? project, int limit = 30)
    {
        return _atlas.AskAsync(new AtlasQuery(q, P(subject), limit, project), None);
    }

    private static List<string> Rows(AtlasAnswer a)
    {
        return
        [
            .. a.Text.Split('\n').SkipWhile(l => !l.Contains("]{", StringComparison.Ordinal)).Skip(1)
                .TakeWhile(l => l.StartsWith("  ", StringComparison.Ordinal))
                .Select(l => l.Trim())
        ];
    }

    private static string Row(params object?[] cells)
    {
        return string.Join(',', cells.Select(c => Toon.Scalar(c is string t ? P(t) : c)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("HOME")]
    [InlineData("GLOB")]
    public async Task NoProjectOrNotAcme_NeverAWorkNodeEdgeOrPath(string? project)
    {
        var names = await Ask(AtlasQuestion.DependsOn, "skill:brew", project);
        Assert.Equal(
        [
            Row("names", "script", "{H}/tools/kettle.js", "kettle.js", false),
            Row("names", "agent", "barista", "barista", false)
        ], Rows(names));
        Assert.Equal((2, false), (names.Rows, names.Truncated));
        Assert.Empty(Rows(await Ask(AtlasQuestion.DependedOnBy, "skill:brew", project)));
        Assert.Equal([Row(1, "script", "{H}/tools/kettle.js", "kettle.js", "hook:Stop:kettle", false)],
            Rows(await Ask(AtlasQuestion.Runs, "hook:Stop:kettle", project)));
        var decisions = await Ask(AtlasQuestion.Decisions, "repo:{H}", project);
        Assert.Contains("files: 3\n", decisions.Text, StringComparison.Ordinal);
        Assert.Equal([Row("D1", 1, "{H}/docs/x.md")], Rows(decisions));
        Assert.Equal(1, decisions.Rows);
        var implemented = await Ask(AtlasQuestion.Decisions, "skill:grind", project);
        Assert.Contains("files: 1\n", implemented.Text, StringComparison.Ordinal);
        Assert.Equal([Row("D5", 1, I + "/a.cs")], Rows(implemented));
        var exact = await Assert.ThrowsAsync<NotFoundException>(() =>
            Ask(AtlasQuestion.DependsOn, "file:{W}/src/Secret.cs", project));
        var none = await Assert.ThrowsAsync<NotFoundException>(() =>
            Ask(AtlasQuestion.DependsOn, "file:{W}/src/Nothing.cs", project));
        Assert.Equal(none.Message.Replace("Nothing.cs", "Secret.cs", StringComparison.Ordinal), exact.Message);
        Assert.StartsWith("no node matches",
            (await Assert.ThrowsAsync<NotFoundException>(() => Ask(AtlasQuestion.DependsOn, "Secret.cs", project)))
            .Message,
            StringComparison.Ordinal);
        Assert.StartsWith("no node matches",
            (await Assert.ThrowsAsync<NotFoundException>(() => Ask(AtlasQuestion.DependsOn, "acme-reviewer", project)))
            .Message,
            StringComparison.Ordinal);
        var notes = await Assert.ThrowsAsync<NotFoundException>(() =>
            Ask(AtlasQuestion.DependsOn, "Notes.md", project));
        Assert.Equal(P("'Notes.md' matches 2 nodes: file:{H}/a/Notes.md, file:{H}/b/Notes.md; give kind:key"),
            notes.Message);
    }

    [Fact]
    public async Task WorkProject_ItsOrganisationAndThePersonalOnes()
    {
        Assert.Equal([
                Row("names", "script", "{H}/tools/kettle.js", "kettle.js", false),
                Row("names", "agent", "acme-reviewer", "acme-reviewer", false),
                Row("names", "agent", "barista", "barista", false), Row("names", "agent", "ghost", "ghost", false),
                Row("names", "agent", "taster", "taster", false)
            ],
            Rows(await Ask(AtlasQuestion.DependsOn, "skill:brew", "ACME")));
        Assert.Equal([Row("names", "file", "{W}/src/Secret.cs", "Secret.cs", false)],
            Rows(await Ask(AtlasQuestion.DependedOnBy, "skill:brew", "acme")));
        Assert.Equal([
            Row(1, "script", "{H}/tools/kettle.js", "kettle.js", "hook:Stop:kettle", false),
            Row(2, "script", "{W}/deploy.ps1", "deploy.ps1", "script:{H}/tools/kettle.js", false),
            Row(2, "script", "{H}/tools/ghost.js", "ghost.js", "script:{H}/tools/kettle.js", false),
            Row(2, "script", "{H}/tools/quiet.js", "quiet.js", "script:{H}/tools/kettle.js", false)
        ], Rows(await Ask(AtlasQuestion.Runs, "hook:Stop:kettle", "ACME")));
        var decisions = await Ask(AtlasQuestion.Decisions, "repo:{H}", "ACME");
        Assert.Contains("files: 5\n", decisions.Text, StringComparison.Ordinal);
        Assert.Equal([
            Row("D1", 2, "{H}/docs/w.md"), Row("D9", 1, "{H}/docs/w.md"), Row("D2", 1, "{H}/docs/x.md"),
            Row("D3", 1, "{H}/docs/x.md"),
            Row("D4", 1, "{H}/docs/s.md")
        ], Rows(decisions));
        var implemented = await Ask(AtlasQuestion.Decisions, "skill:grind", "ACME");
        Assert.Contains("files: 2\n", implemented.Text, StringComparison.Ordinal);
        Assert.Equal([Row("D5", 1, I + "/a.cs"), Row("D6", 1, I + "/b.cs")], Rows(implemented));
    }

    [Fact]
    public async Task UnknownProject_NotFound()
    {
        var e = await Assert.ThrowsAsync<NotFoundException>(() => Ask(AtlasQuestion.DependsOn, "skill:brew", "NOPE"));
        Assert.Equal("project NOPE does not exist", e.Message);
    }

    [Fact]
    public async Task Edges_OnlyTheLimitIsFetched_TheRestCounted()
    {
        string[] many = [.. Enumerable.Range(0, 250).Select(i => $"skill:big -names-> agent:a{i:D3}")];
        await _h.EdgesAsync(P("{H}/skills/big/SKILL.md"), many);
        await _h.EdgesAsync(P("{H}/skills/big/more.md"),
            many);
        _log.Rows.Clear();
        var a = await Ask(AtlasQuestion.DependsOn, "skill:big", null, 5);
        Assert.Equal([.. Enumerable.Range(0, 5).Select(i => Row("names", "agent", $"a{i:D3}", $"a{i:D3}", false))],
            Rows(a));
        Assert.EndsWith("\nmore: 245 not shown\n", a.Text, StringComparison.Ordinal);
        Assert.Equal((5, true), (a.Rows, a.Truncated));
        Assert.InRange(_log.Rows.Max(), 1, 5);
    }

    [Fact]
    public async Task Runs_TheWalkIsCapped_TheRestSaidAsOrMore()
    {
        await _h.EdgesAsync(P("{H}/wide.json"),
            [.. Enumerable.Range(0, 250).Select(i => P($"hook:Stop:wide -runs-> script:{{H}}/w/s{i:D3}.js"))]);
        await _h.EdgesAsync(P("{H}/w/all.js"),
        [
            .. Enumerable.Range(0, 250)
                .Select(i => P($"script:{{H}}/w/s{i:D3}.js -runs-> script:{{H}}/w/deep{i:D3}.js"))
        ]);
        _log.Rows.Clear();
        var a = await Ask(AtlasQuestion.Runs, "hook:Stop:wide", null, 3);
        Assert.Equal(
        [
            .. Enumerable.Range(0, 3).Select(i =>
                Row(1, "script", $"{{H}}/w/s{i:D3}.js", $"s{i:D3}.js", "hook:Stop:wide", false))
        ], Rows(a));
        // 200 of the first hop's 250 were walked, nothing behind them: 247 are known to be left out, and what they run is not counted
        Assert.EndsWith("\nmore: 247 or more not shown\n", a.Text, StringComparison.Ordinal);
        Assert.True(a.Truncated);
        Assert.InRange(_log.Rows.Max(), 1, AtlasService.MaxLimit);
    }

    [Fact]
    public async Task Decisions_GroupedInTheStore_OnlyTheLimitIsFetched()
    {
        for (var i = 0; i < 300; i++)
            await _h.EdgesAsync(P($"{{H}}/big/f{i:D3}.cs"),
                P($"file:{{H}}/big/f{i:D3}.cs -cites-> decision:{{H}}/big@D1=D1"),
                P($"file:{{H}}/big/f{i:D3}.cs -cites-> decision:{{H}}/big@D{1000 - i}=D{1000 - i}"));
        await _h.EdgesAsync(P("{H}/big/.git"), P("file:{H}/big/f000.cs -references-> repo:{H}/big"));
        _log.Rows.Clear();
        var a = await Ask(AtlasQuestion.Decisions, "repo:{H}/big", null, 4);
        Assert.Contains("files: 300\n", a.Text, StringComparison.Ordinal);
        Assert.Equal(
        [
            Row("D1", 300, "{H}/big/f000.cs"), Row("D701", 1, "{H}/big/f299.cs"), Row("D702", 1, "{H}/big/f298.cs"),
            Row("D703", 1, "{H}/big/f297.cs")
        ], Rows(a));
        Assert.EndsWith("\nmore: 297 not shown\n", a.Text, StringComparison.Ordinal);
        Assert.InRange(_log.Rows.Max(), 1, 4);
    }

    [Fact]
    public async Task Queries_CallNoWriter()
    {
        var before = await ChangesAsync();
        await Ask(AtlasQuestion.DependsOn, "skill:brew", "ACME");
        await Ask(AtlasQuestion.DependedOnBy, "skill:brew", "ACME");
        await Ask(AtlasQuestion.Runs, "hook:Stop:kettle", null);
        await Ask(AtlasQuestion.Decisions, "repo:{H}", "HOME");
        await Ask(AtlasQuestion.Decisions, "skill:brew", null);
        await Assert.ThrowsAsync<NotFoundException>(() => Ask(AtlasQuestion.Runs, "Notes.md", null));
        Assert.Empty(_log.Writes);
        Assert.NotEmpty(_log.Rows);
        Assert.Equal(before, await ChangesAsync());
    }

    [Fact]
    public async Task Subject_APathInAnySpelling_IsOneKey()
    {
        var typed = "file:" + (H + "//docs/x.md").Replace('/', '\\') + "\\";
        Assert.StartsWith(Toon.Line("subject", P("file:{H}/docs/x.md")) + "\n",
            (await Ask(AtlasQuestion.Decisions, typed, null)).Text, StringComparison.Ordinal);
        Assert.StartsWith(Toon.Line("subject", P("file:{H}/docs/x.md")) + "\n",
            (await Ask(AtlasQuestion.Decisions, "docs\\\\x.md", null)).Text, StringComparison.Ordinal);
    }

    private Task<int> ChangesAsync()
    {
        return _h.Db.Reader.ReadAsync<GraphDbContext, int>(async (db, c) =>
            await db.Nodes.CountAsync(c) + await db.Edges.CountAsync(c) +
            await db.Edges.CountAsync(e => e.IsRemoved, c), None);
    }
}

public sealed class SpyLog
{
    public List<string> Writes { get; } = [];
    public List<int> Rows { get; } = [];
}

public static class Spy
{
    public static T Over<T>(T inner, SpyLog log) where T : class
    {
        var proxy = DispatchProxy.Create<T, SpyProxy<T>>();
        ((SpyProxy<T>)(object)proxy).Set(inner, log);
        return proxy;
    }
}

public class SpyProxy<T> : DispatchProxy where T : class
{
    private T _inner = null!;
    private SpyLog _log = null!;

    internal void Set(T inner, SpyLog log)
    {
        (_inner, _log) = (inner, log);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        if (targetMethod.GetParameters().Any(p => p.ParameterType == typeof(ChangeContext)))
        {
            _log.Writes.Add(targetMethod.Name);
            throw new InvalidOperationException($"{targetMethod.Name} writes");
        }

        object? result;
        try
        {
            result = targetMethod.Invoke(_inner, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }

        if (result is Task { IsCompletedSuccessfully: true } done)
            _log.Rows.Add(Count(done.GetType().GetProperty("Result")?.GetValue(done)));
        else if (result is Task pending)
            return Noted(targetMethod.ReturnType, pending);
        return result;
    }

    private object Noted(Type type, Task pending)
    {
        return typeof(SpyProxy<T>).GetMethod(nameof(NotedAsync), BindingFlags.NonPublic | BindingFlags.Instance)!
            .MakeGenericMethod(type.GetGenericArguments()[0])
            .Invoke(this, [pending])!;
    }

    private async Task<TResult> NotedAsync<TResult>(Task<TResult> pending)
    {
        var value = await pending;
        _log.Rows.Add(Count(value));
        return value;
    }

    private static int Count(object? value)
    {
        return value switch
        {
            null or string => 0,
            ICollection c => c.Count,
            _ => value.GetType().GetProperties().Select(p => p.GetValue(value)).OfType<ICollection>()
                .Select(c => c.Count).DefaultIfEmpty(0).Max()
        };
    }
}