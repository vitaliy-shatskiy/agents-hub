using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AgentsHub.Storage;

/// <summary>
///     Owns the schema of <c>log_Change</c> and <c>sys_Idempotency</c>; rows are written with plain SQL in the writer
///     transaction.
/// </summary>
internal sealed class StorageDbContext(DbContextOptions<StorageDbContext> options) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.UseHubConventions();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ChangeRow>(e =>
        {
            e.ToTable("log_Change");
            e.HasKey(x => x.Seq);
            e.HasIndex(x => new { x.Entity, x.EntityId, x.Seq });
            e.HasIndex(x => new { x.ProjectId, x.Seq });
            // one entity's rows newest first, stopping early: the capsule's fact changes on every session start (300 ms)
            e.HasIndex(x => new { x.Entity, x.Seq });
            // the rows of one write: a provenance strip counts a write's tokens once, a readiness flip finds its cause
            e.HasIndex(x => x.WriteId);
        });
        modelBuilder.Entity<IdempotencyRecord>(e =>
        {
            e.ToTable("sys_Idempotency");
            e.HasKey(x => x.Key);
        });
    }

    internal static DbContextOptions<StorageDbContext> OptionsFor(SqliteConnection connection)
    {
        return new DbContextOptionsBuilder<StorageDbContext>()
            .UseSqlite(connection, x => x.MigrationsHistoryTable("__ef_storage"))
            .Options;
    }
}

internal sealed record IdempotencyRecord(string Key, string Result, DateTimeOffset At);

/// <summary>Used by <c>dotnet ef migrations add</c> only.</summary>
internal sealed class StorageDesignTimeFactory : IDesignTimeDbContextFactory<StorageDbContext>
{
    public StorageDbContext CreateDbContext(string[] args)
    {
        return new StorageDbContext(new DbContextOptionsBuilder<StorageDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "aghub-design.db")}",
                x => x.MigrationsHistoryTable("__ef_storage"))
            .Options);
    }
}