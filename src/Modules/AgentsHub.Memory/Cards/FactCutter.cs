using System.Text.RegularExpressions;
using AgentsHub.Memory.Import;

namespace AgentsHub.Memory.Cards;

/// <summary>Cuts a card into facts (D91): a paragraph, list item, table or code block each. Deterministic.</summary>
/// <remarks>
/// A why or how line is a field of the fact before it (inside a list, of the innermost item it is indented under), else a fact of
/// its own. Headings, blank lines, rules and wordless blocks are literals.
/// </remarks>
public sealed partial class FactCutter : IFactCutter
{
    public CutCard Cut(CardDocument document)
    {
        var facts = new List<Draft>();
        var segments = new List<CardSegment>();
        Draft? previous = null; // the fact a why/how line may attach to
        var afterBlank = false; // a blank line stands between previous and this block
        var open = new List<(int Bullet, int Content, Draft Item)>(); // the open list items, outermost first, by column
        foreach (var block in document.Blocks)
        {
            var separated = afterBlank;
            afterBlank = block.Kind == BlockKind.Blank;
            switch (block.Kind)
            {
                case BlockKind.Blank:
                    segments.Add(new CardSegment(SegmentKind.Literal, null, block.Text));
                    break;
                case BlockKind.Heading or BlockKind.Rule:
                    segments.Add(new CardSegment(SegmentKind.Literal, null, block.Text));
                    previous = null;
                    open.Clear();
                    break;
                case BlockKind.Why or BlockKind.HowToApply:
                    var why = block.Kind == BlockKind.Why;
                    var lead = (why ? WhyLead() : HowLead()).Match(block.Text).Groups[1].Value;
                    var body = block.Text[lead.Length..];
                    var target = previous;
                    if (separated && open.Count > 0)
                    {
                        // inside a list, after a blank line, a reason belongs to the innermost open item it is indented under (CommonMark); under none,
                        // it left the list
                        Close(open, Columns(LeadingSpace(lead)));
                        target = open.Count > 0 ? open[^1].Item : null;
                    }

                    if (target is not null && (why ? target.WhyLead is null : target.HowLead is null))
                    {
                        if (why)
                        {
                            target.WhyLead = lead;
                            target.Why = body;
                        }
                        else
                        {
                            target.HowLead = lead;
                            target.How = body;
                        }

                        target.Lines.AddRange(Range(block));
                        segments.Add(new CardSegment(why ? SegmentKind.FactWhy : SegmentKind.FactHow, target.Ordinal,
                            null));
                        previous = target;
                    }
                    else if (IsEmpty(body))
                    {
                        // an orphan reason with nothing after its lead (the instruction is the list below it): no fact, the line
                        // kept as written
                        AddLiteral(segments, block);
                        previous = null;
                    }
                    else
                    {
                        // an orphan reason: a fact of its own, its lead kept as the text's lead so the line comes back as written
                        var orphan = new Draft(facts.Count, block.Kind, lead, "", body, Range(block));
                        facts.Add(orphan);
                        segments.Add(new CardSegment(SegmentKind.FactText, orphan.Ordinal, null));
                        previous = null;
                    }

                    break;
                default:
                    var draft = Text(facts.Count, block);
                    var empty = block.Kind is not (BlockKind.Table or BlockKind.Code) && IsEmpty(draft.Text);
                    if (empty)
                    {
                        AddLiteral(segments, block);
                    }
                    else
                    {
                        facts.Add(draft);
                        segments.Add(new CardSegment(SegmentKind.FactText, draft.Ordinal, null));
                    }

                    previous = empty ? null : draft;
                    // the open list items: an item closes its deeper siblings; any other block closes the items it is not
                    // indented under
                    var at = Columns(LeadingSpace(block.Text));
                    if (block.Kind == BlockKind.ListItem)
                    {
                        open.RemoveAll(o => o.Bullet >= at);
                        if (!empty)
                            open.Add((at, Columns(draft.Lead), draft));
                    }
                    else
                    {
                        Close(open, at);
                    }

                    break;
            }
        }

        var cut = facts.Select(f => f.ToCut()).ToList();
        return new CutCard(document, cut, segments, Coverage.Of(document, cut, segments));
    }

    [GeneratedRegex(@"^([ \t]*(?:[-*+]|\d{1,9}[.)])[ \t]+)")]
    private static partial Regex ListLead();

    [GeneratedRegex(@"^([ \t]*\*\*Why:\*\*[ \t]*)")]
    private static partial Regex WhyLead();

    [GeneratedRegex(@"^([ \t]*\*\*How to apply:\*\*[ \t]*)")]
    private static partial Regex HowLead();

    /// <summary>Closes the open items whose text starts right of <paramref name="column" />: a line there is not inside them.</summary>
    private static void Close(List<(int Bullet, int Content, Draft Item)> open, int column)
    {
        open.RemoveAll(o => o.Content > column);
    }

    private static bool IsEmpty(string text)
    {
        return FactNormalizer.Normalize(text).Length == 0;
    }

    /// <summary>A block that is not a fact, written back line by line as it was.</summary>
    private static void AddLiteral(List<CardSegment> segments, CardBlock block)
    {
        segments.AddRange(block.Text.Split('\n').Select(l => new CardSegment(SegmentKind.Literal, null, l)));
    }

    private static List<int> Range(CardBlock b)
    {
        return Enumerable.Range(b.FirstLine, b.LastLine - b.FirstLine + 1).ToList();
    }

    /// <summary>Tables and code keep their lines raw.</summary>
    private static Draft Text(int ordinal, CardBlock b)
    {
        var lines = b.Text.Split('\n');
        if (b.Kind is BlockKind.Table or BlockKind.Code)
            return new Draft(ordinal, b.Kind, "", "", b.Text, Range(b));
        var lead = b.Kind == BlockKind.ListItem ? ListLead().Match(lines[0]).Groups[1].Value : LeadingSpace(lines[0]);
        var rest = lines.Skip(1).ToList();
        var continuation = rest.Count == 0 ? "" : rest.Select(LeadingSpace).Aggregate(CommonPrefix);
        var text = string.Join('\n',
            new[] { lines[0][lead.Length..] }.Concat(rest.Select(l => l[continuation.Length..])));
        return new Draft(ordinal, b.Kind, lead, continuation, text, Range(b));
    }

    private static string LeadingSpace(string s)
    {
        return s[..(s.Length - s.TrimStart().Length)];
    }

    private static int Columns(string s)
    {
        var width = 0;
        foreach (var c in s)
            width += c == '\t' ? 4 - width % 4 : 1;
        return width;
    }

    private static string CommonPrefix(string a, string b)
    {
        var n = 0;
        while (n < a.Length && n < b.Length && a[n] == b[n])
            n++;
        return a[..n];
    }

    private sealed class Draft(
        int ordinal,
        BlockKind kind,
        string lead,
        string continuation,
        string text,
        List<int> lines)
    {
        public int Ordinal { get; } = ordinal;
        public BlockKind Kind { get; } = kind;
        public string Lead { get; } = lead;
        public string Text { get; } = text;
        public List<int> Lines { get; } = lines;
        public string? Why { get; set; }
        public string? How { get; set; }
        public string? WhyLead { get; set; }
        public string? HowLead { get; set; }

        public CutFact ToCut()
        {
            var textLines = Text.Split('\n').Length;
            var isLong = Kind is BlockKind.Paragraph or BlockKind.ListItem && textLines > 3;
            return new CutFact(Ordinal, Text, Why, How, new FactLayout(Kind, Lead, continuation, WhyLead, HowLead),
                Lines, isLong);
        }
    }
}