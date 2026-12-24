using AgentsHub.Sessions.Domain;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Sessions.Persistence;

/// <summary>The Sessions module's tables (sess_*); applied after Storage and UBT.</summary>
public sealed class SessionsDbContext(DbContextOptions<SessionsDbContext> options) : DbContext(options)
{
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<CapsuleMark> CapsuleMarks => Set<CapsuleMark>();
    public DbSet<PlaceholderMap> Placeholders => Set<PlaceholderMap>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite(x => x.MigrationsHistoryTable("__ef_sess"));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.UseHubConventions();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Session>(e =>
        {
            e.ToTable("sess_Session");
            e.HasIndex(x => x.SessionKey).IsUnique();
        });
        modelBuilder.Entity<CapsuleMark>(e =>
        {
            e.ToTable("sess_CapsuleMark");
            e.HasIndex(x => x.ProjectId).IsUnique();
        });
        modelBuilder.Entity<PlaceholderMap>(e =>
        {
            e.ToTable("sess_PlaceholderMap");
            e.HasIndex(x => x.Placeholder).IsUnique();
            e.HasIndex(x => new { x.SessionKey, x.AckedAt });
        });
        foreach (var type in modelBuilder.Model.GetEntityTypes())
            modelBuilder.Entity(type.ClrType).Property(nameof(ILogged.Revision)).IsConcurrencyToken();
    }
}