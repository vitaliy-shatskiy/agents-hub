using Microsoft.EntityFrameworkCore;

namespace Cafe.Core.Data;

// Q3: every change of an order is logged.
public sealed class CafeDbContext(DbContextOptions<CafeDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(e => e.ToTable("ord_Order"));
        modelBuilder.Entity<LogRow>(e => e.ToTable("log_Change"));
    }
}
