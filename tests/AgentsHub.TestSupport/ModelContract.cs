using System.Reflection;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace AgentsHub.TestSupport;

/// <summary>The rules every module's EF model keeps: each table carries the module's prefix, each logged entity names its change-log entity and uses <c>Revision</c> as its concurrency token.</summary>
public static class ModelContract
{
    /// <summary>The model of <typeparamref name="TCtx" /> built without opening a database.</summary>
    public static IModel ModelOf<TCtx>() where TCtx : DbContext
    {
        var options = new DbContextOptionsBuilder<TCtx>().UseSqlite("Data Source=:memory:").Options;
        using var db = (TCtx)Activator.CreateInstance(typeof(TCtx), options)!;
        return db.Model;
    }

    public static IReadOnlyList<string> Violations(IModel model, string prefix)
    {
        var broken = new List<string>();
        foreach (var type in model.GetEntityTypes())
        {
            var table = type.GetTableName() ?? "";
            if (!table.StartsWith(prefix, StringComparison.Ordinal))
                broken.Add($"{type.ClrType.Name}: table {table} lacks the prefix {prefix}");
            if (!typeof(ILogged).IsAssignableFrom(type.ClrType))
                continue;
            if (type.ClrType.GetCustomAttribute<LogEntityAttribute>() is null)
                broken.Add($"{type.ClrType.Name}: logged but has no [LogEntity]");
            if (type.FindProperty(nameof(ILogged.Revision)) is not { IsConcurrencyToken: true })
                broken.Add($"{type.ClrType.Name}: Revision is not the concurrency token");
        }

        return broken;
    }
}