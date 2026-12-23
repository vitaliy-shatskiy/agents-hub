using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// skills: a SKILL.md implements its skill node (front matter name, else folder) and names what its text states.
/// An unclosed front matter throws FormatException.
/// </summary>
public sealed class SkillsParser(HarnessSetup setup) : IGraphParser
{
    public string Name => "skills";

    public bool Accepts(string path)
    {
        return string.Equals(HarnessText.FileNameOf(path), "SKILL.md", StringComparison.Ordinal)
               && setup.Options.SkillRoots?.Any(r => HarnessText.IsDirectChildOf(HarnessText.DirectoryOf(path), r)) ==
               true;
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var fm = HarnessText.FrontMatter(text, input.Path);
        var name = fm.TryGetValue("name", out var n) && n.Length > 0
            ? n
            : HarnessText.FileNameOf(HarnessText.DirectoryOf(input.Path));
        var skill = new NodeDraft(new NodeRef(NodeKinds.Skill, name), name);
        return HarnessText.Collect(
            new[] { (HarnessText.FileOf(input), skill, EdgeKinds.Implements, (int?)1) }
                .Concat(HarnessText.MarkdownRefs(text, input.Path, setup)
                    .Select(r => (skill.Ref, r.Node, r.Kind, r.Line))));
    }
}