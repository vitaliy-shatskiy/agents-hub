using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AgentsHub.Scheduling.Persistence;

/// <summary>Used by <c>dotnet ef migrations add</c> only.</summary>
internal sealed class SchedulingDesignTimeFactory : IDesignTimeDbContextFactory<SchedulingDbContext>
{
    public SchedulingDbContext CreateDbContext(string[] args)
    {
        return new SchedulingDbContext(new DbContextOptionsBuilder<SchedulingDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "aghub-sched-design.db")}")
            .Options);
    }
}