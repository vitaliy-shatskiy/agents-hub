using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Atlas;
using AgentsHub.Cli.Verbs;
using AgentsHub.Graph;
using AgentsHub.TestSupport;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public sealed class AtlasPushVerbTests : IDisposable
{
    private readonly string _tmp = Directory.CreateTempSubdirectory("aghub-atlas-push-").FullName;

    public AtlasPushVerbTests()
    {
        Write("home/profile/settings.json",
            """{ "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "node ~/tools/shared/stopper.js" } ] } ] } }""");
        Write("home/tools/shared/stopper.js", "module.exports = {};\n");
        Write("home/.claude.json",
            """{ "mcpServers": { "kettle": { "command": "kettle-mcp", "env": { "KEY": "secret" } } } }""");
        Write("landscape/landscape.config.local.json", """
                                                       {
                                                         "sources": {
                                                           "hooks": { "settings": "~/profile/settings.json" },
                                                           "tools": { "root": "~/tools" },
                                                           "rules": { "registry": false },
                                                           "mcp": { "claudeJson": "~/.claude.json" }
                                                         },
                                                         "project": false
                                                       }
                                                       """);
    }

    private string Config => Path.Combine(_tmp, "landscape", "landscape.config.local.json");

    private string Home => Path.Combine(_tmp, "home");

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_tmp, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static FakeHub Hub()
    {
        return new FakeHub
        {
            Replies =
            {
                ["AtlasPush"] = r =>
                    ((AtlasPushRequest)r).Write
                        ? new AtlasPushReply { HarnessOrgId = 7, Slots = 3 }
                        : new AtlasPushReply { HarnessOrgId = 7, Format = AtlasPushLimits.Format }
            }
        };
    }

    [Fact]
    public async Task Push_DryRun_AsksThePlanOnly_PrintsTheCounts()
    {
        var hub = Hub();

        var (exit, output, error) = await hub.RunAsync("atlas", "push", "--config", Config, "--home", Home);

        Assert.Equal((0, ""), (exit, error));
        var plan = hub.One<AtlasPushRequest>("AtlasPush");
        Assert.Equal(("Personal", false, 0), (plan.HarnessOrg, plan.Write, plan.Slots.Count));
        Assert.StartsWith("DRY RUN, nothing sent: atlas push - add --write\ncounts: trees 1, files ", output,
            StringComparison.Ordinal);
        Assert.Contains($"not read: {Path.Combine(Home, ".claude.json")} (sources.mcp.claudeJson", output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Push_Write_SendsTheSnapshot_StringsOnce_NeverTheClaudeJson()
    {
        var hub = Hub();

        var (exit, output, error) = await hub.RunAsync("atlas", "push", "--config", Config, "--home", Home,
            "--harness-org", "Home", "--write");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(["AtlasPush", "AtlasPush"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
        var sent = (AtlasPushRequest)hub.Calls[1].Request;
        Assert.Equal(("Home", true), (sent.HarnessOrg, sent.Write));
        Assert.Equal(sent.Strings.Count, sent.Strings.Distinct(StringComparer.Ordinal).Count());
        Assert.NotEmpty(sent.Slots);
        Assert.All(sent.Slots, s => Assert.Equal(7, s.OrgId));
        Assert.All(sent.Trees, t => Assert.Equal(7, t.OrgId));
        Assert.DoesNotContain(sent.Strings,
            s => s.EndsWith(".claude.json", StringComparison.OrdinalIgnoreCase) ||
                 s.Contains("secret", StringComparison.Ordinal));
        Assert.Contains(sent.Slots.SelectMany(s => s.Edges), e =>
            sent.Strings[e.FromKey].StartsWith("Stop:", StringComparison.Ordinal)
            && sent.Strings[e.ToKey].EndsWith("/tools/shared/stopper.js", StringComparison.Ordinal));
        Assert.Contains("atlas push: written\n", output, StringComparison.Ordinal);
        Assert.Contains("written: 3 slots, +0/-0 edges, 0 slots dropped\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Push_NotTheOwner_Exit1_NothingRead()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["AtlasPush"] = _ => throw new RpcException(new Status(StatusCode.FailedPrecondition,
                    "only the owner pushes the Atlas: run aghub atlas push from an elevated terminal of the owner's account"))
            }
        };

        var (exit, _, error) = await hub.RunAsync("atlas", "push", "--config", Config, "--home", Home, "--write");

        Assert.Equal(1, exit);
        Assert.StartsWith("error: only the owner pushes the Atlas", error, StringComparison.Ordinal);
        Assert.Single(hub.Calls);
    }

    [Fact]
    public async Task Push_WriteTimesOut_SaysTheRealDeadline_AndThatSlotsMayHaveBeenWritten()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["AtlasPush"] = r => ((AtlasPushRequest)r).Write
                    ? throw new RpcException(new Status(StatusCode.DeadlineExceeded, "deadline"))
                    : new AtlasPushReply { HarnessOrgId = 7, Format = AtlasPushLimits.Format }
            }
        };

        var (exit, output, error) = await hub.RunAsync("atlas", "push", "--config", Config, "--home", Home, "--write");

        Assert.Equal((2, ""), (exit, output));
        Assert.Equal(
            "error: hub did not answer within 10 min - some slots may have been written; run the push again to repair it "
            + "(a push replaces what it holds)\n", error);
    }

    [Fact]
    public void OverCap_TheSharedLimit_RefusesAboveIt_TakesUpToIt()
    {
        var small = new AtlasPushRequest { HarnessOrg = "Personal", Strings = { "x" } };
        var big = new AtlasPushRequest
        { HarnessOrg = "Personal", Strings = { new string('x', AtlasPushLimits.MaxRequestBytes) } };

        Assert.Null(AtlasPushVerb.OverCap(small));
        Assert.Contains($"over the {AtlasPushLimits.MaxRequestBytes} byte cap of one push", AtlasPushVerb.OverCap(big),
            StringComparison.Ordinal);
        Assert.Equal(4 * 1024 * 1024 - 64 * 1024, AtlasPushLimits.MaxRequestBytes);
    }

    [Fact]
    public async Task Push_AConfiguredRepositoryNotThereNow_IsSentAsKept_AndSaid()
    {
        var away = Path.Combine(_tmp, "away-repo");
        var hub = new FakeHub
        {
            Replies =
            {
                ["AtlasPush"] = r => ((AtlasPushRequest)r).Write
                    ? new AtlasPushReply { HarnessOrgId = 7 }
                    : new AtlasPushReply
                    {
                        HarnessOrgId = 7, Format = AtlasPushLimits.Format, AtlasEdges = 42,
                        Repos = { new AtlasPushRepo { Path = away, OrgId = 9, Org = "Acme" } }
                    }
            }
        };

        var dry = await hub.RunAsync("atlas", "push", "--config", Config, "--home", Home);
        var (exit, output, _) = await hub.RunAsync("atlas", "push", "--config", Config, "--home", Home, "--write",
            "--allow-large-drop");

        var key = PathKeys.Canonical(away)!;
        Assert.Contains("the hub holds 42 Atlas edges now\n", dry.Out, StringComparison.Ordinal);
        Assert.Matches(@"would replace \d+ slots; the hub holds 42 Atlas edges now", dry.Out);
        Assert.Contains($"kept (not there now): {key}\n", dry.Out, StringComparison.Ordinal);
        Assert.True(exit is 0 or 1, output);
        var sent = (AtlasPushRequest)hub.Calls[^1].Request;
        Assert.True(sent.AllowLargeDrop);
        var kept = Assert.Single(sent.Kept);
        Assert.Equal((key, 9L), (sent.Strings[kept.Path], kept.OrgId));
        Assert.DoesNotContain(sent.Trees, t => string.Equals(sent.Strings[t.Path], key, StringComparison.Ordinal));
        Assert.False(((AtlasPushRequest)hub.Calls[1].Request)
            .AllowLargeDrop);
    }

    [Theory]
    [InlineData(true,
        "error: hub unavailable - the push was not sent, nothing was written; start the hub and run the push again\n")]
    [InlineData(false,
        "error: hub unavailable during the push - some slots may have been written; start the hub and run the push again to repair it\n")]
    public async Task Push_HubUnavailableForTheWrite_SaysWhetherAnythingCanHaveBeenWritten(bool neverConnected,
        string expected)
    {
        Exception debug = neverConnected
            ? new HttpRequestException(HttpRequestError.ConnectionError, "the pipe is not there")
            : new IOException("the pipe broke");
        var hub = new FakeHub
        {
            Replies =
            {
                ["AtlasPush"] = r => ((AtlasPushRequest)r).Write
                    ? throw new RpcException(new Status(StatusCode.Unavailable, "unavailable", debug))
                    : new AtlasPushReply { HarnessOrgId = 7, Format = AtlasPushLimits.Format }
            }
        };

        var (exit, _, error) = await hub.RunAsync("atlas", "push", "--config", Config, "--home", Home, "--write");

        Assert.Equal((2, expected), (exit, error));
    }

    [Fact]
    public async Task Push_AHubOfAnotherFormat_IsRefused_NothingSent()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["AtlasPush"] = _ => new AtlasPushReply
                    { HarnessOrgId = 7, Slots = 3, Format = AtlasPushLimits.Format - 1 }
            }
        };

        var (exit, output, error) = await hub.RunAsync("atlas", "push", "--config", Config, "--home", Home, "--write");

        Assert.Equal((2, ""), (exit, output));
        Assert.StartsWith(
            $"error: the hub takes Atlas push format {AtlasPushLimits.Format - 1}, this aghub sends {AtlasPushLimits.Format}",
            error, StringComparison.Ordinal);
        Assert.Contains("nothing was sent", error, StringComparison.Ordinal);
        Assert.False(Assert.IsType<AtlasPushRequest>(Assert.Single(hub.Calls).Request).Write);
    }

    [Fact]
    public async Task Push_MissingConfiguration_Exit2_NoCall()
    {
        var hub = Hub();

        var (exit, _, error) =
            await hub.RunAsync("atlas", "push", "--config", Path.Combine(_tmp, "none.json"), "--home", Home);

        Assert.Equal(2, exit);
        Assert.Contains("the landscape configuration is missing", error, StringComparison.Ordinal);
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public void HubTooOld_AttributesForAHubThatWouldDropThem_NotSent_NoAttributesOrACurrentHub_Sent()
    {
        var a = new NodeRef("hook", "Stop:x");
        var b = new NodeRef("script", "/t/x.js");

        AtlasSnapshot Snapshot(string? edgeAttrs, params NodeAttrDraft[] attrs)
        {
            return new AtlasSnapshot([], [
                new AtlasSlot(1, "parser:settings-hooks", "/t/s.json",
                    [new EdgeDraft(a, "runs", b, 1, null, edgeAttrs)], [], Attrs: attrs)
            ], 1, [], [], []);
        }

        var older = new AtlasPushReply { HarnessOrgId = 7 };
        var current = new AtlasPushReply { HarnessOrgId = 7, Format = AtlasPushLimits.Format };

        Assert.Contains("update the hub", AtlasPushVerb.HubTooOld(Snapshot(null, new NodeAttrDraft(a, "{}")), older),
            StringComparison.Ordinal);
        Assert.Contains("nothing was sent", AtlasPushVerb.HubTooOld(Snapshot("{\"quiet\":true}"), older),
            StringComparison.Ordinal);
        Assert.Null(AtlasPushVerb.HubTooOld(Snapshot(null), older));
        Assert.Null(AtlasPushVerb.HubTooOld(Snapshot("{\"quiet\":true}", new NodeAttrDraft(a, "{}")), current));
        Assert.Equal(AtlasPushLimits.Format,
            AtlasPushVerb.Encode(Snapshot(null), new Envelope(), "Personal", true).Format);
    }

    [Fact]
    public void GenerationLine_TheIdAndTheOwnersTime_DDMMYYYY()
    {
        var kyiv = TimeZoneInfo.CreateCustomTimeZone("test+3", TimeSpan.FromHours(3), "test+3", "test+3");
        var reply = new AtlasPushReply
        {
            GenerationId = 12,
            GeneratedUnixMs = new DateTimeOffset(2026, 10, 10, 15, 5, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()
        };

        Assert.Equal("generation 12 at 10.10.2026 18:05", AtlasPushVerb.GenerationLine(reply, kyiv));
        Assert.Equal("generation: none recorded (a hub from before generations)",
            AtlasPushVerb.GenerationLine(new AtlasPushReply(), kyiv));
    }

    [Fact]
    public void Encode_ConfidenceAndLineAndUnresolved_OnlyWhenSet()
    {
        var a = new NodeRef("hook", "Stop:x");
        var b = new NodeRef("script", "/t/x.js");
        var snapshot = new AtlasSnapshot([], [
            new AtlasSlot(1, "parser:settings-hooks", "/t/s.json",
                [new EdgeDraft(a, "runs", b), new EdgeDraft(a, "runs", b, 0.5, 3)],
                [new NodeDraft(b, "x.js", true), new NodeDraft(a, "x")])
        ], 1, [], [], []);

        var wire = AtlasPushVerb.Encode(snapshot, new Envelope(), "Personal", true);

        var edges = wire.Slots[0].Edges;
        Assert.Equal((false, 0), (edges[0].HasConfidence, edges[0].Line));
        Assert.Equal((0.5, 3), (edges[1].Confidence, edges[1].Line));
        Assert.Equal((true, true), (wire.Slots[0].Nodes[0].HasUnresolved, wire.Slots[0].Nodes[0].Unresolved));
        Assert.False(wire.Slots[0].Nodes[1].HasUnresolved);
        Assert.Equal(["parser:settings-hooks", "/t/s.json", "hook", "Stop:x", "runs", "script", "/t/x.js", "x.js", "x"],
            wire.Strings);
    }

    private string ProjectConfig(bool probe)
    {
        Write("repo/deploy/install.ps1",
            "$service = 'Cafe'\nNew-Service -Name $service -BinaryPathName 'C:\\Cafe\\cafe.exe' -DisplayName 'Cafe' -StartupType Automatic | Out-Null\n");
        Write("project/planned/roles.json", """{ "files": { "install": "deploy/install.ps1" } }""");
        Write("project/landscape.config.local.json",
            """{ "sources": { "hooks": { "settings": "~/profile/settings.json" }, "tools": { "root": "~/tools" }, "rules": { "registry": false } }, "project": { "root": "../repo" """
            + (probe ? "" : """, "probe": false """) + "} }");
        return Path.Combine(_tmp, "project", "landscape.config.local.json");
    }

    private static bool Is(AtlasPushRequest sent, AtlasPushSlot slot, string origin)
    {
        return string.Equals(sent.Strings[slot.Origin], origin, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Push_Probe_AddsOneAttributeOnlySlot_OfTheMachine_OnTheNodeTheScriptDeclares()
    {
        var hub = Hub();

        await hub.RunAsync("atlas", "push", "--config", ProjectConfig(true), "--home", Home, "--write");

        var sent = (AtlasPushRequest)hub.Calls[^1].Request;
        Assert.True(sent.Write);
        var probe = Assert.Single(sent.Slots, s => Is(sent, s, "parser:deploy-probe"));
        Assert.Equal(("probe:TESTPC", 0, 0, 7L),
            (sent.Strings[probe.SourcePath], probe.Edges.Count, probe.Nodes.Count, probe.OrgId));
        Assert.Contains(probe.Attrs, a => string.Equals(sent.Strings[a.Kind], "service", StringComparison.Ordinal) && string.Equals(sent.Strings[a.Key], "Cafe", StringComparison.Ordinal)
                                                                            && sent.Strings[a.Json]
                                                                                .Contains("\"state\":\"not observed\"",
                                                                                    StringComparison.Ordinal));
        Assert.Contains(sent.Slots,
            s => Is(sent, s, "parser:deploy-script") &&
                 s.Attrs.Any(a => string.Equals(sent.Strings[a.Kind], "service", StringComparison.Ordinal) && string.Equals(sent.Strings[a.Key], "Cafe", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Push_ProbeOff_NoProbeSlot()
    {
        var hub = Hub();

        await hub.RunAsync("atlas", "push", "--config", ProjectConfig(false), "--home", Home, "--write");

        var sent = (AtlasPushRequest)hub.Calls[^1].Request;
        Assert.True(sent.Write);
        Assert.DoesNotContain(sent.Slots, s => Is(sent, s, "parser:deploy-probe"));
        Assert.Contains(sent.Slots,
            s => Is(sent, s, "parser:deploy-script") && s.Attrs.Count > 0);
    }

    [Fact]
    public async Task Push_SendsNoCommitSlot()
    {
        var file = new NodeRef("file", "/t/x.cs");
        var snapshot = new AtlasSnapshot([], [
            new AtlasSlot(1, "parser:overlay-commits", "git:/t", [], [],
                Attrs: [new NodeAttrDraft(file, """{"commitDays":["2026-10-10"]}""")]),
            new AtlasSlot(1, "parser:settings-hooks", "/t/s.json", [], [])
        ], 1, [], [], []);

        var wire = AtlasPushVerb.Encode(snapshot, new Envelope(), "Personal", true);

        Assert.Equal("parser:settings-hooks", wire.Strings[Assert.Single(wire.Slots).Origin]);
        Assert.DoesNotContain(wire.Strings,
            s => s.Contains("overlay-commits", StringComparison.Ordinal) ||
                 s.Contains("commitDays", StringComparison.Ordinal));
        Assert.Contains("parser:overlay-commits", AtlasIngest.HubOrigins, StringComparer.Ordinal);
        var hub = Hub();
        await hub.RunAsync("atlas", "push", "--config", ProjectConfig(true), "--home", Home, "--write");
        var sent = (AtlasPushRequest)hub.Calls[^1].Request;
        Assert.NotEmpty(sent.Slots);
        Assert.DoesNotContain(sent.Strings, s => s.Contains("overlay-commits", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DryRun_PrintsSizeAndShareOfCap()
    {
        var hub = Hub();

        var (_, output, _) = await hub.RunAsync("atlas", "push", "--config", Config, "--home", Home);

        var m = Regex.Match(output, @"bytes (?<size>\d+) of (?<cap>\d+) \((?<share>\d+\.\d) % of the cap\)\n", RegexOptions.None, TimeSpan.FromSeconds(5));
        Assert.True(m.Success, output);
        var size = int.Parse(m.Groups["size"].Value, CultureInfo.InvariantCulture);
        Assert.True(size > 0);
        Assert.Equal(AtlasPushLimits.MaxRequestBytes.ToString(CultureInfo.InvariantCulture), m.Groups["cap"].Value);
        Assert.Equal(AtlasPushVerb.ShareOfCap(size), m.Groups["share"].Value);
        // rounded up: a byte over a half never reads 50.0
        var half = AtlasPushLimits.MaxRequestBytes / 2;
        Assert.Equal(("0.0", "50.0", "50.1", "100.0"),
            (AtlasPushVerb.ShareOfCap(0), AtlasPushVerb.ShareOfCap(half), AtlasPushVerb.ShareOfCap(half + 1),
                AtlasPushVerb.ShareOfCap(AtlasPushLimits.MaxRequestBytes)));
    }

    [Fact]
    public async Task DryRun_JsonCounts_PerView()
    {
        var hub = Hub();

        var (_, output, _) = await hub.RunAsync("atlas", "push", "--config", ProjectConfig(true), "--home", Home,
            "--json-counts");

        using var doc = JsonDocument.Parse(output);
        var views = doc.RootElement.GetProperty("views");
        Assert.Equal(["data-model", "decisions", "deployment", "dynamic", "hooks", "landscape", "matrix", "project"],
            views.EnumerateObject().Select(p => p.Name), StringComparer.Ordinal);
        Assert.Equal(1, views.GetProperty("deployment").GetProperty("nodes").GetProperty("service").GetInt32());
        Assert.True(views.GetProperty("deployment").GetProperty("byState").GetProperty("not observed").GetInt32() >= 1);
        Assert.Equal(1, views.GetProperty("hooks").GetProperty("perEvent").GetProperty("Stop").GetArrayLength());
        Assert.False(Assert.IsType<AtlasPushRequest>(Assert.Single(hub.Calls).Request)
            .Write);

        var refused = await hub.RunAsync("atlas", "push", "--config", ProjectConfig(true), "--home", Home,
            "--json-counts", "--write");
        Assert.Equal(2, refused.Exit);
        Assert.Contains("--json-counts is a dry run", refused.Error, StringComparison.Ordinal);
        Assert.Single(hub.Calls);
    }
}