using System.Globalization;
using System.Text;

namespace AgentsHub.Memory.Cards;

/// <summary>Compares a source file with its rendering byte for byte (D92) and reports the first difference.</summary>
/// <remarks>Reasons: <c>bom</c>, <c>line ending</c>, <c>final newline</c>, <c>text</c>.</remarks>
public sealed class RoundTripCheck : IRoundTripCheck
{
    internal const string Bom = "﻿";
    private const int MaxShown = 120;

    public RoundTripResult Compare(string path, string source, bool sourceHasBom, string rendered)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(rendered);
        var expected = (sourceHasBom ? Bom : "") + source;
        if (string.Equals(expected, rendered, StringComparison.Ordinal))
            return new RoundTripResult(path, true, null);
        if (expected.StartsWith(Bom, StringComparison.Ordinal) != rendered.StartsWith(Bom, StringComparison.Ordinal))
            return Differ(path, 1, expected, rendered, "bom");
        var e = Lines(Strip(expected));
        var a = Lines(Strip(rendered));
        for (var i = 0; i < Math.Max(e.Count, a.Count); i++)
        {
            if (i >= e.Count || i >= a.Count)
            {
                var (x, y) = (i < e.Count ? e[i].Whole : "", i < a.Count ? a[i].Whole : "");
                return Differ(path, i + 1, x, y, "text");
            }

            if (e[i] == a[i])
                continue;
            var reason = !string.Equals(e[i].Content, a[i].Content, StringComparison.Ordinal)
                ? "text"
                : i == e.Count - 1 && i == a.Count - 1 && (e[i].Ending.Length == 0 || a[i].Ending.Length == 0)
                    ? "final newline"
                    : "line ending";
            return Differ(path, i + 1, e[i].Whole, a[i].Whole, reason);
        }

        return Differ(path, Math.Max(e.Count, 1), "", "", "text");
    }

    private static string Strip(string s)
    {
        return s.StartsWith(Bom, StringComparison.Ordinal) ? s[1..] : s;
    }

    private static List<Line> Lines(string s)
    {
        var lines = new List<Line>();
        var at = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\n')
                continue;
            var cr = i > at && s[i - 1] == '\r';
            lines.Add(new Line(s[at..(cr ? i - 1 : i)], cr ? "\r\n" : "\n"));
            at = i + 1;
        }

        if (at < s.Length || lines.Count == 0)
            lines.Add(new Line(s[at..], ""));
        return lines;
    }

    private static RoundTripResult Differ(string path, int line, string expected, string actual, string reason)
    {
        return new RoundTripResult(path, false,
            new RoundTripDifference(path, line, Show(expected), Show(actual), reason));
    }

    /// <summary>Escapes line endings, tabs and invisible characters; cut on a character boundary.</summary>
    internal static string Show(string s)
    {
        var b = new StringBuilder();
        foreach (var r in s.EnumerateRunes())
        {
            var shown = r.Value switch
            {
                '\\' => "\\\\",
                '\r' => "\\r",
                '\n' => "\\n",
                '\t' => "\\t",
                _ => Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format
                         or UnicodeCategory.NonSpacingMark
                         or UnicodeCategory.EnclosingMark or UnicodeCategory.LineSeparator
                         or UnicodeCategory.ParagraphSeparator
                         or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                     || (Rune.GetUnicodeCategory(r) == UnicodeCategory.SpaceSeparator && r.Value != ' ')
                    ? r.IsBmp ? $"\\u{r.Value:X4}" : $"\\U{r.Value:X8}"
                    : r.ToString()
            };
            if (b.Length + shown.Length > MaxShown - 3)
                return b.Append("...").ToString();
            b.Append(shown);
        }

        return b.ToString();
    }

    /// <summary>One line: its text and its ending (<c>\n</c>, <c>\r\n</c> or none on the last line); a lone <c>\r</c> is text.</summary>
    private readonly record struct Line(string Content, string Ending)
    {
        public string Whole => Content + Ending;
    }
}

/// <summary>The round trip of a file on disk: decode, parse, cut, render, compare.</summary>
/// <remarks>It proves the cut loses nothing; the flip gate renders from the stored facts instead.</remarks>
public static class CardRoundTrip
{
    /// <summary>
    ///     From the file's bytes: invalid UTF-8 is a difference (reason <c>encoding</c>); the rendering's bytes must equal the
    ///     file's bytes.
    /// </summary>
    public static RoundTripResult Run(string path, ReadOnlySpan<byte> bytes, ICardParser parser, IFactCutter cutter,
        ICardRenderer renderer,
        IRoundTripCheck check)
    {
        if (!CardParser.TryDecode(path, bytes, out var source))
            return new RoundTripResult(path, false, new RoundTripDifference(path, 1, "", "", "encoding"));
        var result = Run(path, source!.Text, source.HasBom, parser, cutter, renderer, check);
        if (!result.Equal)
            return result;
        var rendered =
            Encoding.UTF8.GetBytes(Render(path, source.Text, source.HasBom, parser, cutter, renderer, out _));
        return bytes.SequenceEqual(rendered)
            ? result
            : new RoundTripResult(path, false, new RoundTripDifference(path, 1, "", "", "encoding"));
    }

    /// <summary><paramref name="hasBom"/> says whether decoding removed a BOM; lost lines are a <c>coverage</c> difference.</summary>
    public static RoundTripResult Run(string path, string text, bool hasBom, ICardParser parser, IFactCutter cutter,
        ICardRenderer renderer,
        IRoundTripCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var rendered = Render(path, text, hasBom, parser, cutter, renderer, out var cut);
        if (!cut.Coverage.IsComplete)
        {
            var line = cut.Coverage.LostLines[0];
            var shown = line <= cut.Document.Lines.Count ? RoundTripCheck.Show(cut.Document.Lines[line - 1]) : "";
            return new RoundTripResult(path, false, new RoundTripDifference(path, line, shown, "", "coverage"));
        }

        return check.Compare(path, text, hasBom, rendered);
    }

    private static string Render(string path, string text, bool hasBom, ICardParser parser, IFactCutter cutter,
        ICardRenderer renderer, out CutCard cut)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(cutter);
        ArgumentNullException.ThrowIfNull(renderer);
        cut = cutter.Cut(parser.Parse(new CardSource(path, text, hasBom)));
        return renderer.Render(CardRenderer.From(cut));
    }
}