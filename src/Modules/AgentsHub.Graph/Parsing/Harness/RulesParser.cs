using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// rules: a rule file implements its rule node; the rule registry links the enforcing script to every rule whose
/// enforced row names a markdown source. A registry whose header and rows disagree throws FormatException.
/// An enforcer that resolves to no file is an unresolved node, never placed in a folder by guess.
/// </summary>
public sealed partial class RulesParser(HarnessSetup setup) : IGraphParser
{
    public string Name => "rules";

    public bool Accepts(string path)
    {
        return (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
                setup.Options.RuleRoots?.Any(r => HarnessText.IsDirectChildOf(path, r)) == true)
               || (setup.Options.RuleRegistry is { } registry && HarnessText.IsOneOf(path, [registry]));
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        if (setup.Options.RuleRegistry is { } registry && HarnessText.IsOneOf(input.Path, [registry]))
            return Registry(input, text);
        _ = HarnessText.FrontMatter(text, input.Path);
        var name = HarnessText.FileNameOf(input.Path)[..^".md".Length];
        var rule = new NodeDraft(new NodeRef(NodeKinds.Rule, name), name);
        return HarnessText.Collect(
            new[] { (HarnessText.FileOf(input), rule, EdgeKinds.Implements, (int?)1) }
                .Concat(HarnessText.MarkdownRefs(text, input.Path, setup)
                    .Select(r => (rule.Ref, r.Node, r.Kind, r.Line))));
    }

    [GeneratedRegex(@"^([ \t]+)id:\s*'([^']+)',?\s*$", RegexOptions.Multiline)]
    private static partial Regex RowStart();

    [GeneratedRegex(@"^//\s+(?<file>[\w.-]+\.(?:js|mjs|cjs))\s+DENIES\b", RegexOptions.Multiline)]
    private static partial Regex Enforcer();

    [GeneratedRegex(@"^[~.\w%][^\s()]*\.md$", RegexOptions.IgnoreCase)]
    private static partial Regex MarkdownSource();

    [GeneratedRegex(@"\\(.)")]
    private static partial Regex Escaped();

    private ParseResult Registry(ParseInput input, string text)
    {
        var rows = Rows(text).ToList();
        if (rows.Count == 0)
            throw new FormatException($"{input.Path}: no rule row found (no line \"id: '...'\")");
        var enforcer = Enforcer().Match(text);
        var enforced = rows.Where(r => r.State is "gate" or "note").ToList();
        if (enforced.Count > 0 && !enforcer.Success)
            throw new FormatException(
                $"{input.Path}: {enforced.Count} enforced rules and no hook named as their enforcer (no header line \"<name>.js   DENIES ...\")");
        if (enforcer.Success && enforced.Count == 0)
            throw new FormatException(
                $"{input.Path}: names {enforcer.Groups["file"].Value} as its enforcer, and none of its {rows.Count} rows reads as enforced (no 'enforced: true')");
        if (!enforcer.Success)
            return ParseResult.Empty; // every row is counted or shadow: nothing enforces it
        var token = enforcer.Groups["file"].Value;
        var script = HarnessText.Resolve(token, input.Path, setup.Options, setup.Catalog) is { } file
            ? HarnessText.Script(file)
            : HarnessText.Script(HarnessText.Stated(token, setup.Options),
                true); // where the registry means it is not guessed
        // the hook the header names takes the effect and enforced rows; a gate among them makes it a gate
        var hookName = token[..token.LastIndexOf('.', StringComparison.Ordinal)];
        var effect = new JsonObject
        {
            ["effect"] = enforced.Any(r => r.State == "gate") ? "gate" : "note",
            ["rules"] = new JsonArray([
                .. enforced.Select(r => (JsonNode)new JsonObject
                    { ["id"] = r.Id, ["effect"] = r.State, ["line"] = r.Line })
            ])
        }.ToJsonString();
        var line = HarnessText.LineOf(text, enforcer.Index);
        var hooks = setup.Catalog.EventsOfManifestHook(hookName)
            .Select(ev => new NodeDraft(new NodeRef(NodeKinds.Hook, $"{ev}:{hookName}"), hookName)).ToList();
        var result = HarnessText.Collect(
            from r in enforced
            let source = r.Source?.Split(',')[0].Trim()
            where source is not null && MarkdownSource().IsMatch(source)
            let stem = HarnessText.FileNameOf(source)[..^".md".Length]
            select (script.Ref, new NodeDraft(new NodeRef(NodeKinds.Rule, stem), stem), EdgeKinds.Implements,
                (int?)r.Line),
            [script, .. hooks]); // the enforcer's own draft, so an unresolved one says so
        return result with { Attrs = [.. hooks.Select(h => new NodeAttrDraft(h.Ref, effect, line))] };
    }

    /// <summary>A row runs from its id: line to the next.</summary>
    private static IEnumerable<Row> Rows(string text)
    {
        var starts = RowStart().Matches(text);
        for (var i = 0; i < starts.Count; i++)
        {
            var m = starts[i];
            var end = i + 1 < starts.Count ? starts[i + 1].Index : Math.Min(text.Length, m.Index + 6000);
            var body = text[m.Index..end];
            var enforced = Flag(body, "enforced") == true;
            var shadow = Flag(body, "shadow") == true;
            var state = shadow ? "shadow" : !enforced ? "counted" : Pick(body, "mainMode") == "note" ? "note" : "gate";
            yield return new Row(m.Groups[2].Value, state, Pick(body, "source"),
                HarnessText.LineOf(text, m.Index + m.Groups[1].Length));
        }
    }

    private static string? Pick(string body, string key)
    {
        var m = Regex.Match(body, @"^\s+" + key + @":\s*(?:'(?<v>(?:[^'\\]|\\.)*)'|""(?<v>(?:[^""\\]|\\.)*)"")",
            RegexOptions.Multiline,
            Regex.InfiniteMatchTimeout);
        return m.Success ? Escaped().Replace(m.Groups["v"].Value, "$1") : null;
    }

    private static bool? Flag(string body, string key)
    {
        var m = Regex.Match(body, @"^\s+" + key + @":\s*(true|false)\b", RegexOptions.Multiline,
            Regex.InfiniteMatchTimeout);
        return m.Success ? m.Groups[1].Value == "true" : null;
    }

    private sealed record Row(string Id, string State, string? Source, int Line);
}