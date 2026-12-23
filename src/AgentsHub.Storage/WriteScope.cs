using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Storage;

/// <summary>One writer transaction: module contexts share its connection and transaction and log through the interceptor.</summary>
public sealed class WriteScope
{
    private readonly Dictionary<Type, DbContext> _contexts = [];
    private readonly IReadOnlyDictionary<Type, Func<WriteScope, DbContext>> _factories;

    internal WriteScope(ChangeContext context, SqliteConnection connection, SqliteTransaction transaction,
        DateTimeOffset now, long writeId,
        IReadOnlyDictionary<Type, Func<WriteScope, DbContext>> factories)
    {
        WriteId = writeId;
        Context = context;
        Connection = connection;
        Transaction = transaction;
        Now = now;
        _factories = factories;
    }

    public ChangeContext Context { get; }
    public SqliteConnection Connection { get; }
    public SqliteTransaction Transaction { get; }

    /// <summary>The instant of this write; every log row of the transaction carries it.</summary>
    public DateTimeOffset Now { get; }

    /// <summary>
    ///     This write's identity, on every log row it writes: one more than the newest <c>Seq</c> before it. Unique and
    ///     increasing,
    ///     since the writer runs one transaction at a time and a write's rows all lie above it.
    /// </summary>
    public long WriteId { get; }

    /// <summary>The scope's single instance of a context registered with the writer.</summary>
    public TCtx Db<TCtx>() where TCtx : DbContext
    {
        if (_contexts.TryGetValue(typeof(TCtx), out var existing))
            return (TCtx)existing;
        if (!_factories.TryGetValue(typeof(TCtx), out var create))
            throw new InvalidOperationException($"{typeof(TCtx).Name} is not registered with the writer");
        var db = create(this);
        db.Database.UseTransaction(Transaction);
        _contexts.Add(typeof(TCtx), db);
        return (TCtx)db;
    }

    internal async ValueTask DisposeContextsAsync()
    {
        foreach (var db in _contexts.Values)
            await db.DisposeAsync().ConfigureAwait(false);
    }
}