using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AgentsHub.Sessions.Persistence;

internal sealed class SessionsDesignTimeFactory : IDesignTimeDbContextFactory<SessionsDbContext>
{
    public SessionsDbContext CreateDbContext(string[] args)
    {
        return new SessionsDbContext(new DbContextOptionsBuilder<SessionsDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "aghub-sess-design.db")}")
            .Options);
    }
}