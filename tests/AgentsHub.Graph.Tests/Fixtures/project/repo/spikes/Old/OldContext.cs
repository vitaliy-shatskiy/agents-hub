namespace Old;

// A spike outside the solution: no table of the product.
sealed class OldContext : DbContext
{
    protected override void OnModelCreating(ModelBuilder b) => b.Entity<Order>(e => e.ToTable("Orders"));
}
