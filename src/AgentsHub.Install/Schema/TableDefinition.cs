using System.Globalization;
using System.Text.RegularExpressions;

namespace AgentsHub.Install.Schema;

/// <summary>
///     What a CREATE TABLE text holds beyond PRAGMA table_xinfo and foreign_key_list: table constraints, column CHECKs,
///     the options after the column list and each column's extras, all in <see cref="SqlText.Format" /> form.
/// </summary>
/// <param name="Constraints">In text order.</param>
/// <param name="Columns">Keyed case-insensitively, as SQLite does.</param>
/// <param name="Options">What follows the column list.</param>
public sealed record TableDefinition(IReadOnlyList<string> Constraints, IReadOnlyDictionary<string, ColumnExtras> Columns, string Options)
{
    /// <summary>A text without a closed column list is one "definition:" constraint.</summary>
    public static TableDefinition Parse(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var constraints = new List<string>();
        var columns = new Dictionary<string, ColumnExtras>(StringComparer.OrdinalIgnoreCase);
        var masked = SqlText.Mask(sql);
        var open = masked.IndexOf('(', StringComparison.Ordinal);
        var close = open >= 0 ? SqlText.ClosingParen(masked, open) : -1;
        if (close < 0)
            return new TableDefinition([$"definition: {SqlText.Format(sql)}"], columns, "");

        var depth = 0;
        var start = open + 1;
        for (var i = open + 1; i <= close; i++)
        {
            var c = masked[i];
            if (c == '(')
                depth++;
            else if (c == ')' && depth > 0)
                depth--;
            else if ((c == ',' && depth == 0) || i == close)
            {
                Piece(sql[start..i], masked[start..i], constraints, columns);
                start = i + 1;
            }
        }

        return new TableDefinition(constraints, columns, SqlText.Format(sql[(close + 1)..]));
    }

    private static void Piece(string text, string mask, List<string> constraints, Dictionary<string, ColumnExtras> columns)
    {
        if (SchemaPatterns.TableConstraint().IsMatch(mask))
        {
            constraints.Add(SqlText.Format(text));
            return;
        }

        var top = SqlText.TopLevel(mask);
        var lead = mask.Length - mask.TrimStart().Length;
        var token = SchemaPatterns.ColumnName().Match(mask[lead..]).Value;
        if (token.Length == 0)
            return;
        var column = text.Substring(lead, token.Length).Trim('"', '`', '[', ']');
        foreach (Match check in SchemaPatterns.Check().Matches(top))
        {
            var end = ClosingOrEnd(mask, check.Index + check.Length - 1);
            constraints.Add($"check on {column}: {SqlText.Format(text.Substring(check.Index, end - check.Index + 1))}");
        }

        var collate = SchemaPatterns.Collate().Match(top);
        var references = SchemaPatterns.References().Match(top);
        columns[column] = new ColumnExtras(
            collate.Success ? SqlText.Format(text.Substring(collate.Groups["name"].Index, collate.Groups["name"].Length)) : "",
            SchemaPatterns.Autoincrement().IsMatch(top).ToString(CultureInfo.InvariantCulture),
            Generated(text, mask, top),
            string.Join("; ", SchemaPatterns.OnConflict().Matches(top).Select(m => SqlText.Format(m.Value))),
            references.Success ? SqlText.Format(text[references.Index..]) : "");
    }

    private static string Generated(string text, string mask, string top)
    {
        var generated = SchemaPatterns.GeneratedAs().Match(top);
        if (!generated.Success)
            return "";
        var from = generated.Index + generated.Length - 1;
        var end = ClosingOrEnd(mask, from);
        var kind = SchemaPatterns.Stored().IsMatch(top[(end + 1)..]) ? "stored" : "virtual";
        return $"{kind} {SqlText.Format(text.Substring(from, end - from + 1))}";
    }

    private static int ClosingOrEnd(string mask, int open)
    {
        var end = SqlText.ClosingParen(mask, open);
        return end < 0 ? mask.Length - 1 : end;
    }
}
