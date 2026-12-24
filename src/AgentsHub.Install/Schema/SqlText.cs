using System.Text;

namespace AgentsHub.Install.Schema;

/// <summary>The lexical reading of SQL text the schema check needs.</summary>
public static class SqlText
{
    /// <summary>An unclosed quote or comment runs to the end; a doubled quote reads as two adjacent parts.</summary>
    public static IReadOnlyList<SqlSegment> Segments(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var segments = new List<SqlSegment>();
        int n = sql.Length, i = 0, code = 0;
        while (i < n)
        {
            if (Quoted(sql, i) is not var (kind, end))
            {
                i++;
                continue;
            }

            if (end < 0)
                end = n - 1;
            if (i > code)
                segments.Add(new SqlSegment(SqlSegmentKind.Code, code, i - code));
            segments.Add(new SqlSegment(kind, i, end - i + 1));
            i = end + 1;
            code = i;
        }

        if (code < n)
            segments.Add(new SqlSegment(SqlSegmentKind.Code, code, n - code));
        return segments;
    }

    /// <summary>
    ///     Masks quoted parts with '_' (quotes kept) and comments with spaces, same length: a keyword, comma or parenthesis
    ///     found in the result is SQL's own, at its index in the input.
    /// </summary>
    public static string Mask(string sql)
    {
        var chars = sql.ToCharArray();
        foreach (var s in Segments(sql))
        {
            if (s.Kind == SqlSegmentKind.Code)
                continue;
            var last = s.Start + s.Length - 1;
            var closing = chars[s.Start] == '[' ? ']' : chars[s.Start];
            for (var i = s.Start; i <= last; i++)
            {
                if (s.Kind == SqlSegmentKind.Comment)
                    chars[i] = ' ';
                else if (i != s.Start && !(i == last && s.Length > 1 && chars[i] == closing))
                    chars[i] = '_';
            }
        }

        return new string(chars);
    }

    /// <summary>Masks everything inside parentheses too, the outermost parentheses kept.</summary>
    public static string TopLevel(string masked)
    {
        ArgumentNullException.ThrowIfNull(masked);
        var chars = masked.ToCharArray();
        var depth = 0;
        for (var i = 0; i < chars.Length; i++)
        {
            switch (chars[i])
            {
                case '(' when depth++ > 0:
                case ')' when --depth > 0:
                    chars[i] = '_';
                    break;
                case '(' or ')':
                    break;
                default:
                    if (depth > 0)
                        chars[i] = '_';
                    break;
            }
        }

        return new string(chars);
    }

    /// <summary>-1 when not closed.</summary>
    public static int ClosingParen(string masked, int open)
    {
        ArgumentNullException.ThrowIfNull(masked);
        var depth = 0;
        for (var i = open; i < masked.Length; i++)
        {
            if (masked[i] == '(')
                depth++;
            else if (masked[i] == ')' && --depth == 0)
                return i;
        }

        return -1;
    }

    /// <summary>
    ///     One line: whitespace and comments collapse, identifier quotes are dropped, a string literal stays character for
    ///     character.
    /// </summary>
    public static string Format(string sql)
    {
        var output = new StringBuilder();
        var run = new StringBuilder();
        foreach (var s in Segments(sql))
        {
            var text = sql.Substring(s.Start, s.Length);
            switch (s.Kind)
            {
                case SqlSegmentKind.Code:
                    run.Append(text);
                    break;
                case SqlSegmentKind.Comment:
                    run.Append(' ');
                    break;
                case SqlSegmentKind.Literal:
                    Flush(output, run).Append(text);
                    break;
                case SqlSegmentKind.Name:
                    Flush(output, run).Append(Unquoted(text));
                    break;
                default:
                    throw new InvalidOperationException($"no format for a {s.Kind} part");
            }
        }

        return Flush(output, run).ToString().Trim();
    }

    // End is the index of the part's last character, -1 when it runs to the end
    private static (SqlSegmentKind Kind, int End)? Quoted(string sql, int i)
    {
        var c = sql[i];
        var next = i + 1 < sql.Length ? sql[i + 1] : '\0';
        return c switch
        {
            '\'' => (SqlSegmentKind.Literal, sql.IndexOf('\'', i + 1, StringComparison.Ordinal)),
            '"' or '`' => (SqlSegmentKind.Name, sql.IndexOf(c, i + 1, StringComparison.Ordinal)),
            '[' => (SqlSegmentKind.Name, sql.IndexOf(']', i + 1, StringComparison.Ordinal)),
            '-' when next == '-' => (SqlSegmentKind.Comment, sql.IndexOf('\n', i + 2, StringComparison.Ordinal)),
            '/' when next == '*' => (SqlSegmentKind.Comment, BlockEnd(sql, i)),
            _ => null,
        };
    }

    private static int BlockEnd(string sql, int i)
    {
        var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
        return end < 0 ? end : end + 1;
    }

    private static string Unquoted(string text)
    {
        var closing = text[0] == '[' ? ']' : text[0];
        return text.Length >= 2 && text[^1] == closing ? text[1..^1] : text[1..];
    }

    private static StringBuilder Flush(StringBuilder output, StringBuilder run)
    {
        output.Append(SchemaPatterns.Compact(run.ToString()));
        run.Clear();
        return output;
    }
}
