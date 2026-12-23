namespace Cafe.Tests;

// A test's context is no table of the product (Q2).
sealed class FakeContext : DbContext
{
    protected override void OnModelCreating(ModelBuilder b) => b.Entity<Fake>(e => e.ToTable("fake_Table"));
}
