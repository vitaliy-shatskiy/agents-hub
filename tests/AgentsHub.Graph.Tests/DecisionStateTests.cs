using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     A decision's summary, state, successor and area: the italic annotation forms and <c>Replaces</c>,
///     <c>Supersedes</c>, <c>Amends</c>; the annotation wins where both name a successor.
/// </summary>
public sealed partial class DecisionStateTests
{
    private const string SpecDoc =
        "# Spec\n\n## 1. Purpose\n\nText that mentions D99 before the list.\n\n## 8. Decisions\n\nConfirmed 06.10.2026 00:39.\n\n"
        + "**Platform**\n\n1. One write path through the single writer. Second sentence.\n2. The database is LocalDB. *(Superseded by D3: SQLite.)*\n\n"
        + "**Design round 1 (06.10.2026 04:40)**\n\n3. Store = SQLite (replaces D2).\n4. Vectors live in a memory-mapped file.\n"
        + "5. A decision nobody cites yet (Claude's call, reversible).\n";

    private static readonly string Repo =
        TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "project", "repo"))!;

    private static readonly ProjectSetup Setup = Read(new ProjectSetup(OptionsFor(Repo)));

    private static ProjectOptions OptionsFor(string repo, string letter = "Q", string? heading = "Decisions")
    {
        return new ProjectOptions(
            [repo], ["tests"], "LogEntity", "log_Change", "HookRun",
            letter, "docs/spec.md", heading, ["Superseded"], ["Amended"]);
    }

    private static ProjectSetup Read(ProjectSetup setup)
    {
        _ = setup.Refresh();
        return setup;
    }

    /// <summary>The spec of <paramref name="repo" /> parsed with <paramref name="text" /> (the fixture's own when null).</summary>
    private static ParseResult Spec(string? text = null, ProjectSetup? setup = null, string? repo = null)
    {
        var r = repo ?? Repo;
        var path = r + "/docs/spec.md";
        return new DecisionCitationsParser(setup ?? Setup).Parse(new ParseInput(path, text ?? File.ReadAllText(path), 1,
            RepoPath: r));
    }

    /// <summary>By decision label, canonical JSON with the row's line.</summary>
    private static Dictionary<string, string> AttrsOf(ParseResult r)
    {
        return (r.Attrs ?? []).ToDictionary(a => a.Node.Key[(a.Node.Key.LastIndexOf('@') + 1)..],
            a => $"{AttrJson.Canonical(a.Json)} @{a.Line}", StringComparer.Ordinal);
    }

    [Fact]
    public void Decisions_Count_EqualsSpecItems()
    {
        var r = Spec();
        var lines = File.ReadAllLines(Path.Combine(Repo, "docs", "spec.md"));
        var section = lines.SkipWhile(l => l != "## Decisions").Skip(1)
            .TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal));
        var items = section.Count(l => Regex.IsMatch(l, @"^\d+\.\s"));
        Assert.Equal(3, items);
        Assert.Equal(items, r.Attrs!.Count);
        Assert.Equal(items, r.Edges.Count(e => e.Kind == EdgeKinds.Implements));
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["Q1"] = "{\"state\":\"in-code\",\"summary\":\"Orders are placed through the hub only.\"} @5",
                // a plain parenthesis is no annotation and no D173 form: the decision is in force
                ["Q2"] = "{\"state\":\"in-code\",\"summary\":\"The menu has its own database (amended by Q3).\"} @6",
                ["Q3"] = "{\"state\":\"in-code\",\"summary\":\"Every change of an order is logged.\"} @7"
            },
            AttrsOf(r));
    }

    [Fact]
    public void Decision_Replaces_MarksSuperseded_WithSuccessor()
    {
        var r = Spec(
            "## Decisions\n\n**Store**\n\n1. The store is a LocalDB instance.\n2. Store = SQLite file per hub (replaces Q1).\n"
            + "3. Search runs in SQLite FTS5 only, no vector index.\n4. Vectors live in a memory-mapped file. Supersedes Q3.\n"
            + "5. Cache in process memory of the hub. *(Superseded by Q2: one store.)*\n6. Cache in a separate file now (replaces Q5).\n");
        var a = AttrsOf(r);
        Assert.Equal(
            "{\"area\":\"Store\",\"state\":\"superseded\",\"successor\":\"Q2\",\"summary\":\"The store is a LocalDB instance.\"} @5",
            a["Q1"]);
        Assert.Equal(
            "{\"area\":\"Store\",\"state\":\"in-code\",\"summary\":\"Store = SQLite file per hub (replaces Q1).\"} @6",
            a["Q2"]);
        Assert.Equal(
            "{\"area\":\"Store\",\"state\":\"superseded\",\"successor\":\"Q4\",\"summary\":\"Search runs in SQLite FTS5 only, no vector index.\"} @7",
            a["Q3"]);
        // the decision's own annotation *(Superseded by ...)* names the successor, over a later decision's "replaces"
        Assert.Equal(
            "{\"area\":\"Store\",\"state\":\"superseded\",\"successor\":\"Q2\",\"summary\":\"Cache in process memory of the hub.\"} @9",
            a["Q5"]);
    }

    [Fact]
    public void Decision_Amends_MarksAmended_NotSuperseded()
    {
        var r = Spec(
            "## Decisions\n\n1. Scheduler with its own job store table.\n2. In-memory scheduler store (amends Q1).\n"
            + "3. Data access through EF Core by default. *(Amended by Q4: the SQLite provider.)*\n4. The SQLite provider of EF Core.\n");
        var a = AttrsOf(r);
        Assert.Equal(
            "{\"amendedBy\":\"Q2\",\"state\":\"amended\",\"summary\":\"Scheduler with its own job store table.\"} @3",
            a["Q1"]);
        Assert.Equal(
            "{\"amendedBy\":\"Q4\",\"state\":\"amended\",\"summary\":\"Data access through EF Core by default.\"} @5",
            a["Q3"]);
        Assert.DoesNotContain("successor", a["Q1"], StringComparison.Ordinal);
        Assert.Contains("\"state\":\"in-code\"", a["Q2"], StringComparison.Ordinal);
    }

    [Fact]
    public void Decision_GroupLineRelation_StateUnchanged()
    {
        // a group line's relations are `relates` only; a state comes from the decision's own text
        var a = AttrsOf(Spec(
            "## Decisions\n\n**First**\n\n1. The first decision of the spec.\n2. The second decision of the spec.\n\n"
            + "**Second round (Replaces Q2, amends Q1)**\n\n3. The third decision of the spec.\n"));
        Assert.Equal("{\"area\":\"First\",\"state\":\"in-code\",\"summary\":\"The second decision of the spec.\"} @6",
            a["Q2"]);
        Assert.Equal("{\"area\":\"First\",\"state\":\"in-code\",\"summary\":\"The first decision of the spec.\"} @5",
            a["Q1"]);
    }

    [Fact]
    public void Decision_Summary_FirstSentence()
    {
        var longText = "A decision whose text runs on " + string.Concat(Enumerable.Repeat("and on ", 30)) +
                       "without a stop";
        var r = Spec(
            "## Decisions\n\n1. One write path through the single writer. Second sentence.\n2. Short one. Then the rest of it follows here.\n"
            + "3. `Atlas` is a **module**  of the hub. *(Amended by Q1: named.)*\n4. " + longText + "\n");
        var a = AttrsOf(r);
        Assert.Contains("\"summary\":\"One write path through the single writer.\"", a["Q1"], StringComparison.Ordinal);
        // a first sentence under 25 characters is no summary: the whole text is
        Assert.Contains("\"summary\":\"Short one. Then the rest of it follows here.\"", a["Q2"],
            StringComparison.Ordinal);
        // annotations, emphasis and code marks dropped, blanks collapsed
        Assert.Contains("\"summary\":\"Atlas is a module of the hub.\"", a["Q3"], StringComparison.Ordinal);
        var summary = Regex.Match(a["Q4"], "\"summary\":\"([^\"]*)\"").Groups[1].Value;
        Assert.Equal(170, summary.Length); // at most 170, cut with an ellipsis
        Assert.EndsWith("…", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Spec_NoDecision_NoAttrs_CitingFile_NoAttrs()
    {
        // a spec without decisions and a file that only cites give no attribute row (the Indexer and the push write the slot with none)
        Assert.Empty(Spec("# nothing\n").Attrs ?? []);
        var notes = Repo + "/docs/notes.md";
        var cited = new DecisionCitationsParser(Setup).Parse(new ParseInput(notes, File.ReadAllText(notes), 1,
            RepoPath: Repo));
        Assert.NotEmpty(cited.Edges);
        Assert.Empty(cited.Attrs ?? []);
    }

    /// <summary>A file of no configured repository that writes a decision number names no decision of this spec.</summary>
    [Fact]
    public void Citations_OnlyOfAConfiguredRepository_ATextOfAnotherTreeNamesNoDecision()
    {
        var notes = Repo + "/docs/notes.md";
        var text = File.ReadAllText(notes);
        var parser = new DecisionCitationsParser(Setup);
        var elsewhere = Repo + "-tools";

        Assert.NotEmpty(parser.Parse(new ParseInput(notes, text, 1, RepoPath: Repo))
            .Edges); // control: the repository's own file cites
        var other = parser.Parse(new ParseInput(elsewhere + "/docs/notes.md", text, 1, RepoPath: elsewhere));
        var none = parser.Parse(new ParseInput(elsewhere + "/docs/notes.md", text, 1));
        Assert.Equal((0, 0), (other.Edges.Count, other.Nodes.Count));
        Assert.Equal((0, 0), (none.Edges.Count, none.Nodes.Count));
    }

    /// <summary>A file in the parser's exclusion list names decisions as data and cites nothing.</summary>
    [Fact]
    public void Citations_DecisionMapAndItsCheckerFiles_CiteNothing_AnOrdinaryDocStillCites()
    {
        var text = File.ReadAllText(Repo + "/docs/notes.md");
        var parser = new DecisionCitationsParser(Setup);

        ParseResult At(string relative)
        {
            return parser.Parse(new ParseInput(Repo + "/" + relative, text, 1, RepoPath: Repo));
        }

        Assert.NotEmpty(At("docs/notes.md").Edges); // control: an ordinary doc cites
        Assert.NotEmpty(At("docs/decision-map-notes.md").Edges); // a name that only starts like the map is no map
        Assert.NotEmpty(At("tools/decision-mapper/notes.md").Edges); // nor a folder that only starts like the checker's
        foreach (var excluded in new[]
                 {
                     "docs/decision-map.md", "tools/decision-map/tests/fixtures/spec.md",
                     "tools/decision-map/check-decision-map.ps1"
                 })
        {
            var r = At(excluded);
            Assert.True((r.Edges.Count, r.Nodes.Count) == (0, 0), excluded);
        }
    }

    /// <summary>A number the spec does not hold makes no node and no edge, and is counted once in the run's notes.</summary>
    [Fact]
    public void Citation_OfADecisionTheSpecDoesNotHold_MakesNoNode_AndIsCountedInTheRunsNotes()
    {
        var setup = Read(new ProjectSetup(OptionsFor(Repo)));
        var notes = Repo + "/docs/notes.md";
        // "See Q1-Q3 and Q2-3 and Q10 - Q20": the spec holds Q1, Q2 and Q3 (its item 4 stands under another heading)
        var cited = new DecisionCitationsParser(setup).Parse(new ParseInput(notes, File.ReadAllText(notes), 1,
            RepoPath: Repo));
        Assert.Equal(["Q1", "Q2", "Q3"],
            cited.Nodes.Where(n => n.Ref.Kind == NodeKinds.Decision).Select(n => n.Label)
                .Order(StringComparer.Ordinal));
        Assert.Equal(["Q1", "Q2", "Q3"],
            cited.Edges.Where(e => e.Kind == EdgeKinds.Cites).Select(e => e.To.Key[(e.To.Key.LastIndexOf('@') + 1)..])
                .Distinct().Order(StringComparer.Ordinal));
        Assert.Equal([$"{Repo}: 2 citations of decisions the spec does not hold: no decision node is made for them"],
            setup.TakeRunNotes());
        Assert.Empty(setup.TakeRunNotes());
    }

    [Fact]
    public void ParseDecisions_NumberFirstSentenceWhoAndWhen_SupersededAndRelated()
    {
        var setup = Read(new ProjectSetup(OptionsFor(Repo, "D")));
        var a = AttrsOf(Spec(SpecDoc, setup));
        Assert.Equal(["D1", "D2", "D3", "D4", "D5"],
            a.Keys.Order(StringComparer.Ordinal)); // only the numbered items under the Decisions heading
        Assert.Equal(
            "{\"area\":\"Platform\",\"state\":\"in-code\",\"summary\":\"One write path through the single writer.\"} @13",
            a["D1"]); // line 13 of the fixture text
        Assert.Equal(
            "{\"area\":\"Platform\",\"state\":\"superseded\",\"successor\":\"D3\",\"summary\":\"The database is LocalDB.\"} @14",
            a["D2"]);
        Assert.Contains("\"area\":\"Design round 1 (06.10.2026 04:40)\"", a["D3"],
            StringComparison.Ordinal);
        Assert.Contains("\"state\":\"in-code\"", a["D3"], StringComparison.Ordinal);
        // no declared heading, no decision
        Assert.Empty(Spec(SpecDoc, Read(new ProjectSetup(OptionsFor(Repo, "D", null)))).Attrs ?? []);
    }

    [Fact]
    public void BuildDecisions_CitedInCodeDocsOnlyCitedNowhereSuperseded()
    {
        var setup = Read(new ProjectSetup(OptionsFor(Repo, "D")));
        var a = AttrsOf(Spec("## Decisions\n\n1. In code.\n2. Old. *(Superseded by D1.)*\n3. Docs only.\n4. Nowhere.\n",
            setup));
        Assert.Equal(4, a.Count);
        Assert.Equal("{\"state\":\"superseded\",\"successor\":\"D1\",\"summary\":\"Old.\"} @4", a["D2"]);
        Assert.Equal(3, a.Values.Count(v => v.Contains("\"state\":\"in-code\"", StringComparison.Ordinal)));
        Assert.Empty(Spec("# nothing", setup).Attrs ?? []); // no numbered decision
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void TheRealRepository_EveryDecisionOfTheSpecIsARow_NoRowClaimsMoreThanItsText()
    {
        var root = TextRefScan.NormalizePath(RepoRoot.Find())!;
        var setup = new ProjectSetup(OptionsFor(root,
            "D")); // the parser reads its options only: no catalog of the whole repository
        var text = File.ReadAllText(Path.Combine(root, "docs", "spec.md"));
        var r = Spec(text, setup, root);
        var numbered = Regex.Count(text[text.IndexOf("## 8. Decisions", StringComparison.Ordinal)..], @"^\d+\. ",
            RegexOptions.Multiline);
        Assert.Equal(numbered, r.Attrs!.Count);
        var states = r.Attrs.Select(x => Regex.Match(x.Json, "\"state\":\"([a-z-]+)\"").Groups[1].Value).ToList();
        Assert.All(states, s => Assert.Contains(s, new[] { "in-code", "amended", "superseded" }));
        // every superseded or amended decision names the one that did it, and that one is a decision of the spec
        var labels = r.Attrs.Select(x => x.Node.Key[(x.Node.Key.LastIndexOf('@') + 1)..])
            .ToHashSet(StringComparer.Ordinal);
        foreach (var x in r.Attrs.Where(x => !x.Json.Contains("\"in-code\"", StringComparison.Ordinal)))
            Assert.Contains(Regex.Match(x.Json, "\"(?:successor|amendedBy)\":\"(D\\d+)\"").Groups[1].Value, labels);
        Assert.Contains(states, s => s == "superseded"); // D9 "*(Superseded by D66: SQLite.)*"
        Assert.Contains(states, s => s == "amended"); // D10 "*(Amended by D66: ...)*"
    }
}
