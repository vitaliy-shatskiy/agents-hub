using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// hook-verbs: each handler whose first parameter has the declared type is a hook-verb node referencing the rpcs it
/// calls. A handler it does not read is listed by the catalog, never skipped silently.
/// </summary>
public sealed class HookVerbsParser(ProjectSetup setup) : IGraphParser
{
    private readonly Regex? _member = setup.Options.HookRunType is { } t ? MemberRegex(t) : null;

    public string Name => "hook-verbs";

    public bool Accepts(string path)
    {
        return _member is not null && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var facts = setup.Catalog.For(ProjectText.RepoOf(input));
        if (_member is null || !facts.IsCode(input.Path))
            return ParseResult.Empty;
        return CliVerbsParser.Collect(input, text, facts, _member, NodeKinds.HookVerb, "hook ");
    }

    /// <summary>A hook verb handler declaration; shared with the catalog's check.</summary>
    internal static Regex MemberRegex(string runType)
    {
        return new Regex(
            @"^([ \t]*)(?:private[ \t]+)?static async Task (\w+)Async\(" +
            Regex.Escape(runType) + @"\b",
            RegexOptions.Multiline,
            Regex.InfiniteMatchTimeout);
    }
}