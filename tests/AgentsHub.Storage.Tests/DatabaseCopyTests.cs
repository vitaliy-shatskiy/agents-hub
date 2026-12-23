using Microsoft.Data.Sqlite;

namespace AgentsHub.Storage.Tests;

public sealed class DatabaseCopyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ah-copy-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_dir);
    }

    [Fact]
    public void OpenReadOnly_Write_RefusedAndTheFileUnchanged()
    {
        var copy = NewCopy("ro.db");
        var bytes = File.ReadAllBytes(copy);

        using (var connection = DatabaseCopy.OpenReadOnly(copy))
        {
            Assert.Equal(1L, Scalar(connection, "select count(*) from t"));
            var refused = Assert.Throws<SqliteException>(() => Scalar(connection, "insert into t values (2)"));
            Assert.Equal(8, refused.SqliteErrorCode); // SQLITE_READONLY
        }

        Assert.Equal(bytes, File.ReadAllBytes(copy));
        Assert.False(File.Exists(copy + "-wal"), "a read-only open writes no -wal");
    }

    [Fact]
    public void OpenReadOnly_Disposed_NoHandleKeepsTheFile()
    {
        var copy = NewCopy("pool.db");

        using (var connection = DatabaseCopy.OpenReadOnly(copy))
            Assert.Equal(1L, Scalar(connection, "select count(*) from t"));
        File.Delete(copy);

        Assert.False(File.Exists(copy), "a pooled connection would keep the file open and the delete would fail");
    }

    [Fact]
    public void OpenReadOnlyAndOpenProbe_MissingFile_ThrowAndCreateNothing()
    {
        var missing = Path.Combine(_dir, "missing.db");

        Assert.Throws<SqliteException>(() => DatabaseCopy.OpenReadOnly(missing));
        Assert.Throws<SqliteException>(() => DatabaseCopy.OpenProbe(missing));

        Assert.False(File.Exists(missing), "an open never creates the file");
    }

    [Fact]
    public void OpenProbe_Disposed_WritableAndNoHandleKeepsTheFile()
    {
        var copy = NewCopy("probe.db");

        using (var connection = DatabaseCopy.OpenProbe(copy))
            Assert.Equal(0L, Scalar(connection, "pragma user_version"));
        File.Delete(copy);

        Assert.False(File.Exists(copy));
    }

    private string NewCopy(string leaf)
    {
        var path = Path.Combine(_dir, leaf);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            connection.Open();
            Scalar(connection, "create table t (id integer primary key); insert into t values (1)");
        }

        return path;
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
