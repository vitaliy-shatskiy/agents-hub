using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using AgentsHub.Atlas;
using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Storage;
using Google.Protobuf;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Skipped where there is no Windows named pipe.</summary>
public sealed class AtlasPushHubTests : AtlasPushTestBase
{
    [Fact]
    public async Task AtlasPush_PrintsTheGeneration()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        Assert.SkipUnless(Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        await using var hub = await TestHub.StartAsync(args: TestHub.AllFeatures);
        await hub.SeedAsync();
        Fixture();
        var push = $"atlas push --config \"{Config}\" --home \"{Home}\" --write";

        var first = await AghubAsync(hub, push);
        var again = await AghubAsync(hub, push);

        Assert.True(first.Exit == 0, first.Out + first.Error);
        var lines = new[] { first.Out, again.Out }.Select(o => Regex.Match(o,
            @"^generation (\d+) at (\d\d\.\d\d\.\d{4} \d\d:\d\d)$",
            RegexOptions.Multiline)).ToList();
        Assert.All(lines, m => Assert.True(m.Success, first.Out + again.Out));
        Assert.True(long.Parse(lines[1].Groups[1].Value, CultureInfo.InvariantCulture)
                    > long.Parse(lines[0].Groups[1].Value,
                        CultureInfo.InvariantCulture)); // a re-push is a generation too
        // the time is the machine's local time, to the minute
        var at = DateTime.ParseExact(lines[1].Groups[2].Value, "dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        Assert.InRange(at, DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(1));
    }

    [Fact]
    public async Task Push_AHubRepositoryAwayNow_IsKept_ItsEdgesSurvive()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        Assert.SkipUnless(Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        var repo = Path.Combine(Tmp, "away");
        Directory.CreateDirectory(Path.Combine(Tmp, "memory"));
        await using var hub = await TestHub.StartAsync(args:
        [
            .. TestHub.AllFeatures, $"--Memory:Roots:0:Path={Path.Combine(Tmp, "memory")}",
            "--Memory:Roots:0:Org=Personal", "--Memory:Roots:0:ProjectKey=DM", $"--Memory:Roots:0:RepoPath={repo}"
        ]);
        await hub.SeedAsync();
        Fixture();
        Write("away/src/A.Cli/A.Cli.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup><ProjectReference Include=\"..\\A.Core\\A.Core.csproj\" /></ItemGroup>\n</Project>\n");
        Write("away/src/A.Core/A.Core.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        var push = $"atlas push --config \"{Config}\" --home \"{Home}\" --write";

        var first = await AghubAsync(hub, push);
        var before = await AghubAsync(hub, "atlas depends-on A.Cli.csproj");
        Directory.Move(repo, repo + "-moved"); // the configured repository is not there now
        var again = await AghubAsync(hub, push);
        var after = await AghubAsync(hub, "atlas depends-on A.Cli.csproj");

        Assert.True(first.Exit == 0, first.Out + first.Error);
        Assert.True(before.Exit == 0 && before.Out.Contains("A.Core.csproj", StringComparison.Ordinal),
            before.Out + before.Error);
        Assert.Contains("atlas push: written\n", again.Out, StringComparison.Ordinal);
        Assert.Contains($"kept (not there now): {PathKeys.Canonical(repo)}\n", again.Out, StringComparison.Ordinal);
        Assert.Matches(@"written: \d+ slots, \+0/-0 edges, 0 slots dropped", again.Out);
        Assert.Equal(before.Out,
            after.Out); // its edges survive the push, as atlas-refresh keeps a tree that is not there
    }

    /// <summary>
    ///     The CLI's own encoder (loaded from the built <c>aghub.dll</c>: this project references the CLI for its
    ///     executable only) to the hub's decoder: the snapshot that arrives is the one sent.
    /// </summary>
    [Fact]
    public void Push_Wire_RoundTrip_Attrs()
    {
        var hook = new NodeRef("hook", "Stop:x");
        var script = new NodeRef("script", "/t/x.js");
        var slots = new[]
        {
            new AtlasSlot(1, "parser:settings-hooks", "/t/s.json",
                [
                    new EdgeDraft(hook, "runs", script, 1, 7,
                        """{"quiet":true,"refs":[{"column":"A","soft":false},{"column":"B","soft":true}]}"""),
                    new EdgeDraft(script, "references", hook, 0.5),
                    new EdgeDraft(hook, "references", hook, 1, null, "{}")
                ],
                [new NodeDraft(script, "x.js", true)],
                Attrs: [new NodeAttrDraft(hook, """{"event":"Stop","order":2}""", 3), new NodeAttrDraft(script, "{}")]),
            new AtlasSlot(2, "parser:deploy-probe", "probe:pc", [], [],
                Attrs: [new NodeAttrDraft(new NodeRef("file", "/t/a"), """{"event":"Stop","order":2}""")]),
            new AtlasSlot(1, "parser:skills", "/t/SKILL.md", [], [], true, [])
        };
        var snapshot = new AtlasSnapshot([], slots, 0, [], [], [], [], 1);
        var cli = Assembly.LoadFrom(Path.ChangeExtension(AghubRunner.Exe, ".dll"));
        var encode = cli.GetType("AgentsHub.Cli.Verbs.AtlasPushVerb", true)!.GetMethod("Encode")!;

        var wire = (AtlasPushRequest)encode.Invoke(null, [snapshot, new Envelope(), "Personal", true])!;
        var back = AtlasPushService.Decode(AtlasPushRequest.Parser.ParseFrom(MessageExtensions.ToByteArray(wire)),
            new HashSet<long> { 1, 2 }, 1);

        Assert.Equal(Show(snapshot), Show(back));
        // a list, never null, whatever the slot held: null would mean "leave the slot's attributes alone" and keep stale rows
        Assert.All(back.Slots, s => Assert.NotNull(s.Attrs));
        Assert.Equal(AtlasPushLimits.Format,
            wire.Format); // an older aghub sends no format and is refused
        Assert.Contains("""hook:Stop:x {"event":"Stop","order":2} @3""", Show(back),
            StringComparison.Ordinal); // positive control: the attributes are in what is compared
        Assert.Contains("""hook:Stop:x -runs-> script:/t/x.js 1 @7 {"quiet":true,"refs":""", Show(back),
            StringComparison.Ordinal);
        Assert.Equal(1,
            wire.Strings.Count(s => s == """{"event":"Stop","order":2}""")); // each string once, the attributes too

        static string Show(AtlasSnapshot s)
        {
            return string.Join("\n", s.Slots.Select(slot => string.Join("\n",
            [
                $"slot {slot.OrgId} {slot.Origin} {slot.SourcePath} keep={slot.Keep}",
                .. slot.Edges.Select(e =>
                    FormattableString.Invariant(
                        $"  {e.From} -{e.Kind}-> {e.To} {e.Confidence} @{e.Line} {e.Attrs ?? "(none)"}")),
                .. slot.Nodes.Select(n => $"  node {n.Ref} '{n.Label}' {n.IsUnresolved}"),
                .. (slot.Attrs ?? []).Select(a => $"  attr {a.Node} {a.Json} @{a.Line}")
            ])));
        }
    }

    /// <summary>
    ///     An older <c>aghub</c> sends no format and no attributes: its push would empty every slot's attribute rows, so the
    ///     hub refuses the plan call and the write alike.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Push_FromAnAghubOfAnOlderFormat_IsRefused_BeforeAnythingIsRead(bool write)
    {
        var service = new AtlasPushService(null!, null!, null!, new AtlasPushLog(), TimeProvider.System);
        var older = new AtlasPushRequest
        { HarnessOrg = "Personal", Write = write }; // what the older encoder sends: no format

        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            service.PushAsync(older, ChangeContext.Owner, TestContext.Current.CancellationToken));

        Assert.Contains("update aghub", ex.Message, StringComparison.Ordinal);
        Assert.Contains($"format 0, the hub takes {AtlasPushLimits.Format}", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Push_FromAProcessWithoutAdministratorRights_IsRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        await using var hub = await TestHub.StartAsync(args: TestHub.AllFeatures);
        await hub.SeedAsync();
        Fixture();
        var ct = TestContext.Current.CancellationToken;
        var stem = Path.Combine(Tmp, "restricted");
        var (script, output, error) = (stem + ".cmd", stem + ".out", stem + ".err");
        await File.WriteAllLinesAsync(script,
        [
            "@echo off", "chcp 65001 >nul", $"set \"AGHUB_PIPE={hub.PipeName}\"",
            $"set \"LOCALAPPDATA={LocalAppData}\"",
            $"\"{AghubRunner.Exe}\" atlas push --config \"{Config}\" --home \"{Home}\" --write >\"{output}\" 2>\"{error}\"",
            "exit /b %ERRORLEVEL%"
        ], new UTF8Encoding(false), ct);

        var exit = OperatingSystem.IsWindows()
            ? await RestrictedProcess.RunAsync($"cmd.exe /d /c \"{script}\"", ct)
            : -1;

        Assert.Equal(1, exit);
        Assert.StartsWith("error: only the owner pushes the Atlas", await File.ReadAllTextAsync(error, ct),
            StringComparison.Ordinal);
        Assert.Equal("", await File.ReadAllTextAsync(output, ct));
    }
}
