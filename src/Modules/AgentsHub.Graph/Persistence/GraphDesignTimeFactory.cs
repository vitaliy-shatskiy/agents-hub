using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AgentsHub.Graph.Persistence;

internal sealed class GraphDesignTimeFactory : IDesignTimeDbContextFactory<GraphDbContext>
{
    public GraphDbContext CreateDbContext(string[] args)
    {
        return new GraphDbContext(new DbContextOptionsBuilder<GraphDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "aghub-graph-design.db")}")
            .Options);
    }
}