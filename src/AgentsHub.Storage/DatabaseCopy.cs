using Microsoft.Data.Sqlite;

namespace AgentsHub.Storage;

/// <summary>
///     Opens a COPY of a hub database (a backup, the installer's probe or preflight copy) for a reader outside the hub:
///     unpooled, so it can be deleted at once, with no pragmas, migration or journal-mode switch, and a missing file is
///     never created. Never for the live set.
/// </summary>
public static class DatabaseCopy
{
    /// <summary>
    ///     Opens <paramref name="path" /> read-only: every write fails and the file stays byte for byte. A missing or
    ///     unreadable file throws <see cref="SqliteException" />.
    /// </summary>
    public static SqliteConnection OpenReadOnly(string path)
    {
        return Open(path, SqliteOpenMode.ReadOnly);
    }

    /// <summary>
    ///     Opens the caller's own throwaway copy <paramref name="path" /> read-write, so the open applies its -wal. Only for a
    ///     file no one else uses; a missing file throws <see cref="SqliteException" />.
    /// </summary>
    public static SqliteConnection OpenProbe(string path)
    {
        return Open(path, SqliteOpenMode.ReadWrite);
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path), Mode = mode, Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
