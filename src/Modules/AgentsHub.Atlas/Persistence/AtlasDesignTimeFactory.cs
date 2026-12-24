using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AgentsHub.Atlas.Persistence;

[SuppressMessage("Performance", "CA1812", Justification = "dotnet ef creates it by reflection")]
internal sealed class AtlasDesignTimeFactory : IDesignTimeDbContextFactory<AtlasDbContext>
{
    public AtlasDbContext CreateDbContext(string[] args)
    {
        return new AtlasDbContext(new DbContextOptionsBuilder<AtlasDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "aghub-atlas-design.db")}")
            .Options);
    }
}