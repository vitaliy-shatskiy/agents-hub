using System.Text.RegularExpressions;

namespace AgentsHub.Memory.Cards;

/// <summary>Reads and writes a directory's <c>MEMORY.md</c> (D93). An entry names a card by a relative <c>.md</c> path, never a URL.</summary>
/// <remarks>Every unchanged line is rendered as <c>Raw</c>: the hub never rewrites a line it did not change.</remarks>
public sealed partial class MemoryIndexFormat : IMemoryIndexFormat
{
    private const string EntryPattern =
        @"\[[^\[\]]*[^\[\]\s][^\[\]]*\]\((?![A-Za-z][A-Za-z0-9+.-]*:)(?![/\\])[^)\s:#]+\.[mM][dD](?:#[^)\s]*)?\)";

    private const string Joined = EntryPattern + @"(?:\s*(?:,|·|/)\s*" + EntryPattern + @")*";

    public IndexDocument Parse(CardSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var hasBom = source.HasBom;
        var text = source.Text;
        if (!hasBom && text.StartsWith('﻿', StringComparison.Ordinal))
            (hasBom, text) = (true, text[1..]);
        var (lines, ending, endsWithNewline) = CardParser.SplitLines(text);
        var parsed = new List<IndexLineModel>();
        string? fence = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var raw = lines[i];
            if (Fence().Match(raw) is { Success: true } f)
            {
                var mark = f.Groups[1].Value;
                if (fence is null)
                    fence = mark;
                else if (mark[0] == fence[0] && mark.Length >= fence.Length && raw.Trim().All(c => c == fence[0]))
                    fence = null;
                parsed.Add(new IndexLineModel(i + 1, raw, [], null));
                continue;
            }

            var m = fence is null ? Line().Match(raw) : Match.Empty;
            if (!m.Success)
            {
                parsed.Add(new IndexLineModel(i + 1, raw, [], null));
                continue;
            }

            var hook = m.Groups["hook"].Success && m.Groups["hook"].Length > 0 ? m.Groups["hook"].Value : null;
            // a parenthesised group of entries in the hook ("— hook ([on demand](b.md))") indexes its cards too; the hook keeps it
            var inHook = HookGroup().Matches(CodeSpan().Replace(hook ?? "", " ")).Select(g => g.Groups["group"].Value);
            var entries = new[] { m.Groups["entries"].Value }.Concat(inHook).SelectMany(s => Entry().Matches(s))
                .Select(e => new IndexEntry(e.Groups["title"].Value, e.Groups["file"].Value)).ToList();
            parsed.Add(new IndexLineModel(i + 1, raw, entries, hook));
        }

        return new IndexDocument(parsed, ending, hasBom, endsWithNewline);
    }

    public string Render(IndexDocument index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var eol = index.LineEnding == LineEnding.CrLf ? "\r\n" : "\n";
        var body = string.Join(eol, index.Lines.Select(l => l.Raw));
        return (index.HasBom ? RoundTripCheck.Bom : "") +
               (index.EndsWithNewline && index.Lines.Count > 0 ? body + eol : body);
    }

    // after the first entry: a further entry after a separator, or a parenthesised group of entries ("([details](b.md), [x](c.md))")
    [GeneratedRegex(@"^\s*[-*]\s+(?<entries>" + EntryPattern + @"(?:\s*(?:,|·|/)\s*" + EntryPattern + @"|\s*\(\s*" +
                    Joined + @"\s*\))*)"
                    + @"(?:\s*(?:—|–|-|:)\s*(?<hook>.*?))?\s*$")]
    private static partial Regex Line();

    [GeneratedRegex(@"\[(?<title>[^\[\]]+)\]\((?<file>[^)\s#]+)(?:#[^)\s]*)?\)")]
    private static partial Regex Entry();

    [GeneratedRegex(@"\(\s*(?<group>" + Joined + @")\s*\)")]
    private static partial Regex HookGroup();

    /// <summary>
    ///     A code span: a backtick run, then text, then a backtick run of the same length (its links are text, never
    ///     entries).
    /// </summary>
    [GeneratedRegex(@"(?<!`)(`+)(?!`).+?(?<!`)\1(?!`)")]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"^[ \t]*(`{3,}|~{3,})")]
    private static partial Regex Fence();
}