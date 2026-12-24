using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// decision-citations: every text file cites the decisions it names (D12, short ranges expanded); the declared spec
/// implements its numbered items instead, with state attributes (D173). A number the spec does not hold makes no
/// node and is counted in the run's notes.
/// </summary>
public sealed partial class DecisionCitationsParser(ProjectSetup setup) : IGraphParser
{
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".md", ".ps1", ".json", ".js", ".mjs", ".proto", ".csproj", ".props", ".targets", ".slnx", ".yml",
        ".yaml", ".txt"
    };

    /// <summary>Paths that name every decision as data, never as a citation; a trailing / is a folder.</summary>
    private static readonly string[] NotCiting = ["docs/decision-map.md", "tools/decision-map/"];

    private readonly Regex? _citation = setup.Options.DecisionLetter is { Length: > 0 } d
        ? new Regex(
            @"(?<![\w-])" + Regex.Escape(d) + @"(\d{1,3})(?:\s*-\s*(?:" + Regex.Escape(d) + @")?(\d{1,3}))?(?![\w])",
            RegexOptions.None,
            Regex.InfiniteMatchTimeout)
        : null;

    private readonly HashSet<string> _repos =
        new((setup.Options.Repos ?? []).Select(r => HarnessText.Norm(Path.GetFullPath(r))), HarnessText.PathComparer);

    public string Name => "decision-citations";

    public bool Accepts(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var name = HarnessText.FileNameOf(path);
        // a lock file holds base64 hashes; a .local.json is the machine's own
        return _citation is not null && TextExtensions.Contains(Path.GetExtension(name))
                                     && !string.Equals(name, "packages.lock.json",
                                         StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".local.json",
                                         StringComparison.OrdinalIgnoreCase);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (_citation is null || input.Text.Contains('\0', StringComparison.Ordinal))
            return ParseResult.Empty;
        var letter = setup.Options.DecisionLetter!;
        var repo = ProjectText.RepoOf(input);
        // a text outside the configured repositories cites no decision of this spec
        if (repo is null || !_repos.Contains(HarnessText.Norm(repo)) || IsNotCiting(input.Path, repo))
            return ParseResult.Empty;
        var file = HarnessText.FileOf(input);

        NodeDraft Decision(int n)
        {
            return new NodeDraft(new NodeRef(NodeKinds.Decision, ProjectText.InRepo(repo, $"{letter}{n}")),
                $"{letter}{n}");
        }

        var lines = input.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (repo is not null && setup.Options.SpecFile is { } spec
                             && string.Equals(HarnessText.Norm(input.Path), HarnessText.Combine(repo, spec),
                                 HarnessText.PathComparison))
        {
            var items = Defined(lines, setup.Options.DecisionHeading).ToList();
            return Hits.Collect(items.Select(d => new Hit(file, Decision(d.N), EdgeKinds.Implements, d.Line)))
                with
            {
                Attrs =
                    [
                        .. States(items, letter).DistinctBy(s => s.N)
                            .Select(s => new NodeAttrDraft(Decision(s.N).Ref, s.Json, s.Line))
                    ]
            };
        }

        // null = no spec is declared: every number written is taken as one
        var held = setup.Catalog.For(repo).Decisions;
        var unheld = 0;
        var hits = new List<Hit>();
        for (var i = 0; i < lines.Count; i++)
            foreach (Match m in _citation.Matches(lines[i]))
            {
                var a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var b = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : a;
                var list = b > a && b - a <= 5 ? Enumerable.Range(a, b - a + 1) : b > a ? [a, b] : [a];
                foreach (var n in list)
                    if (held is null || held.Contains(n))
                        hits.Add(new Hit(file, Decision(n), EdgeKinds.Cites, i + 1));
                    else
                        unheld++;
            }

        if (unheld > 0 && repo is not null)
            setup.CitedUnheld(repo, unheld);
        return Hits.Collect(hits);
    }

    private static bool IsNotCiting(string path, string repo)
    {
        var p = HarnessText.Norm(path);
        return NotCiting.Any(x => x.EndsWith('/', StringComparison.Ordinal)
            ? p.StartsWith(HarnessText.Combine(repo, x.TrimEnd('/')) + "/", HarnessText.PathComparison)
            : string.Equals(p, HarnessText.Combine(repo, x), HarnessText.PathComparison));
    }

    [GeneratedRegex(@"^#{1,3}\s+(.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(\d+)\.\s+")]
    private static partial Regex NumberedItem();

    internal static HashSet<int> Held(string spec, string? heading)
    {
        return [.. Defined([.. spec.Split('\n').Select(l => l.TrimEnd('\r'))], heading).Select(d => d.N)];
    }

    private static IEnumerable<Item> Defined(List<string> lines, string? word)
    {
        if (word is not { Length: > 0 })
            yield break;
        var heading = new Regex(@"\b" + Regex.Escape(word) + @"\b", RegexOptions.IgnoreCase,
            Regex.InfiniteMatchTimeout);
        var on = false;
        var group = "";
        for (var i = 0; i < lines.Count; i++)
        {
            if (Heading().Match(lines[i]) is { Success: true } h)
            {
                on = heading.IsMatch(h.Groups[1].Value);
                continue;
            }

            if (!on)
                continue;
            if (GroupLine().Match(lines[i]) is { Success: true } g)
                group = g.Groups[1].Value;
            else if (NumberedItem().Match(lines[i]) is { Success: true } m)
                yield return new Item(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), i + 1,
                    lines[i][m.Length..], group);
        }
    }

    /// <summary>
    /// Each decision's attributes (D173): state is superseded or amended when its annotation or another decision's text
    /// says so, else in-code. A group line's relations set no state.
    /// </summary>
    private IEnumerable<(int N, string Json, int Line)> States(List<Item> items, string letter)
    {
        var d = Regex.Escape(letter);
        var superseded = Annotation(setup.Options.DecisionSuperseded, d);
        var amended = Annotation(setup.Options.DecisionAmended, d);
        // ranges mark every id; annotations are skipped, their prose states no relation
        var relation = new Regex(
            @"\b(replaces|supersedes|amends)\s+" + d + @"(\d{1,3})(?:\s*-\s*(?:" + d + @")?(\d{1,3}))?(?![\w])",
            RegexOptions.IgnoreCase, Regex.InfiniteMatchTimeout);
        var replacedBy = new Dictionary<int, int>();
        var amendedBy = new Dictionary<int, int>();
        foreach (var item in items)
            foreach (Match m in relation.Matches(Annotations().Replace(item.Body, "")))
            {
                var from = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                var to = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : from;
                for (var target = from; target <= Math.Max(from, to); target++)
                    if (target != item.N)
                        _ = (m.Groups[1].Value.Equals("amends", StringComparison.OrdinalIgnoreCase)
                            ? amendedBy
                            : replacedBy).TryAdd(target, item.N);
            }

        foreach (var item in items)
        {
            var successor = By(superseded, item.Body) ?? (replacedBy.TryGetValue(item.N, out var r) ? r : null);
            var amender = By(amended, item.Body) ?? (amendedBy.TryGetValue(item.N, out var a) ? a : null);
            var o = new JsonObject
            {
                ["summary"] = FirstSentence(item.Body),
                ["state"] = successor is not null ? "superseded" : amender is not null ? "amended" : "in-code"
            };
            if (successor is { } s)
                o["successor"] = $"{letter}{s}";
            if (amender is { } am)
                o["amendedBy"] = $"{letter}{am}";
            if (item.Group.Length > 0)
                o["area"] = item.Group;
            yield return (item.N, o.ToJsonString(), item.Line);
        }
    }

    /// <summary>The *(word by Dn)* annotation; null without a declared word.</summary>
    private static Regex? Annotation(IReadOnlyList<string>? words, string letter)
    {
        return words?.Where(w => w.Length > 0).ToList() is { Count: > 0 } list
            ? new Regex(@"\*\((" + string.Join('|', list.Select(Regex.Escape)) + ") by " + letter + @"(\d+)[^)]*\)\*",
                RegexOptions.IgnoreCase,
                Regex.InfiniteMatchTimeout)
            : null;
    }

    private static int? By(Regex? annotation, string body)
    {
        return annotation?.Match(body) is { Success: true } m
            ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)
            : null;
    }

    /// <summary>The first sentence when at least 25 characters, else the whole text, cut at 170.</summary>
    private static string FirstSentence(string body)
    {
        var t = Blanks().Replace(Marks().Replace(Annotations().Replace(body, ""), ""), " ").Trim();
        var m = Sentence().Match(t);
        var r = m.Success && m.Groups[1].Length >= 25 ? m.Groups[1].Value : t;
        return r.Length > 170 ? r[..169].TrimEnd() + "…" : r;
    }

    [GeneratedRegex(@"^\*\*(.+)\*\*\s*$")]
    private static partial Regex GroupLine();

    [GeneratedRegex(@"\*\([^)]*\)\*")]
    private static partial Regex Annotations();

    [GeneratedRegex("[*`]")]
    private static partial Regex Marks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blanks();

    [GeneratedRegex(@"^(.+?[.!?])(\s|$)")]
    private static partial Regex Sentence();

    /// <summary>A numbered decision of the spec; Group is the bold line above its run of items.</summary>
    private sealed record Item(int N, int Line, string Body, string Group);
}