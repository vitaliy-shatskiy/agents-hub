using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.TextRefs;

/// <summary>
/// card-links: every [[slug]] in prose becomes an edge to an unresolved card-ref node; cites from a fact,
/// links-to otherwise. The label is no opinion, so one card's |label never relabels the shared node.
/// </summary>
public sealed partial class CardLinkParser : IFileOnlyParser
{
    public string Name => "card-links";

    public bool Accepts(string path)
    {
        return TextRefScan.IsText(path);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var kind = input.Source?.Kind == NodeKinds.Fact ? EdgeKinds.Cites : EdgeKinds.LinksTo;
        return TextRefScan.Collect(TextRefScan.SourceOf(input), kind,
            from l in TextRefScan.ProseLines(input.Text)
            from Match m in Link().Matches(l.Text)
            let slug = m.Groups["slug"].Value
            select (new NodeDraft(new NodeRef(NodeKinds.CardRef, slug), slug, true), l.Line));
    }

    [GeneratedRegex(@"(?<!\\)\[\[(?<slug>[a-z0-9]+(?:-[a-z0-9]+)*)(?:\|[^\]\n]*)?\]\]", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex Link();
}