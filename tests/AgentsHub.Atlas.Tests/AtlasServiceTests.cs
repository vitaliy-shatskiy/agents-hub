using AgentsHub.Graph;

namespace AgentsHub.Atlas.Tests;

public sealed class AtlasServiceTests : IAsyncLifetime
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly string Base = PathKeys.Canonical(Path.Combine(Path.GetTempPath(), "atlas-seed"))!;
    private static readonly string R = Base + "/cafe";
    private static readonly string H = Base + "/home";
    private AtlasService _atlas = null!;

    private AtlasTestHost _h = null!;

    public async ValueTask InitializeAsync()
    {
        _h = await AtlasTestHost.CreateAsync();
        _atlas = new AtlasService(_h.Graph, _h.Ubt);
        await _h.EdgesAsync(P("{R}/Cafe.slnx"),
            P("file:{R}/Cafe.slnx -references-> solution-project:{R}/src/Cafe.Core/Cafe.Core.csproj=Cafe.Core"),
            P("file:{R}/Cafe.slnx -references-> solution-project:{R}/src/Cafe.Cli/Cafe.Cli.csproj=Cafe.Cli"));
        await _h.EdgesAsync(P("{R}/src/Cafe.Cli/Cafe.Cli.csproj"),
            P(
                "solution-project:{R}/src/Cafe.Cli/Cafe.Cli.csproj=Cafe.Cli -references-> solution-project:{R}/src/Cafe.Core/Cafe.Core.csproj=Cafe.Core"),
            P(
                "solution-project:{R}/src/Cafe.Cli/Cafe.Cli.csproj=Cafe.Cli -references-> package:System.CommandLine=System.CommandLine"));
        await _h.EdgesAsync(P("{R}/src/Cafe.Core/Cafe.Core.csproj"),
            P(
                "solution-project:{R}/src/Cafe.Core/Cafe.Core.csproj=Cafe.Core -references-> package:Microsoft.Data.Sqlite=Microsoft.Data.Sqlite"),
            P(
                "solution-project:{R}/src/Cafe.Core/Cafe.Core.csproj=Cafe.Core -references-> file:{R}/src/Cafe.Contracts/orders.proto"),
            P("file:{R}/src/Cafe.Core/Cafe.Core.csproj -cites-> decision:{R}@D85=D85"));
        await _h.EdgesAsync(P("{R}/src/Cafe.Core/OrderStore.cs"),
            P("file:{R}/src/Cafe.Core/OrderStore.cs -cites-> decision:{R}@D84=D84"),
            P("file:{R}/src/Cafe.Core/OrderStore.cs -cites-> decision:{R}@D85=D85"));
        await _h.EdgesAsync(P("{R}/src/Cafe.Core/Data/Db.cs"),
            P("file:{R}/src/Cafe.Core/Data/Db.cs -cites-> decision:{R}@D84=D84"),
            P("file:{R}/src/Cafe.Core/Data/Db.cs -cites-> decision:{R}@D184=D184"));
        await _h.EdgesAsync(P("{R}/docs/notes.md"), P("file:{R}/docs/notes.md -cites-> decision:{R}@D84=D84"),
            P("file:{R}/docs/notes.md -cites-> decision:{R}@D12=D12"));
        await _h.EdgesAsync(P("{H}/skills/brew-coffee/SKILL.md"),
            P("file:{H}/skills/brew-coffee/SKILL.md -implements-> skill:brew-coffee=brew-coffee"),
            P("skill:brew-coffee=brew-coffee -names-> agent:barista=barista"),
            P("skill:brew-coffee=brew-coffee -names-> script:{H}/tools/kettle-guard.js"),
            P("file:{H}/skills/brew-coffee/SKILL.md -cites-> decision:{H}@D3=D3"));
        await _h.EdgesAsync(P("{H}/settings.json"),
            P("file:{H}/settings.json -runs-> hook:PreToolUse:kettle-guard=kettle-guard"),
            P("file:{H}/settings.json -runs-> hook:Stop:kettle-guard=kettle-guard"));
        await _h.EdgesAsync(P("{H}/hooks.manifest.json"),
            P("hook:PreToolUse:kettle-guard=kettle-guard -runs-> script:{H}/tools/kettle-guard.js"));
        await _h.EdgesAsync(P("{H}/tools/kettle-guard.js"),
            P("script:{H}/tools/kettle-guard.js -runs-> script:{H}/tools/lib/util.js"),
            P("script:{H}/tools/kettle-guard.js -runs-> script:$CLAUDE_PROJECT_DIR/missing.sh?"),
            P("file:{H}/tools/kettle-guard.js -implements-> script:{H}/tools/kettle-guard.js"));
        await _h.EdgesAsync(P("{H}/tools/lib/util.js"),
            P("script:{H}/tools/lib/util.js -runs-> script:{H}/tools/steam.ps1"),
            P("script:{H}/tools/lib/util.js -runs-> script:{H}/tools/kettle-guard.js"));
        await _h.EdgesAsync(P("{H}/tools/steam.ps1"),
            P("script:{H}/tools/steam.ps1 -runs-> script:{H}/tools/deep/boil.js"));
        await _h.EdgesAsync("cards/orders.md", P("fact:F-1=F-1 -cites-> file:{R}/src/Cafe.Core/OrderStore.cs"),
            "card:cards/orders.md=orders -links-to-> card:cards/menu.md=menu");
    }

    public async ValueTask DisposeAsync()
    {
        await _h.DisposeAsync();
    }

    private static string P(string text)
    {
        return text.Replace("{R}", R, StringComparison.Ordinal).Replace("{H}", H, StringComparison.Ordinal);
    }

    private Task<AtlasAnswer> Ask(AtlasQuestion q, string subject, int limit = 30)
    {
        return _atlas.AskAsync(new AtlasQuery(q, P(subject), limit), None);
    }

    private static string Row(params object?[] cells)
    {
        return string.Join(',', cells.Select(c => Toon.Scalar(c is string t ? P(t) : c)));
    }

    private static string Line(string key, string value)
    {
        return Toon.Line(key, P(value)) + "\n";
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

    [Fact]
    public async Task DependsOn_Project_ItsReferencesOneHop()
    {
        var a = await Ask(AtlasQuestion.DependsOn, "Cafe.Cli.csproj");
        Assert.Equal(Line("subject", "solution-project:{R}/src/Cafe.Cli/Cafe.Cli.csproj") +
                     "dependsOn[2]{edge,kind,key,label,unresolved}:\n"
                     + "  " + Row("references", "solution-project", "{R}/src/Cafe.Core/Cafe.Core.csproj", "Cafe.Core",
                         false) + "\n"
                     + "  " + Row("references", "package", "System.CommandLine", "System.CommandLine", false) + "\n",
            a.Text);
        Assert.Equal(2, a.Rows);
        Assert.False(a.Truncated);
    }

    [Fact]
    public async Task DependsOn_Skill_WhatItNames()
    {
        var a = await Ask(AtlasQuestion.DependsOn, "skill:brew-coffee");
        Assert.Equal(
        [
            Row("names", "script", "{H}/tools/kettle-guard.js", "kettle-guard.js", false),
            Row("names", "agent", "barista", "barista", false)
        ], Rows(a));
    }

    [Fact]
    public async Task DependedOnBy_Project_ProjectsSolutionAndCiters()
    {
        var core = await Ask(AtlasQuestion.DependedOnBy, "Cafe.Core.csproj");
        Assert.Equal([
            Row("references", "file", "{R}/Cafe.slnx", "Cafe.slnx", false),
            Row("references", "solution-project", "{R}/src/Cafe.Cli/Cafe.Cli.csproj", "Cafe.Cli", false)
        ], Rows(core));
        var store = await Ask(AtlasQuestion.DependedOnBy, "OrderStore.cs");
        Assert.Equal(["cites,fact,F-1,F-1,false"], Rows(store));
        var d84 = await Ask(AtlasQuestion.DependedOnBy, "D84");
        Assert.Equal([
            Row("cites", "file", "{R}/docs/notes.md", "notes.md", false),
            Row("cites", "file", "{R}/src/Cafe.Core/Data/Db.cs", "Db.cs", false),
            Row("cites", "file", "{R}/src/Cafe.Core/OrderStore.cs", "OrderStore.cs", false)
        ], Rows(d84));
        var menu = await Ask(AtlasQuestion.DependedOnBy, "card:cards/menu.md");
        Assert.Equal(["links-to,card,cards/orders.md,orders,false"], Rows(menu));
    }

    [Fact]
    public async Task Runs_Hook_ThreeHopsEachOnceWithVia()
    {
        var a = await Ask(AtlasQuestion.Runs, "hook:PreToolUse:kettle-guard");
        Assert.Equal(Line("subject", "hook:PreToolUse:kettle-guard") + "runs[4]{hops,kind,key,label,via,unresolved}:\n"
                                                                     + "  " + Row(1, "script",
                                                                         "{H}/tools/kettle-guard.js", "kettle-guard.js",
                                                                         "hook:PreToolUse:kettle-guard", false) + "\n"
                                                                     + "  " + Row(2, "script",
                                                                         "$CLAUDE_PROJECT_DIR/missing.sh", "missing.sh",
                                                                         "script:{H}/tools/kettle-guard.js", true) +
                                                                     "\n"
                                                                     + "  " + Row(2, "script", "{H}/tools/lib/util.js",
                                                                         "util.js", "script:{H}/tools/kettle-guard.js",
                                                                         false) + "\n"
                                                                     + "  " + Row(3, "script", "{H}/tools/steam.ps1",
                                                                         "steam.ps1", "script:{H}/tools/lib/util.js",
                                                                         false) + "\n",
            a.Text);
    }

    [Fact]
    public async Task Runs_Settings_TheHooksAndWhatTheyRun()
    {
        var a = await Ask(AtlasQuestion.Runs, "{H}/settings.json");
        Assert.Equal(["1,hook", "1,hook", "2,script", "3,script", "3,script"],
            [.. Rows(a).Select(r => string.Join(',', r.Split(',').Take(2)))]);
    }

    [Fact]
    public async Task Decisions_Project_TheFilesUnderItsFolder_MostCitedFirst()
    {
        var a = await Ask(AtlasQuestion.Decisions, "Cafe.Core.csproj");
        Assert.Equal(Line("subject", "solution-project:{R}/src/Cafe.Core/Cafe.Core.csproj") +
                     "files: 3\ndecisions[3]{decision,files,file}:\n"
                     + "  " + Row("D84", 2, "{R}/src/Cafe.Core/Data/Db.cs") + "\n"
                     + "  " + Row("D85", 2, "{R}/src/Cafe.Core/Cafe.Core.csproj") + "\n"
                     + "  " + Row("D184", 1, "{R}/src/Cafe.Core/Data/Db.cs") + "\n",
            a.Text);
    }

    [Fact]
    public async Task Decisions_Skill_ByTheFileThatImplementsIt()
    {
        var a = await Ask(AtlasQuestion.Decisions, "brew-coffee");
        Assert.Contains("files: 1\n", a.Text, StringComparison.Ordinal);
        Assert.Equal([Row("D3", 1, "{H}/skills/brew-coffee/SKILL.md")], Rows(a));
    }

    [Fact]
    public async Task Decisions_File_ItsOwnCitations()
    {
        var a = await Ask(AtlasQuestion.Decisions, "docs/notes.md");
        Assert.Equal([Row("D12", 1, "{R}/docs/notes.md"), Row("D84", 1, "{R}/docs/notes.md")], Rows(a));
    }

    [Fact]
    public async Task AmbiguousSubject_ListsCandidates()
    {
        var two = await Assert.ThrowsAsync<NotFoundException>(() => Ask(AtlasQuestion.Runs, "kettle-guard"));
        Assert.Equal(
            "'kettle-guard' matches 2 nodes: hook:PreToolUse:kettle-guard, hook:Stop:kettle-guard; give kind:key",
            two.Message);
        string[] events =
            ["Notification", "PostToolUse", "PreCompact", "PreToolUse", "SessionEnd", "SessionStart", "Stop"];
        await _h.EdgesAsync(P("{H}/other.json"),
            [.. events.Select(e => P($"file:{H}/other.json -runs-> hook:{e}:notify"))]);
        var seven = await Assert.ThrowsAsync<NotFoundException>(() => Ask(AtlasQuestion.Runs, "notify"));
        Assert.Equal(
            "'notify' matches 7 nodes: hook:Notification:notify, hook:PostToolUse:notify, hook:PreCompact:notify, hook:PreToolUse:notify, "
            + "hook:SessionEnd:notify, ...; give kind:key", seven.Message);
        var none = await Assert.ThrowsAsync<NotFoundException>(() => Ask(AtlasQuestion.Runs, "espresso"));
        Assert.StartsWith("no node matches 'espresso'", none.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Answer_WithinLimit_SaysTruncated()
    {
        var a = await Ask(AtlasQuestion.Runs, "hook:PreToolUse:kettle-guard", 2);
        Assert.Equal(2, a.Rows);
        Assert.True(a.Truncated);
        Assert.Equal(2, Rows(a).Count);
        Assert.Contains("runs[2]{", a.Text, StringComparison.Ordinal);
        Assert.EndsWith("\nmore: 2 not shown\n", a.Text, StringComparison.Ordinal);
        var exact = await Ask(AtlasQuestion.Runs, "hook:PreToolUse:kettle-guard", 4);
        Assert.False(exact.Truncated);
        Assert.DoesNotContain("more:", exact.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(201)]
    public async Task Limit_OutsideTheRange_Refused(int limit)
    {
        await Assert.ThrowsAsync<RefusedException>(() => Ask(AtlasQuestion.DependsOn, "skill:brew-coffee", limit));
    }

    [Fact]
    public async Task Subject_Resolution()
    {
        Assert.StartsWith(Line("subject", "decision:{R}@D84"), (await Ask(AtlasQuestion.DependedOnBy, "D84")).Text,
            StringComparison.Ordinal);
        Assert.StartsWith(Line("subject", "file:{R}/src/Cafe.Core/OrderStore.cs"),
            (await Ask(AtlasQuestion.DependedOnBy, "src\\Cafe.Core\\OrderStore.cs")).Text, StringComparison.Ordinal);
        Assert.StartsWith(Line("subject", "file:{R}/src/Cafe.Core/Cafe.Core.csproj"),
            (await Ask(AtlasQuestion.Decisions, "file:Cafe.Core.csproj")).Text,
            StringComparison.Ordinal);
        Assert.StartsWith(Line("subject", "solution-project:{R}/src/Cafe.Core/Cafe.Core.csproj"),
            (await Ask(AtlasQuestion.DependsOn, "Cafe.Core")).Text,
            StringComparison.Ordinal);
        Assert.StartsWith(Line("subject", "script:{H}/tools/kettle-guard.js"),
            (await Ask(AtlasQuestion.Runs, "KETTLE-GUARD.JS")).Text, StringComparison.Ordinal);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            Ask(AtlasQuestion.DependsOn, "ore.csproj"));
        await Assert.ThrowsAsync<RefusedException>(() => Ask(AtlasQuestion.DependsOn, " "));
    }

    [Fact]
    public async Task Subject_KindNamed_FoundPastManyNodesOfOtherKinds()
    {
        await _h.EdgesAsync(P("{H}/many.md"),
            [.. Enumerable.Range(0, 60).Select(i => P($"file:{H}/many.md -names-> file:{H}/d{i}/review"))]);
        await _h.EdgesAsync(P("{H}/skills/review/SKILL.md"),
            P("file:{H}/skills/review/SKILL.md -implements-> skill:review=review"),
            P("skill:review=review -names-> agent:barista=barista"));
        Assert.Equal([Row("names", "agent", "barista", "barista", false)],
            Rows(await Ask(AtlasQuestion.DependsOn, "skill:REVIEW")));
        var files = await Assert.ThrowsAsync<NotFoundException>(() => Ask(AtlasQuestion.DependsOn, "review"));
        Assert.Contains("matches 51 or more nodes", files.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostileLabel_StaysValidToon()
    {
        await _h.EdgesAsync(P("{H}/agents/odd.md"), P("agent:odd=odd -names-> skill:x, y: \"z\"=x, y: \"z\""));
        var a = await Ask(AtlasQuestion.DependsOn, "agent:odd");
        Assert.Equal(["names,skill,\"x, y: \\\"z\\\"\",\"x, y: \\\"z\\\"\",false"], Rows(a));
    }
}