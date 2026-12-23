using System.Text.Json;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

public sealed partial class ScenarioTests
{
    /// <summary>Another indexed repository, listed first and mapping a gRPC service of its own.</summary>
    private static void InOtherRepo(Action<string> run)
    {
        var root = Directory.CreateTempSubdirectory("aghub-scn-other-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "A"));
            System.IO.File.WriteAllText(Path.Combine(root, "A", "A.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n  </PropertyGroup>\n</Project>\n");
            System.IO.File.WriteAllText(Path.Combine(root, "A", "Program.cs"),
                "namespace A;\n\nstatic class Program\n{\n    static void Main()\n    {\n        app.MapGrpcService<Svc>();\n    }\n}\n\npublic sealed class Svc\n{\n}\n");
            run(TextRefScan.NormalizePath(root)!);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    /// <summary>A scenarios file walks only its own repository.</summary>
    [Fact]
    public void Scenario_WalksItsOwnRepository_NotAnotherTheHubIndexes()
    {
        InOtherRepo(other =>
        {
            var s = Steps(Derive(Place, otherRepo: other), "place");
            Assert.Equal(7, s.Count);
            Assert.Equal("pipe > OrdersService: Place", Line(s[2]));
        });
    }

    /// <summary>A scenarios file in neither repository, with no root declared, finds no verb of either.</summary>
    [Fact]
    public void Scenario_FileInNeitherRepository_WalksNone_NotTheFirst()
    {
        InOtherRepo(other =>
        {
            var outside = DeriveWith(Options(Repo, other + "-config/planned/scenarios.json", otherRepo: other), Place);
            var attr = Assert.Single(outside.Attrs!, a => string.Equals(a.Node.Kind, NodeKinds.Scenario, StringComparison.Ordinal));
            Assert.Equal("scenario:place", attr.Node.Key); // of no repository
            var none = JsonElement.Parse(attr.Json).GetProperty("steps").EnumerateArray().ToList();
            Assert.Equal("cli > cli: not derived: no CLI verb \"place\" in the code", Line(none[0]));
            Assert.All(none,
                x => Assert.Equal("not-derived", Str(x, "state"))); // and the declared classes: none is in "the code"
        });
    }

    /// <summary>
    ///     A verb entry is the kebab name of its <c>static Command X(</c> member, not the first <c>new Command</c> literal;
    ///     an expression-bodied <c>new(...)</c> is a verb.
    /// </summary>
    [Fact]
    public void Scenario_VerbEntry_IsTheMembersKebabName_NotACommandLiteral()
    {
        InCafeCopy(
            r => System.IO.File.WriteAllText(Path.Combine(r, "src", "Cafe.Cli", "Verbs", "AaVerbs.cs"),
                "namespace Cafe.Cli.Verbs;\n\nstatic class AaVerbs\n{\n    public static Command Fact(Bind bind) => new(\"fact\", \"Facts\")\n    {\n        FactPlace(bind),\n    };\n\n"
                + "    static Command FactPlace(Bind bind)\n    {\n        var command = new Command(\"place\", \"Another place\");\n"
                + "        command.SetAction(async (r, ct) => await bind.Client.FindAsync(new(), ct));\n        return command;\n    }\n}\n"),
            repo =>
            {
                var r = DeriveWith(Options(repo, repo + "/planned/scenarios.json"),
                    """{ "scenarios": [{ "id": "v", "name": "V", "entries": ["verb:place", "verb:fact", "verb:fact-place", "verb:find-order", "verb:find"] }] }""");
                var s = Steps(r, "v");
                var entries = s.Where(x => Str(x, "from") is "actor" or "cli" && string.Equals(Str(x, "to"), "cli", StringComparison.Ordinal))
                    .Select(x => $"{Line(x)} @ {Str(x, "file")}");
                Assert.Equal(
                    [
                        "actor > cli: cafe place @ src/Cafe.Cli/Verbs/OrderVerbs.cs",
                        "actor > cli: cafe fact @ src/Cafe.Cli/Verbs/AaVerbs.cs",
                        "actor > cli: cafe fact-place @ src/Cafe.Cli/Verbs/AaVerbs.cs",
                        "actor > cli: cafe find-order @ src/Cafe.Cli/Verbs/OrderVerbs.cs",
                        "cli > cli: not derived: no CLI verb \"find\" in the code @ "
                    ],
                    entries, StringComparer.Ordinal);
                Assert.Contains(s, x => string.Equals(Line(x), "cli > pipe: rpc Place", StringComparison.Ordinal) && string.Equals(Str(x, "section"), "cafe place", StringComparison.Ordinal));
            });
    }

    /// <summary>The write scenario starts at the write verb and reaches its gRPC handler.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void TheRealRepository_TheWriteScenario_ReachesItsHandler()
    {
        var r = Real.Value;
        var s = Steps(r, "write");
        Assert.Equal("src/AgentsHub.Cli/Verbs/WriteVerbs.cs", Str(s[0], "file"));
        var rpc = s.FindIndex(x => string.Equals(Line(x), "cli > pipe: rpc Add", StringComparison.Ordinal));
        Assert.True(rpc > 0);
        Assert.Equal("pipe", Str(s[rpc + 1], "from"));
        Assert.Equal("Add", Str(s[rpc + 1], "label"));
        Assert.Equal("derived", Str(s[rpc + 1], "state"));
        Assert.DoesNotContain(s,
            x => Str(x, "label")!.Contains("no handler", StringComparison.Ordinal) ||
                 Str(x, "label")!.Contains("no CLI verb", StringComparison.Ordinal));
        // every verb entry of the file resolves
        Assert.DoesNotContain(r.Attrs!.Select(a => a.Json), j => j.Contains("no CLI verb", StringComparison.Ordinal));
    }

    /// <summary>A field of the wrong type is the file's error, named with file and field.</summary>
    [Theory]
    [InlineData("""{ "scenarios": [{ "id": 7, "name": "N", "entries": [] }] }""", "scenarios[0].id")]
    [InlineData("""{ "scenarios": [{ "id": "a", "name": ["N"], "entries": [] }] }""", "scenarios[0].name")]
    [InlineData("""{ "scenarios": [{ "id": "a", "name": "N", "entries": [5] }] }""", "scenarios[0].entries[0]")]
    [InlineData("""{ "scenarios": [{ "id": "a", "name": "N", "entries": [{ "at": 5 }] }] }""",
        "scenarios[0].entries[0].at")]
    [InlineData("""{ "scenarios": [{ "id": "a", "name": "N", "entries": [{ "at": "verb:place", "until": true }] }] }""",
        "scenarios[0].entries[0].until")]
    public void Scenario_AFieldThatIsNoString_IsAFormatErrorNamingIt(string json, string field)
    {
        var ex = Assert.Throws<FormatException>(() => Derive(json));
        Assert.Contains("planned/scenarios.json", ex.Message, StringComparison.Ordinal);
        Assert.Contains(field + " is not a string", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A second scenario of one id is skipped and said on the first.</summary>
    [Fact]
    public void Scenario_ASecondOfOneId_IsSkippedAndSaid()
    {
        var r = Derive(
            """{ "scenarios": [{ "id": "place", "name": "First", "entries": ["verb:place"] }, { "id": "place", "name": "Second", "entries": ["verb:find-order"] }] }""");
        Assert.Single(r.Attrs!);
        Assert.Single(r.Nodes, n => string.Equals(n.Ref.Kind, NodeKinds.Scenario, StringComparison.Ordinal));
        var s = Steps(r, "place");
        Assert.Equal("First", Attr(r, "place").GetProperty("name").GetString());
        Assert.Equal(8, s.Count);
        Assert.Equal("cli > cli: not derived: a second scenario with the id \"place\" (\"Second\") is skipped",
            Line(s[7]));
        Assert.Equal("not-derived", Str(s[7], "state"));
        Assert.DoesNotContain(s, x => Str(x, "label")!.Contains("find-order", StringComparison.Ordinal));
    }

    /// <summary>The copy with a read access class, a write access class and a file user.</summary>
    private static void WithExtra(string scenarios, Action<ParseResult> check,
        Func<ProjectOptions, ProjectOptions>? change = null)
    {
        InCafeCopy(r => System.IO.File.WriteAllText(Path.Combine(r, "src", "Cafe.Core", "Extra.cs"), Extra), repo =>
        {
            var options = Options(repo, repo + "/planned/scenarios.json") with
            {
                Stores =
                [
                    new DeclaredStore("receipts", "receipt spool", "JSONL files", ["ReceiptSpool"], ["ReceiptReplayer"])
                ],
                Access = [new DeclaredAccess("SqlOrderStore", "read"), new DeclaredAccess("Writer", "write")]
            };
            check(DeriveWith(change?.Invoke(options) ?? options, scenarios));
        });
    }

    /// <summary>A read goes through the reader and names its tables; no change-log step.</summary>
    [Fact]
    public void Scenario_Read_NamesItsTables_NoChangeLogStep()
    {
        WithExtra("""{ "scenarios": [{ "id": "read", "name": "Read", "entries": ["method:Counter.Run"] }] }""", r =>
        {
            Assert.Equal(
                [
                    "Counter > Counter: not derived: nothing in the code calls Counter.Run",
                    "Counter > SqlOrderStore: Count", "SqlOrderStore > db: reads: ord_Order"
                ],
                Steps(r, "read").Select(Line), StringComparer.Ordinal);
            Assert.DoesNotContain(Attr(r, "read").GetProperty("actors").EnumerateArray(),
                a => string.Equals(a.GetProperty("id").GetString(), "log", StringComparison.Ordinal));
        });
    }

    /// <summary>Database and change-log steps stand at the access member's line, the call step at the caller's.</summary>
    [Fact]
    public void Scenario_StoreStep_StandsAtTheAccessMembersLine()
    {
        WithExtra("""{ "scenarios": [{ "id": "save", "name": "Save", "entries": ["method:Counter.Save"] }] }""", r =>
        {
            var s = Steps(r, "save");
            Assert.Equal(
                [
                    "Counter > Counter: not derived: nothing in the code calls Counter.Save @ :0",
                    "Counter > Writer: WriteAsync @ src/Cafe.Core/Extra.cs:21",
                    "Writer > db: one transaction: ord_Order @ src/Cafe.Core/Extra.cs:5",
                    "Writer > log: change-log rows, same transaction @ src/Cafe.Core/Extra.cs:5"
                ],
                s.Select(x => $"{Line(x)} @ {Src(x)}"), StringComparer.Ordinal);
        });
    }

    /// <summary>A file operation is a step to a store only in a class declared in <c>fileUsers</c>.</summary>
    [Fact]
    public void Scenario_FileOperation_OfADeclaredFileUser_IsAStepToItsStore()
    {
        const string again =
            """{ "scenarios": [{ "id": "again", "name": "Again", "entries": ["method:Counter.Again", "method:ReceiptSpool.Write"] }] }""";
        WithExtra(again, r => Assert.Equal(
            [
                "Counter > Counter: not derived: nothing in the code calls Counter.Again",
                "Counter > ReceiptReplayer: ReceiptReplayer.Replay",
                "Counter > receipts: File.ReadAllText",
                "ReceiptSpool > ReceiptSpool: not derived: nothing in the code calls ReceiptSpool.Write"
            ],
            Steps(r, "again").Select(Line), StringComparer.Ordinal));
        // not declared a file user: no step to the store
        WithExtra(again, r => Assert.DoesNotContain(Steps(r, "again"), x => string.Equals(Str(x, "to"), "receipts", StringComparison.Ordinal)),
            o => o with { Stores = [new DeclaredStore("receipts", "receipt spool", "JSONL files", ["ReceiptSpool"])] });
    }

    /// <summary>A declared class the code no longer holds is said in every scenario.</summary>
    [Fact]
    public void Scenario_DeclaredClassGoneFromTheCode_IsSaidInEveryScenario()
    {
        WithExtra(
            """{ "scenarios": [{ "id": "a", "name": "A", "entries": ["verb:place"] }, { "id": "b", "name": "B", "entries": ["weird"] }] }""",
            r =>
            {
                string[] gone =
                [
                    "cli > cli: not derived: declared store class of \"receipts\" OldSpool (planned/roles.json) is not in the code",
                    "cli > cli: not derived: declared class working on the files of \"receipts\" OldReplayer (planned/roles.json) is not in the code",
                    "cli > cli: not derived: declared write access class OldWriter (planned/roles.json) is not in the code"
                ];
                foreach (var id in (string[])["a", "b"])
                {
                    var s = Steps(r, id);
                    Assert.Equal(gone, s.TakeLast(3).Select(Line), StringComparer.Ordinal);
                    Assert.All(s.TakeLast(3),
                        x => Assert.Equal("Declared inputs that no longer resolve", Str(x, "section")));
                    Assert.All(s.TakeLast(3), x => Assert.Equal("not-derived", Str(x, "state")));
                }

                Assert.DoesNotContain(Steps(r, "a"),
                    x => Str(x, "label")!.Contains("SqlOrderStore (planned", StringComparison.Ordinal));
            }, o => o with
            {
                Stores =
                [
                    new DeclaredStore("receipts", "receipt spool", "JSONL files", ["ReceiptSpool", "OldSpool"],
                        ["OldReplayer"])
                ],
                Access = [new DeclaredAccess("SqlOrderStore", "read"), new DeclaredAccess("OldWriter", "write")]
            });
    }

    /// <summary>A call through a handler table is one step to the handlers' class, naming them.</summary>
    [Fact]
    public void Scenario_HandlerTable_IsOneStepNamingItsHandlers()
    {
        InCafeCopy(r => System.IO.File.WriteAllText(Path.Combine(r, "src", "Cafe.Core", "Replay.cs"), Replay), repo =>
        {
            var r = DeriveWith(Options(repo, repo + "/planned/scenarios.json"),
                """{ "scenarios": [{ "id": "replay", "name": "Replay", "entries": ["method:Replayer.Replay"] }] }""");
            var s = Steps(r, "replay");
            Assert.Equal(
                [
                    "Replayer > Replayer: not derived: nothing in the code calls Replayer.Replay",
                    "Replayer > OrdersService: one of 2 handlers, chosen by rpc name: Place, Find"
                ],
                s.Select(Line), StringComparer.Ordinal);
            Assert.Equal("src/Cafe.Core/Replay.cs:19", Src(s[1]));
            Assert.Equal("call", Str(s[1], "kind"));
            Assert.Equal("if (_handlers.TryGetValue(rpc, out var handler))", Str(s[1], "cond"));
            Assert.Equal("handler table at src/Cafe.Core/Replay.cs:9; each handler then runs as in its own scenario",
                Str(s[1], "note"));
        });
    }

    /// <summary>This repository's offline scenario holds the replayer's handler-table step.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void TheRealRepository_TheOfflineScenario_HoldsTheHandlerTableStep()
    {
        var table = Assert.Single(Steps(Real.Value, "offline"),
            x => Str(x, "label")!.Contains("handlers, chosen by rpc name: ", StringComparison.Ordinal));
        Assert.Equal(("QueueReplayer", "HubGrpcService"), (Str(table, "from"), Str(table, "to")));
        Assert.StartsWith("handler table at src/AgentsHub.Core/Queue/QueueReplayer.cs:", Str(table, "note"),
            StringComparison.Ordinal);
    }

    /// <summary>
    ///     Of members with one name, a call passing a database context goes to the one taking a context first, any other
    ///     call to one that does not.
    /// </summary>
    [Fact]
    public void Scenario_CallOfAnOverloadedMember_GoesToTheOverloadItsFirstArgumentPicks()
    {
        InCafeCopy(r => System.IO.File.WriteAllText(Path.Combine(r, "src", "Cafe.Core", "Ledger.cs"), Overloads),
            repo =>
            {
                var r = DeriveWith(Options(repo, repo + "/planned/scenarios.json"),
                    """{ "scenarios": [{ "id": "sum", "name": "Sum", "entries": ["method:Ledger.Total", "method:Ledger.Named"] }] }""");
                Assert.Equal(
                    [
                        "Ledger > Ledger: not derived: nothing in the code calls Ledger.Total",
                        "Ledger > Ledger: not derived: nothing in the code calls Ledger.Named",
                        "Ledger > Barista: Brew"
                    ],
                    Steps(r, "sum").Select(Line), StringComparer.Ordinal);
            });
    }

    /// <summary><c>FindAsync(db, ...)</c> must not walk into the public full-text <c>FindAsync(string, ...)</c>.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void TheRealRepository_TheImportScenario_WalksTheOverloadTheCallNames()
    {
        var s = Steps(Real.Value, "import");
        var notes = s.FindIndex(x => string.Equals(Line(x), "HubGrpcService > UbtService: NotesAsync", StringComparison.Ordinal));
        Assert.True(notes > 0);
        Assert.Equal("HubGrpcService > UbtService: LinksAsync", Line(s[notes + 1]));
    }

    [Fact]
    public void Scenario_NotJson_IsAFormatError()
    {
        Assert.Throws<FormatException>(() => Derive("{ not json"));
    }
}
