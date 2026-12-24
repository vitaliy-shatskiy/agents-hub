using AgentsHub.Site.Domain;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Site.Persistence;

/// <summary>The Site module's tables (<c>site_*</c>); migrations history in <c>__ef_site</c>.</summary>
public sealed class SiteDbContext(DbContextOptions<SiteDbContext> options) : DbContext(options)
{
    public DbSet<SiteUser> Users => Set<SiteUser>();
    public DbSet<SitePasskey> Passkeys => Set<SitePasskey>();
    public DbSet<EnrollToken> EnrollTokens => Set<EnrollToken>();
    public DbSet<SiteUserStamp> Stamps => Set<SiteUserStamp>();
    public DbSet<SigninLink> SigninLinks => Set<SigninLink>();
    public DbSet<SigninLinkSecret> SigninLinkSecrets => Set<SigninLinkSecret>();

    // keeps the connection the caller configured; adds only this module's history table
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite(x => x.MigrationsHistoryTable("__ef_site"));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.UseHubConventions();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // one user: the table refuses any other id
        modelBuilder.Entity<SiteUser>(e =>
        {
            e.ToTable("site_User", t => t.HasCheckConstraint("CK_site_User_Id", $"Id = {SiteUser.TheId}"));
            e.Ignore(x => x.SecurityStamp);
        });
        modelBuilder.Entity<SiteUserStamp>(e => e.ToTable("site_UserStamp",
            t => t.HasCheckConstraint("CK_site_UserStamp_Id", $"Id = {SiteUser.TheId}")));
        modelBuilder.Entity<SitePasskey>(e =>
        {
            e.ToTable("site_Passkey");
            e.HasIndex(x => x.CredentialId).IsUnique();
        });
        modelBuilder.Entity<EnrollToken>(e =>
        {
            e.ToTable("site_EnrollToken");
            e.HasIndex(x => x.TokenHash).IsUnique();
        });
        modelBuilder.Entity<SigninLink>(e => e.ToTable("site_SigninLink"));
        modelBuilder.Entity<SigninLinkSecret>(e =>
        {
            e.ToTable("site_SigninLinkSecret");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.TokenHash).IsUnique();
        });
        foreach (var type in modelBuilder.Model.GetEntityTypes()
                     .Where(t => typeof(ILogged).IsAssignableFrom(t.ClrType)))
            modelBuilder.Entity(type.ClrType).Property(nameof(ILogged.Revision)).IsConcurrencyToken();
    }
}