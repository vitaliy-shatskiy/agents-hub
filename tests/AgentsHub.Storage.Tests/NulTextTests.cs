using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Storage.Tests;

/// <summary>SQLitePCLRaw binds a string by its length only up to 512 UTF-8 bytes and a longer one as NUL-terminated, so a raw NUL would cut the stored text without an error.</summary>
public class NulTextTests
{
    private const string Tail = "the part after the NUL";

    public static TheoryData<string, string> Texts => new()
    {
        { "short", "a\0b" },
        { "long, the NUL early", "x \0 " + new string('a', 600) + Tail },
        { "long, the NUL late", new string('a', 600) + "\0" + Tail },
        // 405 two-byte characters: 406 characters, 812 bytes with the tail - over the limit in bytes
        { "non-ASCII, over 512 bytes", new string('é', 405) + "\0" + Tail }
    };

    private static long Bytes(string s)
    {
        return Encoding.UTF8.GetByteCount(s);
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public async Task TextWithANul_IsStoredWholeAsText_OnInsertUpdateAndLookup(string kind, string text)
    {
        _ = kind;
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var (first, second) = (text, text + " edited");
        var id = await db.Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
        {
            var item = new TestItem { Name = first };
            s.Db<TestEntityContext>().Items.Add(item);
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return item.Id;
        }, ct);
        Assert.Equal(Bytes(first), await db.ScalarAsync("SELECT length(cast(Name as blob)) FROM test_Item"));

        await db.Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
        {
            var item = await s.Db<TestEntityContext>().Items.SingleAsync(x => x.Name == first, c);
            item.Name = second;
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return 0;
        }, ct);

        Assert.Equal(Bytes(second), await db.ScalarAsync("SELECT length(cast(Name as blob)) FROM test_Item"));
        Assert.Equal(1, await db.ScalarAsync("SELECT count(*) FROM test_Item WHERE typeof(Name) = 'text'"));
        Assert.Equal(second,
            await db.Reader.ReadAsync<TestEntityContext, string>(
                (x, c) => x.Items.Where(i => i.Id == id).Select(i => i.Name).SingleAsync(c), ct));
        Assert.Equal(id,
            await db.Reader.ReadAsync<TestEntityContext, long>(
                (x, c) => x.Items.Where(i => i.Name == second).Select(i => i.Id).SingleAsync(c), ct));
    }

    [Theory]
    [InlineData("SET a = @p1, b = @p10, c = x@p1, d = @@p1", "@p1",
        "SET a = CAST(@p1 AS TEXT), b = @p10, c = x@p1, d = @@p1", 1)]
    [InlineData("WHERE d = @p1;", "@p1", "WHERE d = CAST(@p1 AS TEXT);", 1)]
    [InlineData("VALUES ('@p1', @p1)", "@p1", "VALUES ('@p1', CAST(@p1 AS TEXT))", 1)]
    [InlineData("VALUES ('it''s @p1', @p1)", "@p1", "VALUES ('it''s @p1', CAST(@p1 AS TEXT))", 1)]
    [InlineData("SELECT \"@p1\" FROM t WHERE a = @p1", "@p1", "SELECT \"@p1\" FROM t WHERE a = CAST(@p1 AS TEXT)", 1)]
    [InlineData("SELECT 1 -- @p1\nWHERE a = @p1", "@p1", "SELECT 1 -- @p1\nWHERE a = CAST(@p1 AS TEXT)", 1)]
    [InlineData("SELECT /* @p1 */ @p1", "@p1", "SELECT /* @p1 */ CAST(@p1 AS TEXT)", 1)]
    [InlineData("VALUES ($v, :v, @v)", "$v", "VALUES (CAST($v AS TEXT), :v, @v)", 1)]
    [InlineData("VALUES ($v, :v, @v, @vx)", "v", "VALUES (CAST($v AS TEXT), CAST(:v AS TEXT), CAST(@v AS TEXT), @vx)",
        3)]
    [InlineData("VALUES ('@p1') /* @p1", "@p1", "VALUES ('@p1') /* @p1", 0)]
    public void Wrap_RewritesUsesOutsideLiteralsAndComments(string sql, string name, string expected, int uses)
    {
        Assert.Equal(expected, NulTextInterceptor.Wrap(sql, name, out var found));
        Assert.Equal(uses, found);
    }

    [Fact]
    public void Rebind_OnlyTheNulParameter_AndNeverOneTheCommandDoesNotUse()
    {
        var log = new ListLogger();
        var nul = new NulTextInterceptor(log);
        using var cmd = new SqliteCommand("UPDATE t SET a = @p1, b = @p10");
        cmd.Parameters.AddWithValue("@p1", "x\0y");
        cmd.Parameters.AddWithValue("@p10", "plain");
        cmd.Parameters.AddWithValue("unused", "u\0v");

        Assert.True(nul.Rebind(cmd));

        Assert.Equal("UPDATE t SET a = CAST(@p1 AS TEXT), b = @p10", cmd.CommandText);
        Assert.Equal("x\0y"u8.ToArray(), cmd.Parameters["@p1"].Value);
        Assert.Equal("plain", cmd.Parameters["@p10"].Value);
        // no use found: left a string, never a blob in a text column, and logged once
        Assert.Equal("u\0v", cmd.Parameters["unused"].Value);
        Assert.False(nul.Rebind(cmd));
        Assert.Single(log.Lines);
        Assert.Contains("unused", log.Lines[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ReaderExecuting")]
    [InlineData("ReaderExecutingAsync")]
    [InlineData("NonQueryExecuting")]
    [InlineData("NonQueryExecutingAsync")]
    [InlineData("ScalarExecuting")]
    [InlineData("ScalarExecutingAsync")]
    public async Task EveryHook_RebindsBeforeTheCommandRuns(string hook)
    {
        await using var c = new SqliteConnection("Data Source=:memory:");
        c.Open();
        using (var create = c.CreateCommand())
        {
            create.CommandText = "CREATE TABLE t (v TEXT)";
            create.ExecuteNonQuery();
        }

        var text = new string('é', 405) + "\0" + Tail;
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO t VALUES (:v)";
        // a size in characters, as a caller may set it: the bytes are still bound whole
        cmd.Parameters.Add(new SqliteParameter("v", text) { Size = text.Length });
        var nul = new NulTextInterceptor(null);
        var ct = TestContext.Current.CancellationToken;
        _ = hook switch
        {
            "ReaderExecuting" => nul.ReaderExecuting(cmd, null!, default),
            "ReaderExecutingAsync" => await nul.ReaderExecutingAsync(cmd, null!, default, ct),
            "NonQueryExecuting" => nul.NonQueryExecuting(cmd, null!, default),
            "NonQueryExecutingAsync" => await nul.NonQueryExecutingAsync(cmd, null!, default, ct),
            "ScalarExecuting" => nul.ScalarExecuting(cmd, null!, default),
            "ScalarExecutingAsync" => (object)await nul.ScalarExecutingAsync(cmd, null!, default, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(hook))
        };
        cmd.ExecuteNonQuery();
        using var check = c.CreateCommand();
        check.CommandText = "SELECT length(cast(v as blob)) || ':' || typeof(v) FROM t";
        Assert.Equal($"{Bytes(text)}:text", check.ExecuteScalar());
    }

    private sealed class ListLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Lines.Add(formatter(state, exception));
        }
    }
}