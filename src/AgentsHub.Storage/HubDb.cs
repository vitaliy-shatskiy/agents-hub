using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SQLitePCL;

namespace AgentsHub.Storage;

public sealed class HubDbOptions
{
    /// <summary>Full path of the hub database file.</summary>
    public string Path { get; set; } = "";
}

public static class HubDb
{
    private const string Pragmas =
        "PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000; PRAGMA cache_size=-8000;";

    /// <summary>
    ///     Opens a pooled connection with the hub pragmas applied. A closed connection goes back to the pool and keeps the
    ///     file open: code that moves, replaces or deletes the file calls <see cref="Release" /> first.
    /// </summary>
    public static SqliteConnection Open(HubDbOptions o, bool readOnly)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(o.Path);
        var connection = new SqliteConnection(ConnectionString(o.Path, readOnly));
        try
        {
            connection.Open();
            // A pooled connection left inside a raw BEGIN would carry its writes and pragmas over.
            if (raw.sqlite3_get_autocommit(connection.Handle) == 0)
            {
                using var rollback = connection.CreateCommand();
                rollback.CommandText = "ROLLBACK";
                rollback.ExecuteNonQuery();
            }

            using var cmd = connection.CreateCommand();
            // Every open, not only a new one: a pooled connection keeps what its last user set (a migration turns foreign_keys off).
            // journal_mode is a property of the file; a read-only connection cannot set it.
            cmd.CommandText = readOnly ? Pragmas : "PRAGMA journal_mode=WAL; " + Pragmas;
            cmd.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Lets go of <paramref name="o" />'s file: idle pooled connections of both modes are closed, one in use closes when
    ///     disposed. Call it after the last use and before the file is moved, replaced or deleted.
    /// </summary>
    public static void Release(HubDbOptions o)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(o.Path);
        foreach (var readOnly in (bool[])[false, true])
        {
            // Never opened: it only names the pool of this connection string.
            using var c = new SqliteConnection(ConnectionString(o.Path, readOnly));
            SqliteConnection.ClearPool(c);
        }
    }

    private static string ConnectionString(string path, bool readOnly)
    {
        return new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            // Pooled: a new connection reads the schema on its first statement, which costs real time per read.
            Pooling = true
        }.ToString();
    }

    /// <summary>
    ///     Applies the Storage migrations, then each module context's migrations in order, each followed by
    ///     <see cref="LogSchemaSync" /> (a logged row a migration reshaped gets its log row), then
    ///     <paramref name="ensureDerived" />
    ///     (objects outside the EF model, such as FTS tables and their sync triggers, which a table rebuild drops silently).
    /// </summary>
    /// <param name="missingDerived">The derived objects still absent after <paramref name="ensureDerived" />; any fails the start.</param>
    /// <exception cref="InvalidOperationException">A derived object is missing after <paramref name="ensureDerived" /> ran.</exception>
    public static async Task MigrateAsync(HubDbOptions o, IEnumerable<Func<SqliteConnection, DbContext>> contexts,
        Func<SqliteConnection, CancellationToken, Task> ensureDerived,
        Func<SqliteConnection, CancellationToken, Task<IReadOnlyList<string>>> missingDerived, CancellationToken ct)
    {
        using var connection = Open(o, false);
        using (var storage = new StorageDbContext(StorageDbContext.OptionsFor(connection)))
        {
            await storage.Database.MigrateAsync(ct).ConfigureAwait(false);
        }

        foreach (var create in contexts)
        {
            using var module = create(connection);
            await module.Database.MigrateAsync(ct).ConfigureAwait(false);
            // Every start, not only one that migrated: a start stopped between the two catches up.
            await LogSchemaSync.AppendAsync(connection, module.Model, TimeProvider.System, ct).ConfigureAwait(false);
        }

        await ensureDerived(connection, ct).ConfigureAwait(false);
        var missing = await missingDerived(connection, ct).ConfigureAwait(false);
        if (missing.Count > 0)
            throw new InvalidOperationException($"derived objects missing: {string.Join(", ", missing)}");
    }
}