using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AgentsHub.Ubt.Persistence;

/// <summary>Used by <c>dotnet ef migrations add</c> only.</summary>
// CA1812: EF design-time tooling creates it by reflection
[SuppressMessage("Performance", "CA1812", Justification = "dotnet ef creates it by reflection")]
internal sealed class UbtDesignTimeFactory : IDesignTimeDbContextFactory<UbtDbContext>
{
    public UbtDbContext CreateDbContext(string[] args)
    {
        return new UbtDbContext(new DbContextOptionsBuilder<UbtDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "aghub-ubt-design.db")}")
            .Options);
    }
}