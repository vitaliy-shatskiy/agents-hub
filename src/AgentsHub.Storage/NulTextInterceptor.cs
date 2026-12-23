using System.Data.Common;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Storage;

/// <summary>
///     SQLitePCLRaw binds a string by length only up to 512 UTF-8 bytes; a longer one goes as NUL-terminated UTF-8, so a
///     raw NUL silently cuts the stored text. Before an EF command runs, a string parameter holding a NUL is bound as its
///     UTF-8 bytes and every use of it (outside literals, quoted names and comments) becomes <c>CAST(name AS TEXT)</c>, so
///     SQLite stores the whole text as text. A parameter with no use found is left as it is and logged once.
/// </summary>
internal sealed partial class NulTextInterceptor(ILogger? log) : DbCommandInterceptor
{
    private int _warned;

    /// <summary>Rewrites <paramref name="command" /> in place; true when a parameter was rebound.</summary>
    internal bool Rebind(DbCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var changed = false;
        foreach (var p in command.Parameters.OfType<SqliteParameter>())
        {
            if (p.Value is not string s || !s.Contains('\0', StringComparison.Ordinal))
                continue;
            var sql = Wrap(command.CommandText, p.ParameterName, out var uses);
            if (uses == 0)
            {
                if (log is not null && Interlocked.Exchange(ref _warned, 1) == 0)
                    NoUse(log, p.ParameterName);
                continue;
            }

            command.CommandText = sql;
            p.Value = Encoding.UTF8.GetBytes(s);
            p.SqliteType = SqliteType.Blob;
            // A size set for the string counts characters; on bytes it would cut the blob.
            p.Size = -1;
            changed = true;
        }

        return changed;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message =
        "A text parameter {Name} holds a NUL but the command never uses it by that name: "
        + "bound as it is, so SQLite may keep only the text before the NUL")]
    static partial void NoUse(ILogger log, string name);

    /// <summary>
    ///     <paramref name="sql" /> with every use of the parameter <paramref name="name" /> wrapped in
    ///     <c>CAST(... AS TEXT)</c>: the name with its sigil as a whole token (<c>@p1</c> is not part of <c>@p10</c>), outside
    ///     quoted strings, quoted names and comments.
    /// </summary>
    internal static string Wrap(string sql, string name, out int uses)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var sigiled = IsSigil(name[0]);
        var bare = sigiled ? name[1..] : name;
        var b = new StringBuilder(sql.Length + 16);
        uses = 0;
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            var next = i + 1 < sql.Length ? sql[i + 1] : '\0';
            int end;
            if (c is '\'' or '"' or '`')
            {
                end = Quoted(sql, i, c);
            }
            else if (c == '[')
            {
                end = Until(sql, i + 1, "]");
            }
            else if (c == '-' && next == '-')
            {
                end = Until(sql, i + 2, "\n");
            }
            else if (c == '/' && next == '*')
            {
                end = Until(sql, i + 2, "*/");
            }
            else if (IsSigil(c) && (i == 0 || !(IsWord(sql[i - 1]) || IsSigil(sql[i - 1]))))
            {
                end = i + 1;
                while (end < sql.Length && IsWord(sql[end]))
                    end++;
                var token = sql[i..end];
                if (end > i + 1 && (sigiled ? token == name : token.AsSpan(1).SequenceEqual(bare)))
                {
                    b.Append("CAST(").Append(token).Append(" AS TEXT)");
                    uses++;
                    i = end;
                    continue;
                }
            }
            else
            {
                end = i + 1;
            }

            b.Append(sql, i, end - i);
            i = end;
        }

        return b.ToString();
    }

    private static bool IsSigil(char c)
    {
        return c is '@' or ':' or '$';
    }

    private static bool IsWord(char c)
    {
        return char.IsLetterOrDigit(c) || c == '_';
    }

    /// <summary>The end of a quoted run opened at <paramref name="at" />; a doubled quote is part of it; unclosed runs to the end.</summary>
    private static int Quoted(string sql, int at, char quote)
    {
        var i = at + 1;
        while (i < sql.Length)
        {
            if (sql[i] == quote)
            {
                if (i + 1 < sql.Length && sql[i + 1] == quote)
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        return sql.Length;
    }

    /// <summary>The index just past <paramref name="close" /> from <paramref name="from" /> on, or the end.</summary>
    private static int Until(string sql, int from, string close)
    {
        var k = sql.IndexOf(close, from, StringComparison.Ordinal);
        return k < 0 ? sql.Length : k + close.Length;
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Rebind(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Rebind(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData,
        InterceptionResult<int> result)
    {
        Rebind(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Rebind(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result)
    {
        Rebind(command);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Rebind(command);
        return ValueTask.FromResult(result);
    }
}