using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.TestSupport;

[LogEntity("test")]
public sealed class TestItem : ILogged
{
    public string Name { get; set; } = "";
    public long Id { get; set; }
    public long Revision { get; set; }
}

[LogEntity("scoped")]
public sealed class TestScopedItem : ILogged, IOrgScoped, IProjectScoped
{
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
    public long ProjectId { get; set; }
}

public sealed class TestEntityContext(DbContextOptions<TestEntityContext> options) : DbContext(options)
{
    public DbSet<TestItem> Items => Set<TestItem>();
    public DbSet<TestScopedItem> Scoped => Set<TestScopedItem>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.UseHubConventions();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TestItem>(e =>
        {
            e.ToTable("test_Item");
            e.Property(x => x.Revision).IsConcurrencyToken();
        });
        modelBuilder.Entity<TestScopedItem>(e =>
        {
            e.ToTable("test_ScopedItem");
            e.Property(x => x.Revision).IsConcurrencyToken();
        });
    }
}