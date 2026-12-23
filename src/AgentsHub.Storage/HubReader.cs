using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Storage;

/// <summary>
///     Reads on a pooled read-only connection, one read transaction (one snapshot) per call, no tracking. The page cache is
///     freed before the connection returns to the pool, so idle readers hold no memory.
/// </summary>
/// <param name="log">Where a text the store cannot bind whole is reported; none when null.</param>
/// <param name="interceptors">
///     More EF interceptors on every read context (a counter of the rows a read materialises); none when null.
/// </param>
public sealed class HubReader(
    HubDbOptions o,
    ILogger<HubReader>? log = null,
    IReadOnlyList<IInterceptor>? interceptors = null)
{
    private readonly IInterceptor[] _interceptors = [new NulTextInterceptor(log), .. interceptors ?? []];

    /// <remarks><typeparamref name="TCtx" /> needs a public constructor taking <c>DbContextOptions&lt;TCtx&gt;</c>.</remarks>
    [SuppressMessage("Performance", "CA1849",
        Justification = "Microsoft.Data.Sqlite runs its async transaction methods synchronously")]
    public async Task<T> ReadAsync<TCtx, T>(Func<TCtx, CancellationToken, Task<T>> read, CancellationToken ct)
        where TCtx : DbContext
    {
        using var lease = new ReadLease(o);
        using var tx = lease.Connection.BeginTransaction(true);
        var options = new DbContextOptionsBuilder<TCtx>()
            .UseSqlite(lease.Connection)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .AddInterceptors(_interceptors)
            .Options;
        using var db = (TCtx)Activator.CreateInstance(typeof(TCtx), options)!;
        db.Database.UseTransaction(tx);
        return await read(db, ct).ConfigureAwait(false);
    }

    /// <summary>A read of the store's own tables (the change log) on a read-only connection, in one read transaction.</summary>
    [SuppressMessage("Performance", "CA1849",
        Justification = "Microsoft.Data.Sqlite runs its async transaction methods synchronously")]
    public async Task<T> ReadAsync<T>(Func<SqliteConnection, CancellationToken, Task<T>> read, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(read);
        using var lease = new ReadLease(o);
        using var tx = lease.Connection.BeginTransaction(true);
        return await read(lease.Connection, ct).ConfigureAwait(false);
    }

    /// <summary>True when a write with this idempotency key has committed.</summary>
    public async Task<bool> HasIdempotencyKeyAsync(string key, CancellationToken ct)
    {
        using var lease = new ReadLease(o);
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sys_Idempotency WHERE Key = $key";
        cmd.Parameters.AddWithValue("$key", key);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    /// <summary>Frees the connection's page cache, then returns it to the pool. Disposed after the read transaction.</summary>
    private sealed class ReadLease(HubDbOptions o) : IDisposable
    {
        public SqliteConnection Connection { get; } = HubDb.Open(o, true);

        public void Dispose()
        {
            try
            {
                using var cmd = Connection.CreateCommand();
                cmd.CommandText = "PRAGMA shrink_memory";
                cmd.ExecuteNonQuery();
            }
            catch (SqliteException)
            {
                // A connection that cannot run it must not be reused: clear the pool so it closes.
                SqliteConnection.ClearPool(Connection);
            }
            finally
            {
                Connection.Dispose();
            }
        }
    }
}