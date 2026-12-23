using AgentsHub.TestSupport;
using Google.Protobuf;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public sealed class MemoryVerbTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-memory-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private static MemoryImportReply Report(bool dryRun)
    {
        return new MemoryImportReply
        {
            DryRun = dryRun, Directories = 3, DirectoriesWithoutIndex = 1, Cards = 12, SeenThroughJunctions = 2,
            ArchivedCards = 1, Facts = 40, FactsClosed = 4,
            CoverageFailures = { "/mem/a.md:4,5" }, Dangling = { "/mem/b.md:7 [[kettle]]" },
            Merged = { "ab12 2 /mem/a.md,/mem/c.md" },
            CardsPerOrg = { ["Personal"] = 10, ["Acme"] = 2 }, Unreadable = { "/mem/locked.md: in use" },
            ParseTimeouts = { "/mem/slow.md" }
        };
    }

    [Fact]
    public async Task MemoryImport_DryRun_PrintsReport()
    {
        var hub = new FakeHub { Replies = { ["MemoryImport"] = _ => Report(true) } };

        var (exit, output, error) = await hub.RunAsync("memory", "import", "--dry-run");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(
            "import:\n  dry_run: true\n  directories: 3\n  directories_without_index: 1\n  cards: 12\n  seen_through_junctions: 2\n  archived_cards: 1\n"
            + "  facts: 40\n  facts_closed: 4\n  batches: 0\ncards_per_org[2]{org,cards}:\n  Acme,2\n  Personal,10\n"
            + "coverage_failures[1]{card_lines}:\n  \"/mem/a.md:4,5\"\nunreadable[1]{card}:\n  \"/mem/locked.md: in use\"\nround_trip_failures[0]{card}:\n"
            + "dangling[1]{link}:\n  \"/mem/b.md:7 [[kettle]]\"\nambiguous[0]{link}:\nmerged[1]{facts}:\n  \"ab12 2 /mem/a.md,/mem/c.md\"\nunindexed[0]{card}:\n"
            + "long_facts[0]{at}:\nuntyped_cards[0]{card}:\ngone_cards[0]{card}:\n"
            + "work_term_timeouts[0]{card}:\nparse_timeouts[1]{card}:\n  /mem/slow.md\narchive_conflicts[0]{card}:\norgs_held[0]{card}:\nconflicts[0]{conflict}:\nnow_indexes[0]{card}:\n",
            output);
        var sent = hub.One<MemoryImportRequest>("MemoryImport");
        Assert.Equal((true, 0, ""), (sent.DryRun, sent.Roots.Count, sent.Envelope.IdempotencyKey));
    }

    [Fact]
    public async Task MemoryImport_PartialRun_SaysUnindexedWasNotComputed()
    {
        var reply = Report(true);
        reply.UnindexedNotComputed = true;
        reply.NowIndexes.Add("/mem/kit/INDEX.md");
        var hub = new FakeHub { Replies = { ["MemoryImport"] = _ => reply } };

        var (exit, output, error) = await hub.RunAsync("memory", "import", "--dry-run");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("\nunindexed: \"not computed: partial run\"\nlong_facts[0]{at}:\n", output,
            StringComparison.Ordinal);
        Assert.DoesNotContain("unindexed[", output, StringComparison.Ordinal);
        Assert.EndsWith("now_indexes[1]{card}:\n  /mem/kit/INDEX.md\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MemoryImport_Write_HasAKey_RootsAreFullPaths()
    {
        var hub = new FakeHub { CurrentDirectory = _root, Replies = { ["MemoryImport"] = _ => Report(false) } };

        var json = await hub.RunAsync("memory", "import", "--root", "personal", "--json");

        Assert.Equal(0, json.Exit);
        Assert.Equal(Report(false), JsonParser.Default.Parse<MemoryImportReply>(json.Out));
        var sent = hub.One<MemoryImportRequest>("MemoryImport");
        Assert.Equal([Path.Combine(_root, "personal")], sent.Roots);
        Assert.False(sent.DryRun);
        Assert.Equal(7, Guid.Parse(sent.Envelope.IdempotencyKey).Version);
    }

    [Fact]
    public async Task MemoryVerify_Differences_Exit1_Clean_Exit0()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["MemoryVerify"] = _ => new MemoryImportReply
                    { RoundTripFailures = { "/mem/a.md:3 changed since the import" } }
            }
        };
        var differs = await hub.RunAsync("memory", "verify");
        hub.Replies["MemoryVerify"] = _ => new MemoryImportReply { Cards = 2 };
        var clean = await hub.RunAsync("memory", "verify");

        Assert.Equal(1, differs.Exit);
        Assert.Contains("round_trip_failures[1]{card}:\n  \"/mem/a.md:3 changed since the import\"\n", differs.Out);
        Assert.StartsWith("verify:\n  dry_run: false\n", differs.Out);
        Assert.Equal(0, clean.Exit);
    }

    [Fact]
    public async Task MemoryRoundTrip_DifferencesOrUnreadable_Exit1_Clean_Exit0_SaysTheNextStep()
    {
        var hub = new FakeHub
        {
            CurrentDirectory = _root,
            Replies =
            {
                ["RoundTrip"] = _ => new RoundTripReply
                    { Directories = 1, Files = 3, Equal = 2, Differences = { "/mem/a.md:3 line ending" } }
            }
        };
        var differs = await hub.RunAsync("memory", "roundtrip", "--dir", "mem");
        hub.Replies["RoundTrip"] = _ => new RoundTripReply
        { Directories = 1, Files = 3, Equal = 2, Unreadable = { "/mem/b.md: in use" } };
        var unreadable = await hub.RunAsync("memory", "roundtrip", "--dir", "mem");
        hub.Answer("RoundTrip", _ => new RoundTripReply { Directories = 1, Files = 3, Equal = 3 });
        var clean = await hub.RunAsync("memory", "roundtrip", "--dir", "mem");

        Assert.Equal((1, 1, 0), (differs.Exit, unreadable.Exit, clean.Exit));
        Assert.Equal(
            "roundtrip:\n  directories: 1\n  files: 3\n  equal: 2\ndifferences[1]{at}:\n  \"/mem/a.md:3 line ending\"\nunreadable[0]{file}:\n",
            differs.Out);
        Assert.Contains("unreadable[1]{file}:\n  \"/mem/b.md: in use\"\n", unreadable.Out);
        Assert.EndsWith($"next: aghub memory flip --dir {Path.Combine(_root, "mem")} --write (owner only)\n",
            clean.Out);
        Assert.Equal(Path.Combine(_root, "mem"), ((RoundTripRequest)hub.Calls[^1].Request).Directory);
    }

    [Fact]
    public async Task MemoryFlip_DirRequired_Refusal_Exit1_FlipPrintsTheState()
    {
        var hub = new FakeHub
        {
            CurrentDirectory = _root,
            Replies =
            {
                ["Flip"] = _ => throw new RpcException(new Status(StatusCode.FailedPrecondition,
                    "memory directory /mem is not ready to flip: 1 of 3 files differ"))
            }
        };
        var noDir = await hub.RunAsync("memory", "flip");
        var refused = await hub.RunAsync("memory", "flip", "--dir", "mem", "--write");
        hub.Replies["Flip"] = _ => new FlipReply { State = "flipped", Directory = "/mem", Cards = 2 };
        var flipped = await hub.RunAsync("memory", "flip", "--dir", "mem", "--write");
        hub.Replies["Unflip"] = _ => new FlipReply { State = "shadow", Directory = "/mem", Cards = 2 };
        var unflipped = await hub.RunAsync("memory", "unflip", "--dir", "mem", "--write");

        Assert.NotEqual(0, noDir.Exit);
        Assert.Equal(1, refused.Exit);
        Assert.Contains("not ready to flip", refused.Error, StringComparison.Ordinal);
        Assert.Equal((0, "flip:\n  directory: /mem\n  state: flipped\n  cards: 2\n"), (flipped.Exit, flipped.Out));
        Assert.Equal((0, "unflip:\n  directory: /mem\n  state: shadow\n  cards: 2\n"), (unflipped.Exit, unflipped.Out));
    }

    [Fact]
    public async Task MemoryFlip_FilesNotWritten_Printed()
    {
        var hub = new FakeHub
        {
            CurrentDirectory = _root,
            Replies =
            {
                ["Flip"] = _ => new FlipReply
                    { State = "flipped", Directory = "/mem", Cards = 2, NotWritten = { "/mem/a.md: edited meanwhile" } }
            }
        };

        var flipped = await hub.RunAsync("memory", "flip", "--dir", "mem", "--write");

        Assert.Equal((0, "flip:\n  directory: /mem\n  state: flipped\n  cards: 2\n"
                         + "note: flipped; 1 files not written - the hub writes them on the next change or rescan\n"
                         + "notWritten[1]{file}:\n  \"/mem/a.md: edited meanwhile\"\n"), (flipped.Exit, flipped.Out));
    }

    [Fact]
    public async Task MemoryConflicts_ListsBothWordings()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["MemoryConflicts"] = _ => new MemoryConflictsReply
                {
                    Conflicts =
                    {
                        new MemoryConflict
                        {
                            Card = "/mem/a.md", HubFact = "F-3", FileFact = "F-9", HubText = "Never let it boil dry.",
                            FileText = "Never boil it dry again.", Org = "Personal",
                            Notice = "kept at /mem/.a.md.1.aghub-kept"
                        }
                    }
                }
            }
        };
        var r = await hub.RunAsync("memory", "conflicts", "--org", "Personal");
        Assert.Equal(0, r.Exit);
        Assert.Equal(
            "conflicts[1]{card,hub_fact,file_fact,hub_text,file_text,org,notice}:\n  /mem/a.md,F-3,F-9,Never let it boil dry.,Never boil it dry again.,Personal,kept at /mem/.a.md.1.aghub-kept\n",
            r.Out);
        Assert.Equal("Personal", hub.One<MemoryConflictsRequest>("MemoryConflicts").Org);
    }

    [Fact]
    public async Task MemoryReport_NoVectors_SaysSo_PairsListed()
    {
        var hub = new FakeHub
        {
            Replies = { ["MemoryReport"] = _ => new MemoryReportReply { Import = Report(true), VectorsUsed = false } }
        };
        var none = await hub.RunAsync("memory", "report");
        hub.Replies["MemoryReport"] = _ => new MemoryReportReply
        {
            Import = Report(true), VectorsUsed = true,
            Similar = { new SimilarFact { FactA = "F-1", FactB = "F-9", Score = 0.9512f } }
        };
        var pairs = await hub.RunAsync("memory", "report");

        Assert.EndsWith(
            "similar[0]{a,b,score}:\nnote: no fact vectors exist yet, so no similar pairs were computed - the list is empty, not \"none similar\"\n",
            none.Out);
        Assert.EndsWith(
            "similar[1]{a,b,score}:\n  F-1,F-9,0.951\nnext: check a pair with aghub fact show, then aghub memory merge <F> <F> --write (owner only)\n",
            pairs.Out);
        Assert.All(hub.Calls,
            c => Assert.Equal(("MemoryReport", ""), (c.Rpc, ((MemoryReportRequest)c.Request).Envelope.IdempotencyKey)));
    }

    [Fact]
    public async Task MemoryMerge_NotOwner_Exit1()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["FactMerge"] = _ =>
                    throw new RpcException(new Status(StatusCode.FailedPrecondition,
                        "only the owner merges facts (D96)"))
            }
        };

        var result = await hub.RunAsync("memory", "merge", "F-9", "F-1", "--write");

        Assert.Equal((1, "", "error: only the owner merges facts (D96)\n"), result);
        var sent = hub.One<FactMergeRequest>("FactMerge");
        Assert.Equal(("F-9", "F-1"), (sent.Keep, sent.Drop));
    }

    [Fact]
    public async Task MemoryMerge_SaysWhichFactWasKept()
    {
        var hub = new FakeHub
        { Replies = { ["FactMerge"] = _ => new FactMergeReply { Kept = FactVerbTests.Info("F-1") } } };
        Assert.Equal((0, "merged: F-9 into F-1\n", ""), await hub.RunAsync("memory", "merge", "F-9", "F-1", "--write"));
        Assert.Equal(2, (await hub.RunAsync("memory", "merge", "F-9")).Exit);
    }

    [Fact]
    public async Task MemoryWrites_HubDown_NotQueued()
    {
        var queue = Path.Combine(_root, "queue");
        var hub = new FakeHub { Env = { ["AGHUB_QUEUE_DIR"] = queue } };
        foreach (var rpc in new[] { "FactMerge", "MemoryImport", "GraphLink" })
            hub.Replies[rpc] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "no pipe"));

        Assert.Equal(2, (await hub.RunAsync("memory", "merge", "F-1", "F-2", "--write")).Exit);
        Assert.Equal(2, (await hub.RunAsync("memory", "import")).Exit);
        Assert.Equal(2, (await hub.RunAsync("graph", "link", "fact:F-1", "relates", "task:DM-2")).Exit);
        Assert.False(Directory.Exists(queue) && Directory.GetFiles(queue).Length > 0);
    }

    [Fact]
    public async Task MemoryReport_ProjectOrOrganisation_AreSent_AndKeptInTheNextCommand()
    {
        var sixty = Enumerable.Range(1, 60)
            .Select(i => new SimilarFact { FactA = "F-1", FactB = $"F-{i + 1}", Score = 0.95f });
        var hub = new FakeHub
        {
            Replies =
            {
                ["MemoryReport"] = _ => new MemoryReportReply
                    { Import = new MemoryImportReply(), VectorsUsed = true, Similar = { sixty } }
            }
        };

        var org = await hub.RunAsync("memory", "report", "--org", "Acme");
        var project = await hub.RunAsync("memory", "report", "--project", "WK");

        Assert.Equal([("", "Acme"), ("WK", "")],
            hub.Calls.Select(c => (((MemoryReportRequest)c.Request).ProjectKey, ((MemoryReportRequest)c.Request).Org)));
        Assert.Contains("more: 10 similar not shown - aghub memory report --org Acme --json\n", org.Out);
        Assert.Contains("more: 10 similar not shown - aghub memory report --project WK --json\n", project.Out);
    }

    [Theory]
    [InlineData("fact list", "memory")]
    [InlineData("fact add --type user --text x", "memory")]
    [InlineData("memory import --dry-run", "memory")]
    [InlineData("memory verify", "memory")]
    [InlineData("memory report", "memory")]
    [InlineData("memory merge F-1 F-2 --write", "memory")]
    [InlineData("memory roundtrip", "memory")]
    [InlineData("memory flip --dir x --write", "memory")]
    [InlineData("memory unflip --dir x --write", "memory")]
    [InlineData("memory conflicts", "memory")]
    [InlineData("graph show task:DM-1", "graph")]
    [InlineData("graph link fact:F-1 relates task:DM-2", "graph")]
    public async Task AModuleTheHubDoesNotRun_Exit2_WithTheHubsMessage_NothingQueued(string commandLine, string feature)
    {
        var message =
            $"{feature} is not enabled on this hub: set the switch to true in the machine config and restart the hub";
        var queue = Path.Combine(_root, "queue");
        var hub = new FakeHub { Env = { ["AGHUB_QUEUE_DIR"] = queue } };
        foreach (var rpc in new[]
                 {
                     "FactList", "FactAdd", "MemoryImport", "MemoryVerify", "MemoryReport", "FactMerge", "RoundTrip",
                     "Flip", "Unflip", "MemoryConflicts", "GraphShow", "GraphLink"
                 })
            hub.Replies[rpc] = _ => throw new RpcException(new Status(StatusCode.Unimplemented, message));

        var result = await hub.RunAsync(FactVerbTests.Split(commandLine));

        Assert.Equal((2, "", $"error: {message}\n"), result);
        Assert.False(Directory.Exists(queue) && Directory.GetFiles(queue).Length > 0);
    }

    [Fact]
    public async Task AnOlderHubWithoutTheService_Exit2_SaysTheHubDoesNotServeTheCall()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["FactList"] = _ =>
                    throw new RpcException(new Status(StatusCode.Unimplemented, "Service is unimplemented."))
            }
        };

        var result = await hub.RunAsync("fact", "list");

        Assert.Equal(
            (2, "",
                "error: this hub does not serve the call (Service is unimplemented.): it is older than this aghub, or the feature is not enabled on it\n"),
            result);
    }

    [Theory]
    [InlineData("fact list", "more: 3 not shown - aghub fact list --after F-1\n")]
    [InlineData("memory import --dry-run", "more: 10 dangling not shown - aghub memory import --dry-run --json\n")]
    [InlineData("memory verify", "more: 10 dangling not shown - aghub memory verify --json\n")]
    [InlineData("memory report", "more: 10 similar not shown - aghub memory report --json\n")]
    [InlineData("fact show F-1", "more: 10 cards not shown - aghub fact show F-1 --json\n")]
    [InlineData("graph show fact:F-1",
        "more: neighbours past the first 30 not shown - aghub graph show fact:F-1 --limit 60\n")]
    [InlineData("find pipe", "more: 7 not shown (8 in all) - aghub find pipe --limit 8\n")]
    public async Task EveryList_StatesTruncation(string commandLine, string more)
    {
        var sixty = Enumerable.Range(1, 60).Select(i => $"/mem/{i}.md:1 [[x]]").ToList();
        var hub = new FakeHub
        {
            Replies =
            {
                ["FactList"] = _ => new FactListReply { Facts = { FactVerbTests.Info("F-1") }, Remaining = 3 },
                ["MemoryImport"] = _ => new MemoryImportReply { Dangling = { sixty } },
                ["MemoryVerify"] = _ => new MemoryImportReply { Dangling = { sixty } },
                ["MemoryReport"] = _ => new MemoryReportReply
                {
                    Import = new MemoryImportReply(), VectorsUsed = true,
                    Similar =
                    {
                        Enumerable.Range(1, 60).Select(i => new SimilarFact
                            { FactA = "F-1", FactB = $"F-{i + 1}", Score = 0.95f })
                    }
                },
                ["FactShow"] = _ => new FactReply
                    { Fact = new FactInfo(FactVerbTests.Info("F-1")) { Cards = { sixty } } },
                ["GraphShow"] = _ => new GraphShowReply
                {
                    Neighbors = { new GraphNeighbor { Node = "task:DM-1", Label = "t", Hops = 1 } }, Truncated = true
                },
                ["FindAll"] = _ => new FindAllReply
                {
                    Hits = { new FindAllHit { Kind = "fact", Id = "F-1", Title = "t" } }, Remaining = 7,
                    VectorsUsed = true
                }
            }
        };

        var (exit, output, error) = await hub.RunAsync(FactVerbTests.Split(commandLine));

        Assert.True(exit is 0 or 1, error);
        Assert.Contains(more, output);
    }
}