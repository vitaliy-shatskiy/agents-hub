using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace AgentsHub.Storage;

/// <summary>
///     Stamps revisions before a save and writes one <c>log_Change</c> row per saved <see cref="ILogged" /> entity after
///     it, in the writer's transaction.
/// </summary>
internal sealed class ChangeLogInterceptor(WriteScope scope) : SaveChangesInterceptor
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // A log, not HTML: keep non-ASCII text readable.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly List<Pending> _pending = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Capture(eventData.Context!);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Capture(eventData.Context!);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Flush();
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        Flush();
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        _pending.Clear();
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        _pending.Clear();
        return Task.CompletedTask;
    }

    public override void SaveChangesCanceled(DbContextEventData eventData)
    {
        _pending.Clear();
    }

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData,
        CancellationToken cancellationToken = default)
    {
        _pending.Clear();
        return Task.CompletedTask;
    }

    private void Capture(DbContext db)
    {
        _pending.Clear();
        // One change scan per save (Entries() scans again while auto-detect is on) and only the entries being written:
        // a long import tracks thousands.
        var tracker = db.ChangeTracker;
        tracker.DetectChanges();
        var auto = tracker.AutoDetectChangesEnabled;
        tracker.AutoDetectChangesEnabled = false;
        List<EntityEntry> saved;
        try
        {
            saved =
            [
                .. tracker.Entries().Where(e =>
                    e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && e.Entity is ILogged)
            ];
        }
        finally
        {
            tracker.AutoDetectChangesEnabled = auto;
        }

        foreach (var entry in saved)
        {
            var entity = EntityName(entry.Entity.GetType());
            var revision = entry.Property(nameof(ILogged.Revision));
            switch (entry.State)
            {
                case EntityState.Deleted:
                    throw new InvalidOperationException($"hard delete of {entity}");
                case EntityState.Added:
                    revision.CurrentValue = 1L;
                    _pending.Add(new Pending(entry, entity, "create", null));
                    break;
                case EntityState.Modified:
                    var changed = entry.Properties
                        .Where(p => p.IsModified && p.Metadata.Name != nameof(ILogged.Revision))
                        .Select(p => new FieldChange(JsonNamingPolicy.CamelCase.ConvertName(p.Metadata.Name),
                            ProviderValue(p.Metadata, p.OriginalValue)))
                        .ToList();
                    revision.CurrentValue = (long)revision.OriginalValue! + 1;
                    _pending.Add(new Pending(entry, entity, "update", JsonSerializer.Serialize(changed, Json)));
                    break;
            }
        }
    }

    private void Flush()
    {
        if (_pending.Count == 0)
            return;
        using var cmd = scope.Connection.CreateCommand();
        cmd.Transaction = scope.Transaction;
        cmd.CommandText = """
                          INSERT INTO log_Change (At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId)
                          VALUES ($at, $entity, $entityId, $op, $after, $changed, $session, $account, $model, $agent, $tokens, $orgId, $projectId, $writeId)
                          """;
        var p = cmd.Parameters;
        var ctx = scope.Context;
        foreach (var x in _pending)
        {
            p.Clear();
            p.AddWithValue("$at", scope.Now.ToUnixTimeMilliseconds());
            p.AddWithValue("$entity", x.Entity);
            p.AddWithValue("$entityId", ((ILogged)x.Entry.Entity).Id);
            p.AddWithValue("$op", x.Op);
            p.AddWithValue("$after", After(x.Entry));
            p.AddWithValue("$changed", (object?)x.Changed ?? DBNull.Value);
            p.AddWithValue("$session", (object?)ctx.Session ?? DBNull.Value);
            p.AddWithValue("$account", (object?)ctx.Account ?? DBNull.Value);
            p.AddWithValue("$model", (object?)ctx.Model ?? DBNull.Value);
            p.AddWithValue("$agent", (object?)ctx.Agent ?? DBNull.Value);
            p.AddWithValue("$tokens", (object?)ctx.Tokens ?? DBNull.Value);
            p.AddWithValue("$orgId", x.Entry.Entity is IOrgScoped o ? o.OrgId : DBNull.Value);
            p.AddWithValue("$projectId", x.Entry.Entity is IProjectScoped s ? s.ProjectId : DBNull.Value);
            p.AddWithValue("$writeId", scope.WriteId);
            cmd.ExecuteNonQuery();
        }

        _pending.Clear();
    }

    private static string After(EntityEntry entry)
    {
        return JsonSerializer.Serialize(
            entry.Properties.ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Metadata.Name),
                p => ProviderValue(p.Metadata, p.CurrentValue)),
            Json);
    }

    /// <summary>
    ///     The value as the column stores it (instants as unix ms, enums as their stored text), so a log row compares 1:1
    ///     with its table row.
    /// </summary>
    private static object? ProviderValue(IProperty p, object? value)
    {
        return value is not null && p.GetTypeMapping().Converter is { } c ? c.ConvertToProvider(value) : value;
    }

    internal static string EntityName(Type type)
    {
        return type.GetCustomAttribute<LogEntityAttribute>()?.Name
               ?? throw new InvalidOperationException(
                   $"{type.Name} implements {nameof(ILogged)} but has no [{nameof(LogEntityAttribute)}]");
    }

    private sealed record Pending(EntityEntry Entry, string Entity, string Op, string? Changed);

    internal sealed record FieldChange(string F, object? Old);
}