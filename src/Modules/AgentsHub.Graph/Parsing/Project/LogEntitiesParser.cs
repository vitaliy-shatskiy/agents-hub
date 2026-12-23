using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// log-entities: each class with the declared attribute has its table reference the change-log table. A table that
/// is unknown or ambiguous is an unresolved node, never guessed. Without both declared names nothing is read.
/// </summary>
public sealed class LogEntitiesParser(ProjectSetup setup) : IGraphParser
{
    private readonly Regex? _attribute = setup.Options.LogEntityAttribute is { } a ? AttributeRegex(a) : null;

    public string Name => "log-entities";

    public bool Accepts(string path)
    {
        return _attribute is not null && setup.Options.ChangeLogTable is not null &&
               path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var repo = ProjectText.RepoOf(input);
        var facts = setup.Catalog.For(repo);
        if (_attribute is null || setup.Options.ChangeLogTable is not { } log || !facts.IsCode(input.Path))
            return ParseResult.Empty;
        var logTable = new NodeDraft(new NodeRef(NodeKinds.Table, ProjectText.InRepo(repo, log)),
            facts.TableLabels.GetValueOrDefault(log, log));
        var hits = new List<Hit>();
        var own = new List<NodeDraft>();
        foreach (Match m in _attribute.Matches(ProjectText.Blank(text)))
        {
            var cls = m.Groups["cls"].Value;
            var tables = facts.EntityTables.GetValueOrDefault(cls);
            var from = tables is { Count: 1 }
                ? new NodeDraft(new NodeRef(NodeKinds.Table, ProjectText.InRepo(repo, tables.Single())),
                    facts.TableLabels.GetValueOrDefault(tables.Single(), tables.Single()))
                : new NodeDraft(new NodeRef(NodeKinds.Table, ProjectText.InRepo(repo, "entity:" + cls)),
                    tables is null && facts.UnmappedEntities.TryGetValue(cls, out var named)
                        ? named
                        : $"{cls} (table name not derived: {(tables is null ? "no context maps it" : "mapped to " + string.Join(" and ", tables.Order(StringComparer.Ordinal)))})",
                    true);
            own.Add(from);
            hits.Add(new Hit(from.Ref, logTable, EdgeKinds.References, HarnessText.LineOf(text, m.Index)));
        }

        return Hits.Collect(hits, own);
    }

    /// <summary>The attribute as read on text with strings blanked; shared with the catalog's check.</summary>
    internal static Regex AttributeRegex(string attribute)
    {
        return new Regex(
            @"\[" + Regex.Escape(attribute) +
            @"\(""(?<name>[^""]+)""\)\]\s*(?:\[[^\]]*\]\s*)*(?:(?:public|internal|sealed|partial|abstract)\s+)*(?:class|record)\s+(?<cls>\w+)",
            RegexOptions.None, Regex.InfiniteMatchTimeout);
    }
}