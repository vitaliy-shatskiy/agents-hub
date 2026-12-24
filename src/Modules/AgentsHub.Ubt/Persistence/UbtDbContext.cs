using System.Linq.Expressions;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgentsHub.Ubt.Persistence;

/// <summary>Tables <c>ubt_*</c>; migrations history in <c>__ef_ubt</c>.</summary>
public sealed class UbtDbContext(DbContextOptions<UbtDbContext> options) : DbContext(options)
{
    public DbSet<Org> Orgs => Set<Org>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Repo> Repos => Set<Repo>();
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<TaskNote> Notes => Set<TaskNote>();
    public DbSet<Label> Labels => Set<Label>();
    public DbSet<TaskLabel> TaskLabels => Set<TaskLabel>();
    public DbSet<Link> Links => Set<Link>();
    public DbSet<TaskEmbedding> TaskEmbeddings => Set<TaskEmbedding>();
    public DbSet<UndoRecord> Undos => Set<UndoRecord>();

    // keeps the connection the caller configured; adds only this module's history table
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite(x => x.MigrationsHistoryTable("__ef_ubt"));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.UseHubConventions();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Org>(e =>
        {
            e.ToTable("ubt_Org",
                t => t.HasCheckConstraint("CK_ubt_Org_DataClass", In("DataClass", Enum.GetNames<DataClass>())));
            e.Property(x => x.DataClass).HasConversion<string>();
        });
        modelBuilder.Entity<Project>(e =>
        {
            e.ToTable("ubt_Project");
            e.HasIndex(x => x.Key).IsUnique();
            Restrict<Project, Org>(e, x => x.OrgId);
        });
        modelBuilder.Entity<Repo>(e =>
        {
            e.ToTable("ubt_Repo");
            e.Property(x => x.Path).UseCollation("NOCASE");
            e.HasIndex(x => x.Path).IsUnique();
            Restrict<Repo, Project>(e, x => x.ProjectId);
            Restrict<Repo, Org>(e, x => x.OrgId);
        });
        modelBuilder.Entity<TaskItem>(e =>
        {
            e.ToTable("ubt_Task", t =>
            {
                t.HasCheckConstraint("CK_ubt_Task_Status", In("Status", ItemStatusConverter.AllTexts));
                t.HasCheckConstraint("CK_ubt_Task_Priority", In("Priority", Enum.GetNames<Priority>()));
                t.HasCheckConstraint("CK_ubt_Task_Size", In("Size", Enum.GetNames<TaskSize>()));
            });
            e.Property(x => x.Status).HasConversion<ItemStatusConverter>();
            e.Property(x => x.Priority).HasConversion<string>();
            e.Property(x => x.Size).HasConversion<string>();
            e.HasIndex(x => new { x.ProjectId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.ExternalSystem, x.ExternalId }).IsUnique().HasFilter("ExternalSystem IS NOT NULL");
            // the ready list: open, unblocked tasks of a project by priority then number
            e.HasIndex(x => new { x.ProjectId, x.Status, x.IsBlocked, x.Priority, x.Number })
                .HasDatabaseName("IX_ubt_Task_Ready");
            Restrict<TaskItem, Project>(e, x => x.ProjectId);
            Restrict<TaskItem, Org>(e, x => x.OrgId);
        });
        modelBuilder.Entity<TaskNote>(e =>
        {
            e.ToTable("ubt_TaskNote");
            Restrict<TaskNote, TaskItem>(e, x => x.TaskId);
            Restrict<TaskNote, Project>(e, x => x.ProjectId);
            Restrict<TaskNote, Org>(e, x => x.OrgId);
        });
        modelBuilder.Entity<Label>(e =>
        {
            e.ToTable("ubt_Label");
            e.HasIndex(x => x.Name).IsUnique();
        });
        modelBuilder.Entity<TaskLabel>(e =>
        {
            e.ToTable("ubt_TaskLabel");
            e.HasIndex(x => new { x.TaskId, x.LabelId }).IsUnique().HasFilter("IsRemoved = 0");
            Restrict<TaskLabel, TaskItem>(e, x => x.TaskId);
            Restrict<TaskLabel, Label>(e, x => x.LabelId);
            Restrict<TaskLabel, Project>(e, x => x.ProjectId);
            Restrict<TaskLabel, Org>(e, x => x.OrgId);
        });
        modelBuilder.Entity<Link>(e =>
        {
            e.ToTable("ubt_Link", t => t.HasCheckConstraint("CK_ubt_Link_NotSelf", "FromTaskId <> ToTaskId"));
            e.Property(x => x.Type).HasMaxLength(40);
            e.HasIndex(x => new { x.FromTaskId, x.ToTaskId, x.Type }).IsUnique().HasFilter("IsRemoved = 0");
            Restrict<Link, TaskItem>(e, x => x.FromTaskId);
            Restrict<Link, TaskItem>(e, x => x.ToTaskId);
            Restrict<Link, Project>(e, x => x.ProjectId);
            Restrict<Link, Org>(e, x => x.OrgId);
        });
        modelBuilder.Entity<TaskEmbedding>(e =>
        {
            e.ToTable("ubt_TaskEmbedding");
            e.HasKey(x => new { x.TaskId, x.Model });
            // the vector index's version check (newest write, row count) and its rebuild read one model's rows
            e.HasIndex(x => new { x.Model, x.EmbeddedAt });
            Restrict<TaskEmbedding, TaskItem>(e, x => x.TaskId);
        });
        modelBuilder.Entity<UndoRecord>(e =>
        {
            e.ToTable("ubt_Undo",
                t => t.HasCheckConstraint("CK_ubt_Undo_Kind", In("Kind", [UndoRecord.Undo, UndoRecord.Redo])));
            // a step's newest record says whether it is undone; the history marker looks a write up by its undo write id
            e.HasIndex(x => new { x.TargetWriteId, x.Id });
            e.HasIndex(x => x.UndoWriteId);
        });
        // the derived vectors (TaskEmbedding) are not logged and carry no revision
        foreach (var type in modelBuilder.Model.GetEntityTypes()
                     .Where(t => typeof(ILogged).IsAssignableFrom(t.ClrType)))
            modelBuilder.Entity(type.ClrType).Property(nameof(ILogged.Revision)).IsConcurrencyToken();
    }

    private static string In(string column, IEnumerable<string> values)
    {
        return $"{column} IN ({string.Join(", ", values.Select(v => $"'{v}'"))})";
    }

    private static void Restrict<TEntity, TPrincipal>(EntityTypeBuilder<TEntity> e,
        Expression<Func<TEntity, object?>> key)
        where TEntity : class where TPrincipal : class
    {
        e.HasOne<TPrincipal>().WithMany().HasForeignKey(key).OnDelete(DeleteBehavior.Restrict);
    }
}