using Microsoft.EntityFrameworkCore;

namespace Cafe.Menu;

public sealed class MenuDbContext : DbContext
{
    public DbSet<Drink> Drinks => Set<Drink>();
    public DbSet<Price> Prices => Set<Price>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // b.Entity<Ghost>(e => e.ToTable("menu_Ghost"));
        b.Entity<Drink>(e =>
        {
            e.HasKey(x => x.Id);
            e.ToTable("menu_Drink");
        });
    }
}
