using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AgentsHub.Site.Persistence;

/// <summary>Used by <c>dotnet ef migrations add</c> only.</summary>
internal sealed class SiteDesignTimeFactory : IDesignTimeDbContextFactory<SiteDbContext>
{
    public SiteDbContext CreateDbContext(string[] args)
    {
        return new SiteDbContext(new DbContextOptionsBuilder<SiteDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "aghub-site-design.db")}")
            .Options);
    }
}