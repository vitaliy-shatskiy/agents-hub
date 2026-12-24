using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Storage;

/// <summary>
///     The only write path: one connection, one queue, one drain loop; each submitted work item runs in its own
///     <c>BEGIN IMMEDIATE</c> transaction together with its change-log rows.
/// </summary>
public sealed partial class HubWriter : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HubDbOptions _db;
    private readonly Task _drain;
    private readonly ConcurrentDictionary<Type, Func<WriteScope, DbContext>> _factories = new();
    private readonly ILogger? _log;
    private readonly NulTextInterceptor _nulText;

    private readonly Channel<Func<Task>> _queue =
        Channel.CreateBounded<Func<Task>>(new BoundedChannelOptions(1024) { SingleReader = true });

    private readonly TimeProvider _time;

    /// <param name="log">Where a text the store cannot bind whole is reported; none when null.</param>
    public HubWriter(HubDbOptions o, TimeProvider time, ILogger<HubWriter>? log = null)
    {
        _connection = HubDb.Open(o, false);
        _db = o;
        _nulText = new NulTextInterceptor(log);
        _log = log;
        _time = time;
        _drain = Task.Factory.StartNew(DrainAsync, CancellationToken.None, TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();
    }

    /// <summary>Stops accepting work, finishes what is queued, closes the connection.</summary>
    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        await _drain.ConfigureAwait(false);
        await _connection.DisposeAsync().ConfigureAwait(false);
        // Readers' pooled connections too, so the file can be moved or deleted.
        HubDb.Release(_db);
    }

    /// <summary>
    ///     Raised on the drain loop after a commit that wrote log rows, with the last <c>log_Change.Seq</c>. A handler runs
    ///     inside the writer's loop, so it must not block; one that throws is logged and fails neither the write nor the other
    ///     handlers.
    /// </summary>
    [SuppressMessage("Design", "CA1003",
        Justification = "the writer's own loop hands a Seq to queues: no sender, no EventArgs to allocate per commit")]
    public event Action<long>? Committed;

    public void Register<TCtx>(Func<DbContextOptions<TCtx>, TCtx> create) where TCtx : DbContext
    {
        _factories[typeof(TCtx)] = scope => create(new DbContextOptionsBuilder<TCtx>()
            .UseSqlite(scope.Connection)
            .AddInterceptors(new ChangeLogInterceptor(scope), _nulText)
            .Options);
    }

    /// <summary>
    ///     Queues <paramref name="work" />; the task completes after its transaction commits, or faults with its
    ///     exception after rollback.
    /// </summary>
    public async Task<T> WriteAsync<T>(ChangeContext ctx, Func<WriteScope, CancellationToken, Task<T>> work,
        CancellationToken ct)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _queue.Writer.WriteAsync(async () =>
        {
            try
            {
                done.TrySetResult(await ExecuteAsync(ctx, work, ct).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                done.TrySetCanceled(ct);
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        }, ct).ConfigureAwait(false);
        return await done.Task.ConfigureAwait(false);
    }

    [SuppressMessage("Performance", "CA1849",
        Justification = "Microsoft.Data.Sqlite runs its async transaction methods synchronously")]
    private async Task<T> ExecuteAsync<T>(ChangeContext ctx, Func<WriteScope, CancellationToken, Task<T>> work,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var tx = _connection.BeginTransaction(false);
        var before = NewestSeq(tx);
        var scope = new WriteScope(ctx, _connection, tx, _time.GetUtcNow(), before + 1, _factories);
        try
        {
            var result = ctx.IdempotencyKey is { } key && FindResult(tx, key) is { } prior
                ? JsonSerializer.Deserialize<T>(prior)!
                : await RunAsync(scope, work, ct).ConfigureAwait(false);
            var last = NewestSeq(tx);
            tx.Commit();
            if (last > before)
                RaiseCommitted(last);
            return result;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // The stored revision, read inside the transaction before the rollback.
            var current = ex.Entries is [var row, ..] && row.Entity is ILogged
                ? row.GetDatabaseValues()?[nameof(ILogged.Revision)] as long?
                : null;
            tx.Rollback();
            var entity = ex.Entries is [var first, ..] ? first.Entity : null;
            throw new ConcurrencyConflictException(
                entity?.GetType().GetCustomAttribute<LogEntityAttribute>()?.Name ?? entity?.GetType().Name ?? "entity",
                (entity as ILogged)?.Id ?? 0, ex, current);
        }
        catch
        {
            tx.Rollback();
            throw;
        }
        finally
        {
            await scope.DisposeContextsAsync().ConfigureAwait(false);
        }
    }

    private static async Task<T> RunAsync<T>(WriteScope scope, Func<WriteScope, CancellationToken, Task<T>> work,
        CancellationToken ct)
    {
        var result = await work(scope, ct).ConfigureAwait(false);
        if (scope.Context.IdempotencyKey is { } key)
        {
            using var cmd = scope.Connection.CreateCommand();
            cmd.Transaction = scope.Transaction;
            cmd.CommandText = "INSERT INTO sys_Idempotency (Key, Result, At) VALUES ($key, $result, $at)";
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$result", JsonSerializer.Serialize(result));
            cmd.Parameters.AddWithValue("$at", scope.Now.ToUnixTimeMilliseconds());
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return result;
    }

    private long NewestSeq(SqliteTransaction tx)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT coalesce(max(Seq), 0) FROM log_Change";
        return (long)cmd.ExecuteScalar()!;
    }

    private void RaiseCommitted(long seq)
    {
        if (Committed is not { } handlers)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<Action<long>>())
            try
            {
                handler(seq);
            }
            catch (Exception ex)
            {
                // The write has committed: a subscriber's failure is its own.
                if (_log is not null)
                    LogHandlerFailed(_log, seq, ex);
            }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "a Committed handler failed after Seq {Seq}")]
    static partial void LogHandlerFailed(ILogger log, long seq, Exception ex);

    private string? FindResult(SqliteTransaction tx, string key)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Result FROM sys_Idempotency WHERE Key = $key";
        cmd.Parameters.AddWithValue("$key", key);
        return cmd.ExecuteScalar() as string;
    }

    private async Task DrainAsync()
    {
        await foreach (var item in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
            await item().ConfigureAwait(false);
    }
}