using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.TestSupport;
using Google.Protobuf;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public sealed class FactVerbTests : IDisposable
{
    /// <summary>2026-10-07T10:00Z.</summary>
    internal const long At = 1_791_367_200_000;

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-fact-").FullName;

    private string QueueDir => Path.Combine(_root, "queue");

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    internal static FactInfo Info(string id = "F-7", long revision = 1,
        string text = "Run builds with nice on the shared machine.")
    {
        return new FactInfo
        {
            Id = long.Parse(id[2..], CultureInfo.InvariantCulture), DisplayId = id,
            Type = "feedback", Text = text, Org = "Personal",
            ProjectKey = "DM", Revision = revision, ValidFrom = At, SourceKind = "agent", SourceRef = "s1"
        };
    }

    private static FakeHub Hub()
    {
        return new FakeHub
        {
            Replies =
            {
                ["FactAdd"] = _ => new FactReply { Fact = Info() },
                ["FactUpdate"] = _ => new FactReply { Fact = Info(revision: 2) },
                ["FactShow"] = _ => new FactReply { Fact = Info() }
            }
        };
    }

    [Fact]
    public async Task FactAdd_Toon_And_Json()
    {
        var hub = Hub();
        var toon = await hub.RunAsync("fact", "add", "--type", "feedback", "--text",
            "Run builds with nice on the shared machine.", "--why", "others build too",
            "--card", "build-etiquette", "--check", "file-exists", "--check-args", "{\"path\":\"/w/x\"}");
        var json = await hub.RunAsync("fact", "add", "--type", "feedback", "--text",
            "Run builds with nice on the shared machine.", "--json");

        Assert.Equal((0, "created: F-7\n", ""), toon);
        Assert.Equal(0, json.Exit);
        var parsed = JsonParser.Default.Parse<FactReply>(json.Out);
        Assert.Equal(Info(), parsed.Fact);
        var sent = (FactAddRequest)hub.Calls[0].Request;
        Assert.Equal(
            ("feedback", "Run builds with nice on the shared machine.", "others build too", "build-etiquette",
                "file-exists", "{\"path\":\"/w/x\"}", "", ""),
            (sent.Type, sent.Text, sent.Why, sent.Card, sent.CheckId, sent.CheckArgs, sent.ProjectKey, sent.Kind));
        Assert.Equal(7, Guid.Parse(sent.Envelope.IdempotencyKey).Version);
        Assert.NotEqual(sent.Envelope.IdempotencyKey, ((FactAddRequest)hub.Calls[1].Request).Envelope.IdempotencyKey, StringComparer.Ordinal);
        Assert.Equal(FakeHub.Repo, sent.Envelope.Cwd);
    }

    [Fact]
    public async Task FactAdd_Force_Carried_NotRunNotePrinted()
    {
        var hub = Hub();
        hub.Replies["FactAdd"] = _ => new FactReply { Fact = Info(), NearCheckNotRun = "the worker is down" };

        var forced = await hub.RunAsync("fact", "add", "--type", "user", "--text", "Prefers short answers.", "--force");
        await hub.RunAsync("fact", "add", "--type", "user", "--text", "Prefers short answers.");

        Assert.Equal((0, "created: F-7\nthe near-duplicate check did not run: the worker is down\n", ""), forced);
        Assert.Equal((true, false),
            (((FactAddRequest)hub.Calls[0].Request).Force, ((FactAddRequest)hub.Calls[1].Request).Force));
    }

    [Theory]
    [InlineData("fact add --text t")]
    [InlineData("fact add --type opinion --text t")]
    [InlineData("fact add --type user")]
    [InlineData("fact add --type user --text \" \"")]
    public async Task FactAdd_BadArguments_Exit2_SendNothing(string commandLine)
    {
        var hub = Hub();
        var (exit, _, error) = await hub.RunAsync(Split(commandLine));
        Assert.Equal(2, exit);
        Assert.StartsWith("error: ", error);
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task FactTrigger_AddUpdateShow()
    {
        var hub = Hub();
        hub.Replies["FactShow"] = _ => new FactReply
        { Fact = new FactInfo(Info()) { TriggerTool = "Bash|PowerShell", TriggerMatch = @"\bgrep\b" } };

        await hub.RunAsync("fact", "add", "--type", "feedback", "--text", "Search through the graph.", "--trigger-tool",
            "Bash|PowerShell", "--trigger-match", @"\bgrep\b");
        await hub.RunAsync("fact", "update", "F-7", "--rev", "1", "--trigger-match", @"\brg\b");
        await hub.RunAsync("fact", "update", "F-7", "--rev", "2", "--trigger-tool", "");
        var shown = await hub.RunAsync("fact", "show", "F-7");

        var added = (FactAddRequest)hub.Calls[0].Request;
        Assert.Equal(("Bash|PowerShell", @"\bgrep\b"), (added.TriggerTool, added.TriggerMatch));
        var matchOnly = (FactUpdateRequest)hub.Calls[1].Request;
        Assert.Equal((false, true, @"\brg\b"),
            (matchOnly.HasTriggerTool, matchOnly.HasTriggerMatch, matchOnly.TriggerMatch));
        var cleared = (FactUpdateRequest)hub.Calls[2].Request;
        Assert.Equal((true, "", false), (cleared.HasTriggerTool, cleared.TriggerTool, cleared.HasTriggerMatch));
        Assert.Contains("trigger: \"Bash|PowerShell \\\\bgrep\\\\b\"", shown.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FactTriggerSubagents_AddUpdateShow()
    {
        var hub = Hub();
        hub.Replies["FactShow"] = _ => new FactReply
        { Fact = new FactInfo(Info()) { TriggerTool = "Edit", TriggerMatch = "x", TriggerSubagents = true } };

        await hub.RunAsync("fact", "add", "--type", "feedback", "--text", "Own tools are extensible.", "--trigger-tool",
            "Edit", "--trigger-match", "x", "--trigger-subagents");
        await hub.RunAsync("fact", "update", "F-7", "--rev", "1", "--trigger-subagents", "false");
        await hub.RunAsync("fact", "update", "F-7", "--rev", "2", "--trigger-match", "y");
        var shown = await hub.RunAsync("fact", "show", "F-7");

        Assert.True(((FactAddRequest)hub.Calls[0].Request).TriggerSubagents);
        var off = (FactUpdateRequest)hub.Calls[1].Request;
        Assert.Equal((true, false), (off.HasTriggerSubagents, off.TriggerSubagents));
        Assert.False(((FactUpdateRequest)hub.Calls[2].Request).HasTriggerSubagents);
        Assert.Contains("trigger_subagents: true", shown.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FactUpdate_StaleRevision_Exit1()
    {
        var hub = Hub();
        hub.Replies["FactUpdate"] = _ =>
            throw new RpcException(new Status(StatusCode.Aborted, "fact 3 was changed by another write"));

        var result = await hub.RunAsync("fact", "update", "f-3", "--rev", "2", "--text", "New wording.");

        Assert.Equal((1, "", "error: F-3 changed since rev 2 - re-read with aghub fact show F-3\n"), result);
        var sent = hub.One<FactUpdateRequest>("FactUpdate");
        Assert.Equal(("f-3", 2L, "New wording.", false, false),
            (sent.Fact, sent.ExpectedRevision, sent.Text, sent.HasWhy, sent.HasKind));
    }

    [Fact]
    public async Task FactUpdate_NewWording_SaysWhichFactSupersedes_EmptyClears()
    {
        var hub = Hub();
        hub.Replies["FactUpdate"] = _ => new FactReply { Fact = new FactInfo(Info("F-8")) { SupersedesId = 7 } };

        var superseded = await hub.RunAsync("fact", "update", "F-7", "--rev", "1", "--why", "");
        hub.Answer("FactUpdate", _ => new FactReply { Fact = Info("F-7", 2) });
        var inPlace = await hub.RunAsync("fact", "update", "F-7", "--rev", "1", "--kind", "build-rule");

        Assert.Equal((0, "updated: F-7 is superseded by F-8 rev 1\n", ""), superseded);
        Assert.Equal((0, "updated: F-7 rev 2\n", ""), inPlace);
        var cleared = (FactUpdateRequest)hub.Calls[0].Request;
        Assert.Equal((true, "", false), (cleared.HasWhy, cleared.Why, cleared.HasText));
    }

    [Fact]
    public async Task FactExpires_AddSetsIt_UpdateClearsWithEmpty_BadValueExit2()
    {
        var hub = Hub();
        hub.Replies["FactAdd"] = _ => new FactReply { Fact = Info("F-9") };
        hub.Replies["FactUpdate"] = _ => new FactReply { Fact = Info("F-9", 2) };

        Assert.Equal(0,
            (await hub.RunAsync("fact", "add", "--type", "project", "--text", "Trial ends.", "--expires", "2026-12-31"))
            .Exit);
        Assert.Equal(0, (await hub.RunAsync("fact", "update", "F-9", "--rev", "1", "--expires", "")).Exit);
        Assert.Equal(0,
            (await hub.RunAsync("fact", "update", "F-9", "--rev", "2", "--expires", "2027-01-02T10:30Z")).Exit);
        Assert.Equal(2, (await hub.RunAsync("fact", "update", "F-9", "--rev", "3", "--expires", "next week")).Exit);

        Assert.Equal(3, hub.Calls.Count);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(),
            ((FactAddRequest)hub.Calls[0].Request).ExpiresAt);
        var cleared = (FactUpdateRequest)hub.Calls[1].Request;
        Assert.Equal((true, 0L), (cleared.HasExpiresAt, cleared.ExpiresAt));
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 10, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(),
            ((FactUpdateRequest)hub.Calls[2].Request).ExpiresAt);
        hub.Replies["FactShow"] = _ => new FactReply
        {
            Fact = new FactInfo(Info("F-9"))
            { ExpiresAt = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() }
        };
        Assert.Contains("  expires: \"2026-12-31T00:00Z\"\n", (await hub.RunAsync("fact", "show", "F-9")).Out,
            StringComparison.Ordinal);
        hub.Replies["FactShow"] = _ => new FactReply { Fact = Info("F-9") };
        Assert.DoesNotContain("expires", (await hub.RunAsync("fact", "show", "F-9")).Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FactAged_ListSendsTheFlag_ShowPrintsAgedSince()
    {
        var hub = Hub();
        hub.Replies["FactShow"] = _ => new FactReply
        {
            Fact = new FactInfo(Info("F-9"))
            { AgedSince = new DateTimeOffset(2026, 11, 21, 8, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() }
        };
        hub.Replies["FactList"] = _ => new FactListReply { Facts = { Info("F-9") }, Remaining = 3 };

        Assert.Contains("  aged_since: \"2026-11-21T08:00Z\"\n", (await hub.RunAsync("fact", "show", "F-9")).Out,
            StringComparison.Ordinal);
        var list = await hub.RunAsync("fact", "list", "--aged", "--limit", "1");
        Assert.True(((FactListRequest)hub.Calls[1].Request).Aged);
        Assert.Contains("aghub fact list --aged --limit 1 --after F-9", list.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FactShow_WhyAndHow_Golden()
    {
        var hub = Hub();
        hub.Replies["FactShow"] = _ => new FactReply
        { Fact = new FactInfo(Info()) { Why = "others build too", HowToApply = "prefix the build with nice" } };

        var shown = await hub.RunAsync("fact", "show", "F-7");

        Assert.Equal((0, """
                         fact:
                           id: F-7
                           type: feedback
                           text: Run builds with nice on the shared machine.
                           why: others build too
                           how: prefix the build with nice
                           org: Personal
                           project: DM
                           rev: 1
                           valid_from: "2026-10-07T10:00Z"
                           source: "agent:s1"
                         cards[0]{card}:

                         """.ReplaceLineEndings("\n"), ""), shown);
    }

    [Fact]
    public async Task FactShow_SourceChanged_PrintsWhy()
    {
        var hub = Hub();
        hub.Replies["FactShow"] = _ => new FactReply
        { Fact = new FactInfo(Info("F-9")) { SourceChanged = "F-4 changed" } };
        Assert.Contains("  source_changed: F-4 changed\n", (await hub.RunAsync("fact", "show", "F-9")).Out,
            StringComparison.Ordinal);
        hub.Replies["FactShow"] = _ => new FactReply { Fact = Info("F-9") };
        Assert.DoesNotContain("source_changed", (await hub.RunAsync("fact", "show", "F-9")).Out,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FactUpdate_NoField_Exit2()
    {
        var hub = Hub();
        Assert.Equal(2, (await hub.RunAsync("fact", "update", "F-7", "--rev", "1")).Exit);
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task FactRetire_SendsTheReason()
    {
        var hub = Hub();
        var result = await hub.RunAsync("fact", "retire", "F-7", "--reason", "the machine is no longer shared");
        Assert.Equal((0, "retired: F-7\n", ""), result);
        var sent = hub.One<FactRetireRequest>("FactRetire");
        Assert.Equal(("F-7", "the machine is no longer shared"), (sent.Fact, sent.Reason));
        Assert.Equal(7, Guid.Parse(sent.Envelope.IdempotencyKey).Version);
    }

    [Fact]
    public async Task FactShow_AsOf()
    {
        var hub = Hub();
        hub.Replies["FactShow"] = _ => new FactReply
        {
            Fact = new FactInfo(Info())
            {
                Why = "others build too", Cards = { "/mem/a.md", "/mem/b.md" }, IsStale = true,
                StaleReason = "file:/w/x changed", ValidTo = At + 60_000,
                RetireReason = "superseded"
            }
        };

        var day = await hub.RunAsync("fact", "show", "F-7", "--as-of", "2026-10-01");
        await hub.RunAsync("fact", "show", "F-7", "--as-of", "2026-10-07T10:00Z");
        var bad = await hub.RunAsync("fact", "show", "F-7", "--as-of", "yesterday");

        Assert.Equal(DateTimeOffset.Parse("2026-10-01T00:00Z", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds(),
            ((FactShowRequest)hub.Calls[0].Request).AsOf);
        Assert.Equal(At, ((FactShowRequest)hub.Calls[1].Request).AsOf);
        Assert.Equal(2, hub.Calls.Count);
        Assert.Equal((2, "", "error: --as-of yesterday is not an instant like 2026-10-07 or 2026-10-07T14:30Z\n"), bad);
        Assert.Equal(
            "fact:\n  id: F-7\n  type: feedback\n  text: Run builds with nice on the shared machine.\n  why: others build too\n  org: Personal\n"
            + "  project: DM\n  rev: 1\n  valid_from: \"2026-10-07T10:00Z\"\n  valid_to: \"2026-10-07T10:01Z\"\n  retired: superseded\n  source: \"agent:s1\"\n"
            + "  stale: \"file:/w/x changed\"\ncards[2]{card}:\n  /mem/a.md\n  /mem/b.md\n", day.Out);
    }

    [Fact]
    public async Task FactShow_NoAsOf_SendsZero_ReadHasNoKey()
    {
        var hub = Hub();
        await hub.RunAsync("fact", "show", "F-7");
        var sent = hub.One<FactShowRequest>("FactShow");
        Assert.Equal((0L, ""), (sent.AsOf, sent.Envelope.IdempotencyKey));
    }

    [Fact]
    public async Task FactList_Truncated_NamesTheNextPage_CutsLongTexts()
    {
        var hub = Hub();
        hub.Replies["FactList"] = _ => new FactListReply
        { Facts = { Info("F-3"), Info("F-9", text: new string('x', 100) + "\nsecond line") }, Remaining = 4 };

        var (exit, output, _) = await hub.RunAsync("fact", "list", "--type", "feedback", "--stale", "--limit", "2");

        Assert.Equal(0, exit);
        Assert.Equal(
            "facts[2]{id,org,type,stale,text}:\n  F-3,Personal,feedback,false,Run builds with nice on the shared machine.\n"
            + $"  F-9,Personal,feedback,false,{new string('x', 79)}…\n"
            + "more: 4 not shown - aghub fact list --type feedback --stale --limit 2 --after F-9\n"
            + "note: values over 80 characters are cut with … - aghub fact show <id> prints them whole\n", output);
        var sent = hub.One<FactListRequest>("FactList");
        Assert.Equal(("feedback", true, false, 2, 0L, "", ""),
            (sent.Type, sent.StaleOnly, sent.IncludeRetired, sent.Limit, sent.AfterId, sent.Org, sent.ProjectKey));
    }

    [Fact]
    public async Task FactListShow_Org_IsSent_NeverBesideAProject()
    {
        var hub = Hub();
        hub.Replies["FactList"] = _ => new FactListReply { Facts = { Info("F-3") }, Remaining = 1 };

        var (exit, output, _) = await hub.RunAsync("fact", "list", "--org", "Acme");

        Assert.Equal(0, exit);
        Assert.Equal("Acme", hub.One<FactListRequest>("FactList").Org);
        Assert.Contains("aghub fact list --org Acme --after F-3\n", output, StringComparison.Ordinal);
        Assert.Equal(2, (await hub.RunAsync("fact", "list", "--org", "Acme", "--project", "DM")).Exit);
        var show = Hub();
        await show.RunAsync("fact", "show", "F-7", "--org", "Acme");
        Assert.Equal("Acme", show.One<FactShowRequest>("FactShow").Org);
    }

    [Fact]
    public async Task FactList_After_TakesAFactId()
    {
        var hub = Hub();
        await hub.RunAsync("fact", "list", "--after", "F-12");
        Assert.Equal(12, hub.One<FactListRequest>("FactList").AfterId);
        Assert.Equal(2, (await hub.RunAsync("fact", "list", "--after", "12")).Exit);
    }

    [Fact]
    public async Task FactList_Kind_IsSent_AndWithoutItNoneIs()
    {
        var (standing, any) = (Hub(), Hub());

        await standing.RunAsync("fact", "list", "--kind", "standing");
        await any.RunAsync("fact", "list");

        Assert.Equal("standing", standing.One<FactListRequest>("FactList").Kind);
        Assert.Equal("", any.One<FactListRequest>("FactList").Kind);
    }

    [Fact]
    public async Task FactAdd_HubDown_Queued_ReplayedOnce()
    {
        var hub = Offline();
        var queued = await hub.RunAsync("fact", "add", "--type", "project", "--text",
            "The hub listens on a named pipe.");
        var queuedJson = await hub.RunAsync("fact", "retire", "F-7", "--json");

        Assert.Equal((0, "queued: FactAdd (hub unavailable)\n", ""), queued);
        Assert.Equal("{\"queued\":\"FactRetire\",\"placeholder\":null}\n", queuedJson.Out);
        var lines = QueuedLines();
        Assert.Equal(["FactAdd", "FactRetire"], lines.Select(l => l.GetProperty("rpc").GetString()), StringComparer.Ordinal);
        var sent = (FactAddRequest)hub.Calls[0].Request;
        Assert.Equal(sent.Envelope.IdempotencyKey, lines[0].GetProperty("key").GetString());
        var decoded = QueuedWrite.Decode(lines[0].GetRawText());
        Assert.Equal(("FactAdd", sent.Envelope.IdempotencyKey, "The hub listens on a named pipe."),
            (decoded.Rpc, decoded.Key, ((FactAddRequest)decoded.Payload).Text));

        hub.Replies["FactAdd"] = _ => new FactReply { Fact = Info() };
        hub.Calls.Clear();
        var online = await hub.RunAsync("fact", "add", "--type", "project", "--text", "Another fact.");
        Assert.Equal(0, online.Exit);
        Assert.Equal(["FactAdd", "ReplayQueue"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
    }

    [Fact]
    public async Task FactRead_HubDown_NotQueued_Exit2()
    {
        var hub = Offline();
        var show = await hub.RunAsync("fact", "show", "F-7");
        Assert.Equal((2, "", "error: hub unavailable - start the hub and retry\n"), show);
        Assert.False(Directory.Exists(QueueDir) && Directory.GetFiles(QueueDir).Length > 0);
    }

    [Fact]
    public void HubAndHubMemory_RpcNamesNeverCollide()
    {
        var hub = Contracts.Hub.Descriptor.Methods.Select(m => m.Name);
        var memory = HubMemory.Descriptor.Methods.Select(m => m.Name);
        Assert.Empty(hub.Intersect(memory, StringComparer.Ordinal));
    }

    private FakeHub Offline()
    {
        var hub = new FakeHub { Env = { ["AGHUB_QUEUE_DIR"] = QueueDir, ["LOCALAPPDATA"] = _root } };
        foreach (var rpc in new[] { "FactAdd", "FactUpdate", "FactRetire", "FactShow" })
            hub.Replies[rpc] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "no pipe"));
        return hub;
    }

    private List<JsonElement> QueuedLines()
    {
        return
        [
            .. Directory.GetFiles(QueueDir, "*.jsonl").Order(StringComparer.Ordinal).SelectMany(File.ReadAllLines)
                .Select(l => JsonElement.Parse(l))
        ];
    }

    [Fact]
    public async Task FactBackfillChecks_DryRunAsksForCounts_WriteApplies_RefusalExit1_NotQueued()
    {
        var hub = new FakeHub
        {
            Env = { ["AGHUB_QUEUE_DIR"] = QueueDir },
            Replies =
            {
                ["BackfillChecks"] = c =>
                {
                    var reply = new BackfillChecksReply
                    {
                        Written = ((BackfillChecksRequest)c).Write, Facts = 8000, FileExists = 300, GitRefExists = 2,
                        Assigned = ((BackfillChecksRequest)c).Write ? 302 : 0
                    };
                    reply.Skipped.Add(new BackfillSkip { Reason = "no citation", Count = 7000 });
                    reply.Skipped.Add(new BackfillSkip { Reason = "several citations", Count = 698 });
                    return reply;
                }
            }
        };

        var dry = await hub.RunAsync("fact", "backfill-checks");
        var written = await hub.RunAsync("fact", "backfill-checks", "--write");

        const string Skipped = "skipped[2]{reason,count}:\n  no citation,7000\n  several citations,698\n";
        Assert.Equal((0,
            "backfill_checks:\n  written: false\n  facts: 8000\n  file_exists: 300\n  git_ref_exists: 2\n  assigned: 0\n" +
            Skipped
            + "next: aghub fact backfill-checks --write (owner only, from an elevated terminal)\n", ""), dry);
        Assert.Equal(
            (0,
                "backfill_checks:\n  written: true\n  facts: 8000\n  file_exists: 300\n  git_ref_exists: 2\n  assigned: 302\n" +
                Skipped, ""), written);
        var sent = hub.Calls.Select(c => (c.Rpc, ((BackfillChecksRequest)c.Request).Write,
            ((BackfillChecksRequest)c.Request).Envelope.IdempotencyKey.Length > 0)).ToList();
        Assert.Equal([("BackfillChecks", false, false), ("BackfillChecks", true, true)], sent);

        hub.Replies["BackfillChecks"] = _ => throw new RpcException(new Status(StatusCode.FailedPrecondition,
            "only the owner gives the facts their default checks"));
        Assert.Equal((1, "", "error: only the owner gives the facts their default checks\n"),
            await hub.RunAsync("fact", "backfill-checks", "--write"));
        hub.Replies["BackfillChecks"] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "no pipe"));
        Assert.Equal(2, (await hub.RunAsync("fact", "backfill-checks", "--write")).Exit);
        Assert.False(Directory.Exists(QueueDir) && Directory.GetFiles(QueueDir).Length > 0);
    }

    internal static string[] Split(string commandLine)
    {
        return
        [
            .. Regex.Matches(commandLine, "\"(?<quoted>[^\"]*)\"|(?<bare>\\S+)", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Select(m => m.Groups["quoted"].Success ? m.Groups["quoted"].Value : m.Groups["bare"].Value)
        ];
    }
}