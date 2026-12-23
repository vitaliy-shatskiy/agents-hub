using AgentsHub.Graph.Domain;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph.Persistence;

/// <summary>The Graph module's tables (graph_*).</summary>
public sealed class GraphDbContext(DbContextOptions<GraphDbContext> options) : DbContext(options)
{
    public DbSet<GraphNode> Nodes => Set<GraphNode>();
    public DbSet<GraphEdge> Edges => Set<GraphEdge>();
    public DbSet<GraphNodeAttr> NodeAttrs => Set<GraphNodeAttr>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite(x => x.MigrationsHistoryTable("__ef_graph"));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.UseHubConventions();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GraphNode>(e =>
        {
            e.ToTable("graph_Node");
            e.HasIndex(x => new { x.Kind, x.Key }).IsUnique();
            // holds the ids of a kind in order: the newest nodes of a kind are read without a sort
            e.HasIndex(x => x.Kind);
            e.HasIndex(x => x.IsUnresolved);
        });
        modelBuilder.Entity<GraphEdge>(e =>
        {
            e.ToTable("graph_Edge",
                t => t.HasCheckConstraint("CK_graph_Edge_Confidence", "Confidence >= 0 AND Confidence <= 1"));
            e.HasIndex(x => new { x.FromId, x.ToId, x.Kind, x.Origin, x.SourcePath }).IsUnique()
                .HasFilter("IsRemoved = 0");
            // an agent's link has no source path, and SQLite counts NULLs as distinct in a unique index
            e.HasIndex(x => new { x.FromId, x.ToId, x.Kind }).IsUnique().HasFilter("Origin = 'agent' AND IsRemoved = 0")
                .HasDatabaseName("IX_graph_Edge_AgentLink");
            e.HasIndex(x => x.ToId);
            e.HasIndex(x => new { x.Origin, x.SourcePath });
        });
        modelBuilder.Entity<GraphNodeAttr>(e =>
        {
            e.ToTable("graph_NodeAttr");
            e.HasIndex(x => new { x.NodeId, x.Origin, x.SourcePath }).IsUnique().HasFilter("IsRemoved = 0");
            e.HasIndex(x => new { x.Origin, x.SourcePath });
        });
        foreach (var type in modelBuilder.Model.GetEntityTypes())
            modelBuilder.Entity(type.ClrType).Property(nameof(ILogged.Revision)).IsConcurrencyToken();
    }
}