using AgentsHub.Atlas.Domain;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Atlas.Persistence;

/// <summary>The Atlas module's tables (atlas_*), migrated with the Graph module.</summary>
public sealed class AtlasDbContext(DbContextOptions<AtlasDbContext> options) : DbContext(options)
{
    public DbSet<AtlasGeneration> Generations => Set<AtlasGeneration>();
    public DbSet<AtlasGenerationOrg> GenerationOrgs => Set<AtlasGenerationOrg>();
    public DbSet<AtlasSourceCheck> SourceChecks => Set<AtlasSourceCheck>();
    public DbSet<AtlasGenerationSlot> GenerationSlots => Set<AtlasGenerationSlot>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite(x => x.MigrationsHistoryTable("__ef_atlas"));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.UseHubConventions();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AtlasGeneration>(e =>
        {
            e.ToTable("atlas_Generation",
                t => t.HasCheckConstraint("CK_atlas_Generation_By", "By IN ('push', 'refresh')"));
            e.HasIndex(x => x.At);
        });
        modelBuilder.Entity<AtlasGenerationOrg>(e =>
        {
            e.ToTable("atlas_GenerationOrg");
            e.HasIndex(x => new { x.GenerationId, x.OrgId }).IsUnique();
            e.HasIndex(x => x.OrgId);
        });
        modelBuilder.Entity<AtlasSourceCheck>(e =>
        {
            e.ToTable("atlas_SourceCheck",
                t => t.HasCheckConstraint("CK_atlas_SourceCheck_Outcome", "Outcome IN ('changed', 'unchanged', 'not-run')"));
            e.HasIndex(x => new { x.OrgId, x.Id });
        });
        modelBuilder.Entity<AtlasGenerationSlot>(e =>
        {
            e.ToTable("atlas_GenerationSlot");
            e.HasIndex(x => new { x.GenerationId, x.OrgId });
        });
        foreach (var type in modelBuilder.Model.GetEntityTypes())
            modelBuilder.Entity(type.ClrType).Property(nameof(ILogged.Revision)).IsConcurrencyToken();
    }
}