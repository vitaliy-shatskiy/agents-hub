using System.Text;
using System.Text.RegularExpressions;

namespace AgentsHub.Memory.Cards;

/// <summary>Parses a card into frontmatter and body blocks (D91). Every line lands in exactly one of them; nothing is dropped.</summary>
public sealed partial class CardParser : ICardParser
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public CardDocument Parse(CardSource source)
    {
        // a text that still starts with U+FEFF came without TryDecode: that is the BOM, flagged and not part of the lines (a second
        // BOM after a first one stays in line 1, where the round trip reproduces it)
        var hasBom = source.HasBom;
        var text = source.Text;
        if (!hasBom && text.StartsWith('\uFEFF', StringComparison.Ordinal))
            (hasBom, text) = (true, text[1..]);
        var (lines, ending, endsWithNewline) = SplitLines(text);
        var frontmatter = ReadFrontmatter(lines);
        var start = frontmatter is null ? 0 : frontmatter.LastLine; // 0-based index of the first body line
        return new CardDocument(frontmatter, ReadBlocks(lines, start), lines, ending, hasBom, endsWithNewline);
    }

    [GeneratedRegex(@"^([ \t]*)(`{3,}|~{3,})")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$")]
    private static partial Regex TableSeparator();

    [GeneratedRegex(@"^#{1,6}(\s|$)")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^ {0,3}([-*_])(\s*\1){2,}\s*$")]
    private static partial Regex Rule();

    [GeneratedRegex(@"^([ \t]*)([-*+]|\d{1,9}[.)])([ \t]+)\S")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^[ \t]*\*\*Why:\*\*")]
    private static partial Regex WhyLine();

    [GeneratedRegex(@"^[ \t]*\*\*How to apply:\*\*")]
    private static partial Regex HowLine();

    [GeneratedRegex(@"^(""[^""]*""|'[^']*'|\w[\w.-]*)\s*:(\s.*)?$")]
    private static partial Regex YamlKey();

    /// <summary>Decodes UTF-8; a BOM is flagged, not kept in the text. Invalid bytes give false: replacement characters would silently change the card.</summary>
    public static bool TryDecode(string path, ReadOnlySpan<byte> bytes, out CardSource? source)
    {
        var hasBom = bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]);
        try
        {
            source = new CardSource(path, StrictUtf8.GetString(hasBom ? bytes[3..] : bytes), hasBom);
            return true;
        }
        catch (DecoderFallbackException)
        {
            source = null;
            return false;
        }
    }

    internal static (IReadOnlyList<string> Lines, LineEnding Ending, bool EndsWithNewline) SplitLines(string text)
    {
        var lines = new List<string>();
        int crlf = 0, lf = 0, at = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n')
                continue;
            var cr = i > at && text[i - 1] == '\r';
            if (cr) crlf++;
            else lf++;
            lines.Add(text[at..(cr ? i - 1 : i)]);
            at = i + 1;
        }

        var endsWithNewline = at == text.Length && text.Length > 0;
        if (!endsWithNewline)
            lines.Add(text[at..]);
        var ending = crlf > 0 && lf > 0 ? LineEnding.Mixed : crlf > 0 ? LineEnding.CrLf : LineEnding.Lf;
        return (lines, ending, endsWithNewline);
    }

    /// <summary>
    /// The frontmatter, or null. Every line up to the closing <c>---</c> must look like YAML, else it is all body: a missing closing line
    /// must never swallow body facts.
    /// </summary>
    private static Frontmatter? ReadFrontmatter(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0 || !IsMarker(lines[0]))
            return null;
        var close = -1;
        for (var i = 1; i < lines.Count && close < 0; i++)
            if (IsMarker(lines[i]))
                close = i;
            else if (!LooksLikeYaml(lines[i]))
                return null;
        if (close < 0)
            return null;
        string? name = null, description = null, type = null, topType = null;
        var hasMetadataType = false;
        var other = new List<string>();
        var path = new List<(int Indent, string Key)>();
        string? lastKey = null;
        var lastIndent = -1;
        for (var i = 1; i < close; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            var indent = Indent(line);
            if (trimmed.Length == 0 || trimmed.StartsWith('#', StringComparison.Ordinal))
                continue;
            var listEntry = trimmed == "-" || trimmed.StartsWith("- ", StringComparison.Ordinal);
            if (listEntry)
            {
                // a list item; a mapping inside it ("- url: x") names a key one level below the list
                trimmed = trimmed[1..].TrimStart();
                indent += line.TrimStart().Length - trimmed.Length;
                if (trimmed.Length == 0 || !YamlKey().IsMatch(trimmed))
                    continue;
            }

            var m = YamlKey().Match(trimmed);
            if (!m.Success)
            {
                // a plain scalar continued on a more-indented line
                if (lastKey is not null && indent > lastIndent)
                    Append(lastKey, trimmed);
                continue;
            }

            while (path.Count > 0 && path[^1].Indent >= indent)
                path.RemoveAt(path.Count - 1);
            var own = Unquote(m.Groups[1].Value);
            var key = string.Join('.', path.Select(p => p.Key).Append(own));
            var raw = m.Groups[2].Value.Trim();
            var value = Unquote(raw);
            if (raw.Length > 0 && raw[0] is '|' or '>')
            {
                // a block scalar: the more-indented lines below are its value, not keys
                var parts = new List<string>();
                while (i + 1 < close && (lines[i + 1].Trim().Length == 0 || Indent(lines[i + 1]) > indent))
                    parts.Add(lines[++i].Trim());
                value = string.Join(raw[0] == '|' ? "\n" : " ", parts).Trim();
            }

            path.Add((indent, own));
            (lastKey, lastIndent) = (null, indent);
            // a key written with a dot ("metadata.type:") is a key of its own, never the nested one
            switch (own.Contains('.', StringComparison.Ordinal) ? "" : key)
            {
                case "name":
                    name = value;
                    lastKey = key;
                    break;
                case "description":
                    description = value;
                    lastKey = key;
                    break;
                case "metadata.type":
                    type = value;
                    hasMetadataType = true;
                    lastKey = key;
                    break;
                // the older top-level key, never a list entry ("- type: x"); any metadata.type, even empty, wins
                case "type" when !listEntry:
                    topType = value;
                    lastKey = key;
                    break;
                case "metadata": break;
                default: other.Add(key); break;
            }
        }

        return new Frontmatter(string.Join('\n', lines.Take(close + 1)), Empty(name), Empty(description),
            hasMetadataType ? Empty(type) : Empty(topType), other,
            1, close + 1);

        void Append(string key, string more)
        {
            switch (key)
            {
                case "name": name = $"{name} {more}"; break;
                case "description": description = $"{description} {more}"; break;
                case "metadata.type": type = $"{type} {more}"; break;
                case "type": topType = $"{topType} {more}"; break;
            }
        }
    }

    private static bool IsMarker(string line)
    {
        return line.TrimEnd(' ', '\t') == "---";
    }

    private static bool LooksLikeYaml(string line)
    {
        var t = line.TrimStart();
        return t.Length == 0 || t[0] == '#' || t == "-" || t.StartsWith("- ", StringComparison.Ordinal) ||
               YamlKey().IsMatch(t)
               || Indent(line) > 0;
    }

    private static int Indent(string line)
    {
        var width = 0;
        foreach (var c in line)
            if (c == ' ') width++;
            else if (c == '\t') width += 4 - width % 4;
            else break;
        return width;
    }

    private static int Columns(string s)
    {
        var width = 0;
        foreach (var c in s)
            width += c == '\t' ? 4 - width % 4 : 1;
        return width;
    }

    private static string? Empty(string? s)
    {
        return string.IsNullOrEmpty(s) ? null : s;
    }

    private static string Unquote(string v)
    {
        return v.Length >= 2 && ((v[0] == '"' && v[^1] == '"') || (v[0] == '\'' && v[^1] == '\'')) ? v[1..^1] : v;
    }

    private static List<CardBlock> ReadBlocks(IReadOnlyList<string> lines, int start)
    {
        var blocks = new List<CardBlock>();
        var listIndents = new List<int>(); // the indentation of each open list level, for depth
        var listTexts = new List<int>(); // the column each open list level's text starts at
        var i = start;
        while (i < lines.Count)
        {
            var line = lines[i];
            var end = i; // inclusive, 0-based
            BlockKind kind;
            var depth = 0;
            if (FenceMark(line) is { } mark)
            {
                kind = BlockKind.Code;
                end = lines.Count - 1;
                for (var j = i + 1; j < lines.Count; j++)
                    if (IsClosingFence(lines[j], mark))
                    {
                        end = j;
                        break;
                    }
            }
            else if (IsTableStart(lines, i))
            {
                kind = BlockKind.Table;
                end = i + 1; // the header and its separator, whatever the separator starts with
                while (end + 1 < lines.Count && lines[end + 1].TrimStart().StartsWith('|', StringComparison.Ordinal))
                    end++;
            }
            else if (line.Trim().Length == 0)
            {
                kind = BlockKind.Blank;
            }
            else if (Heading().IsMatch(line))
            {
                kind = BlockKind.Heading;
            }
            else if (Rule().IsMatch(line))
            {
                kind = BlockKind.Rule;
            }
            else if (WhyLine().IsMatch(line) || HowLine().IsMatch(line))
            {
                kind = WhyLine().IsMatch(line) ? BlockKind.Why : BlockKind.HowToApply;
                // under a list item a "+ " line continues the list; after a blank line, a reason indented under no open item has left the list
                var underItem = blocks.Count > 0 && blocks[^1].Kind == BlockKind.Blank
                    ? listTexts.Any(t => t <= Indent(line))
                    : listIndents.Count > 0;
                while (end + 1 < lines.Count && IsPlainContinuation(lines, end + 1, !underItem))
                    end++;
            }
            else if (ListItem().Match(line) is { Success: true } li)
            {
                kind = BlockKind.ListItem;
                var at = Indent(line);
                while (listIndents.Count > 0 && listIndents[^1] >= at)
                {
                    listIndents.RemoveAt(listIndents.Count - 1);
                    listTexts.RemoveAt(listTexts.Count - 1);
                }

                depth = listIndents.Count;
                listIndents.Add(at);
                var text = Columns(li.Groups[1].Value + li.Groups[2].Value +
                                   li.Groups[3].Value); // the column the item's text starts at
                listTexts.Add(text);
                // a line continues the item whatever its indent (lazy continuation included); a line left of the item's text that
                // opens a block interrupting a paragraph (quote, HTML block, heading indented 1-3 spaces, setext underline) does not
                while (end + 1 < lines.Count && IsPlainContinuation(lines, end + 1, false)
                                             && (Indent(lines[end + 1]) >= text || !InterruptsItem(lines[end + 1])))
                    end++;
            }
            else
            {
                kind = BlockKind.Paragraph;
                while (end + 1 < lines.Count && IsPlainContinuation(lines, end + 1, true))
                    end++;
            }

            if (kind is not (BlockKind.ListItem or BlockKind.Blank or BlockKind.Why or BlockKind.HowToApply))
            {
                listIndents.Clear();
                listTexts.Clear();
            }

            blocks.Add(new CardBlock(kind, i + 1, end + 1, string.Join('\n', lines.Skip(i).Take(end - i + 1)), depth));
            i = end + 1;
        }

        return blocks;
    }

    /// <summary>A line that continues the block before it. Inside a paragraph, a <c>+ </c> line is a wrapped sentence, not a list item.</summary>
    private static bool IsPlainContinuation(IReadOnlyList<string> lines, int i, bool inParagraph)
    {
        var line = lines[i];
        return line.Trim().Length > 0 && FenceMark(line) is null && !IsTableStart(lines, i) &&
               !Heading().IsMatch(line) && !Rule().IsMatch(line)
               && !WhyLine().IsMatch(line) && !HowLine().IsMatch(line)
               && !(ListItem().Match(line) is { Success: true } li && !(inParagraph && li.Groups[2].Value == "+"));
    }

    /// <summary>A block quote, HTML block start, indented heading or setext underline: it may not lazily continue a list item.</summary>
    private static bool InterruptsItem(string line)
    {
        return LazyInterrupt().IsMatch(line);
    }

    [GeneratedRegex(
        @"^ {0,3}(?:>|#{1,6}(?:[ \t]|$)|=+[ \t]*$|-+[ \t]*$|<(?:!--|\?|![A-Za-z]|!\[CDATA\[|(?:script|pre|style|textarea)(?:[ \t>]|$)|/?(?:address|article|aside|base|basefont|blockquote|body|caption|center|col|colgroup|dd|details|dialog|dir|div|dl|dt|fieldset|figcaption|figure|footer|form|frame|frameset|h[1-6]|head|header|hr|html|iframe|legend|li|link|main|menu|menuitem|nav|noframes|ol|optgroup|option|p|param|search|section|summary|table|tbody|td|tfoot|th|thead|title|tr|track|ul)(?:[ \t]|/?>|$)))",
        RegexOptions.IgnoreCase)]
    private static partial Regex LazyInterrupt();

    /// <summary>
    ///     The fence characters when <paramref name="line" /> opens a fenced code block; a backtick fence's info string holds
    ///     no
    ///     backtick (CommonMark), so <c>```x``` text</c> is inline code, not a fence.
    /// </summary>
    private static string? FenceMark(string line)
    {
        var f = Fence().Match(line);
        if (!f.Success)
            return null;
        var mark = f.Groups[2].Value;
        return mark[0] == '`' && line[(f.Index + f.Length)..].Contains('`', StringComparison.Ordinal) ? null : mark;
    }

    private static bool IsTableStart(IReadOnlyList<string> lines, int i)
    {
        return lines[i].TrimStart().StartsWith('|', StringComparison.Ordinal) && i + 1 < lines.Count &&
               lines[i + 1].Contains('|', StringComparison.Ordinal)
               && TableSeparator().IsMatch(lines[i + 1]);
    }

    private static bool IsClosingFence(string line, string mark)
    {
        var t = line.Trim();
        return t.Length >= mark.Length && t.All(c => c == mark[0]);
    }
}