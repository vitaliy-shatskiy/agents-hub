using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AgentsHub.Memory.Persistence;

/// <summary>Used by <c>dotnet ef migrations add</c> only.</summary>
internal sealed class MemoryDesignTimeFactory : IDesignTimeDbContextFactory<MemoryDbContext>
{
    public MemoryDbContext CreateDbContext(string[] args)
    {
        return new MemoryDbContext(new DbContextOptionsBuilder<MemoryDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "aghub-mem-design.db")}")
            .Options);
    }
}