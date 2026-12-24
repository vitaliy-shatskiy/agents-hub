using AgentsHub.Scheduling.Domain;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Scheduling.Persistence;

/// <summary>Table <c>sched_Job</c>; migrations history in <c>__ef_sched</c>.</summary>
public sealed class SchedulingDbContext(DbContextOptions<SchedulingDbContext> options) : DbContext(options)
{
    public DbSet<Job> Jobs => Set<Job>();

    // keeps the connection the caller configured; adds only this module's history table
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite(x => x.MigrationsHistoryTable("__ef_sched"));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.UseHubConventions();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Job>(e =>
        {
            e.ToTable("sched_Job");
            e.HasIndex(x => x.Name).IsUnique();
        });
        modelBuilder.Entity<Job>().Property(x => x.Revision).IsConcurrencyToken();
    }
}