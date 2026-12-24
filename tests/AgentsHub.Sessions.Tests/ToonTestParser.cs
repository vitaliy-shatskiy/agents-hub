using System.Text;

namespace AgentsHub.Sessions.Tests;

public static class ToonTestParser
{
    public static IReadOnlyList<string> SplitRow(string row)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var i = 0;
        while (i < row.Length)
        {
            var c = row[i];
            if (quoted && c == '\\' && i + 1 < row.Length)
            {
                cell.Append(c).Append(row[i + 1]);
                i += 2;
                continue;
            }

            if (c == ',' && !quoted)
            {
                cells.Add(cell.ToString());
                cell.Clear();
                i++;
                continue;
            }

            if (c == '"')
                quoted = !quoted;
            cell.Append(c);
            i++;
        }

        cells.Add(cell.ToString());
        return cells;
    }

    public static string Unquote(string cell)
    {
        if (cell.Length < 2 || cell[0] != '"')
            return cell;
        var s = new StringBuilder();
        var i = 1;
        while (i < cell.Length - 1)
        {
            if (cell[i] != '\\')
            {
                s.Append(cell[i]);
                i++;
                continue;
            }

            var e = cell[i + 1];
            if (e == 'u')
            {
                s.Append((char)Convert.ToInt32(cell.Substring(i + 2, 4), 16));
                i += 6;
                continue;
            }

            s.Append(e switch
            {
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                _ => e
            });
            i += 2;
        }

        return s.ToString();
    }
}
