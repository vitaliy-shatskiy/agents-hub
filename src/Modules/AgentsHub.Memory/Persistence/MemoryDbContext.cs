using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Persistence;

/// <summary>Tables <c>mem_*</c>; migrations history in <c>__ef_mem</c>.</summary>
/// <remarks>No foreign key leaves the module: <c>OrgId</c> and <c>ProjectId</c> are checked through <c>IUbtService</c>.</remarks>
public sealed class MemoryDbContext(DbContextOptions<MemoryDbContext> options) : DbContext(options)
{
    public DbSet<MemoryDirectory> Directories => Set<MemoryDirectory>();
    public DbSet<Card> Cards => Set<Card>();
    public DbSet<CardVisibility> CardVisibilities => Set<CardVisibility>();
    public DbSet<Fact> Facts => Set<Fact>();
    public DbSet<CardFact> CardFacts => Set<CardFact>();
    public DbSet<IndexLine> IndexLines => Set<IndexLine>();
    public DbSet<NestedIndex> NestedIndexes => Set<NestedIndex>();
    public DbSet<GeneratedFile> GeneratedFiles => Set<GeneratedFile>();
    public DbSet<FileConflict> Conflicts => Set<FileConflict>();
    public DbSet<FactEmbedding> Embeddings => Set<FactEmbedding>();
    public DbSet<PushedFact> PushedFacts => Set<PushedFact>();
    public DbSet<PushTurn> PushTurns => Set<PushTurn>();
    public DbSet<HintedFact> HintedFacts => Set<HintedFact>();
    public DbSet<FactUsage> FactUsages => Set<FactUsage>();
    public DbSet<SimilarDismissal> SimilarDismissals => Set<SimilarDismissal>();

    // keeps the connection the caller configured; adds only this module's history table
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite(x => x.MigrationsHistoryTable("__ef_mem"));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.UseHubConventions();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MemoryDirectory>(e =>
        {
            e.ToTable("mem_Directory", t =>
            {
                t.HasCheckConstraint("CK_mem_Directory_State", "State IN ('Shadow', 'Flipped')");
                t.HasCheckConstraint("CK_mem_Directory_IndexLineEnding", "IndexLineEnding IN ('Lf', 'CrLf', 'Mixed')");
            });
            e.Property(x => x.State).HasConversion<string>();
            e.Property(x => x.IndexLineEnding).HasConversion<string>().HasDefaultValue(LineEnding.Lf);
            e.Property(x => x.Path).UseCollation("NOCASE");
            e.HasIndex(x => x.Path).IsUnique();
        });
        modelBuilder.Entity<Card>(e =>
        {
            e.ToTable("mem_Card", t =>
            {
                t.HasCheckConstraint("CK_mem_Card_Type", "Type IS NULL OR " + TypeCheck("Type"));
                t.HasCheckConstraint("CK_mem_Card_LineEnding", "LineEnding IN ('Lf', 'CrLf', 'Mixed')");
            });
            e.Property(x => x.Type).HasConversion<string>();
            e.Property(x => x.LineEnding).HasConversion<string>();
            e.Property(x => x.RealPath).UseCollation("NOCASE");
            e.HasIndex(x => x.RealPath).IsUnique();
            e.HasIndex(x => x.Slug);
        });
        modelBuilder.Entity<CardVisibility>(e =>
        {
            e.ToTable("mem_CardVisibility");
            e.HasIndex(x => new { x.CardId, x.DirectoryId }).IsUnique().HasFilter("IsRemoved = 0");
            e.HasIndex(x => x.DirectoryId);
        });
        modelBuilder.Entity<Fact>(e =>
        {
            e.ToTable("mem_Fact", t => t.HasCheckConstraint("CK_mem_Fact_Type", TypeCheck("Type")));
            e.Property(x => x.Type).HasConversion<string>();
            // not unique: a retired fact keeps its hash
            e.HasIndex(x => new { x.OrgId, x.NormalizedHash });
            // the vector index's version check reads the newest retirement on every search
            e.HasIndex(x => x.ValidTo);
            e.HasIndex(x => x.IsStale);
            // the capsule asks per change row whether a fact was superseded, within the session-start budget
            e.HasIndex(x => x.SupersedesId);
            // every session start reads the standing facts: the few with a kind, never a full scan
            e.HasIndex(x => x.Kind).HasFilter("Kind IS NOT NULL");
            // every PreToolUse push reads the facts with a rule trigger, never a full scan
            e.HasIndex(x => x.TriggerTool).HasFilter("TriggerTool IS NOT NULL");
        });
        modelBuilder.Entity<CardFact>(e =>
        {
            e.ToTable("mem_CardFact");
            e.HasIndex(x => new { x.CardId, x.Ordinal }).IsUnique().HasFilter("IsRemoved = 0");
            e.HasIndex(x => x.FactId);
        });
        modelBuilder.Entity<IndexLine>(e =>
        {
            e.ToTable("mem_IndexLine");
            e.HasIndex(x => new { x.DirectoryId, x.Ordinal }).IsUnique().HasFilter("IsRemoved = 0");
            e.Property(x => x.IndexName).UseCollation("NOCASE");
        });
        modelBuilder.Entity<NestedIndex>(e =>
        {
            e.ToTable("mem_NestedIndex",
                t => t.HasCheckConstraint("CK_mem_NestedIndex_LineEnding", "LineEnding IN ('Lf', 'CrLf', 'Mixed')"));
            e.Property(x => x.LineEnding).HasConversion<string>();
            e.Property(x => x.Name).UseCollation("NOCASE");
            e.Property(x => x.RealPath).UseCollation("NOCASE");
            e.HasIndex(x => new { x.DirectoryId, x.Name }).IsUnique();
            e.HasIndex(x => x.RealPath);
        });
        modelBuilder.Entity<GeneratedFile>(e =>
        {
            e.ToTable("mem_GeneratedFile");
            e.Property(x => x.Path).UseCollation("NOCASE");
            e.HasIndex(x => x.Path).IsUnique();
        });
        modelBuilder.Entity<FileConflict>(e =>
        {
            e.ToTable("mem_Conflict");
            e.HasIndex(x => new { x.CardId, x.ResolvedAt });
        });
        modelBuilder.Entity<FactEmbedding>(e =>
        {
            e.ToTable("mem_FactEmbedding");
            e.HasKey(x => new { x.FactId, x.Model });
            // the vector index's version check (newest write, row count) and its rebuild read one model's rows; the key leads with FactId
            e.HasIndex(x => new { x.Model, x.EmbeddedAt });
        });
        modelBuilder.Entity<PushedFact>(e =>
        {
            e.ToTable("mem_PushedFact");
            e.HasIndex(x => new { x.SessionKey, x.Epoch, x.FactId }).IsUnique();
        });
        modelBuilder.Entity<PushTurn>(e =>
        {
            e.ToTable("mem_PushTurn");
            e.HasIndex(x => x.SessionKey).IsUnique();
        });
        modelBuilder.Entity<HintedFact>(e =>
        {
            e.ToTable("mem_HintedFact");
            e.HasIndex(x => new { x.SessionKey, x.Epoch, x.FactId }).IsUnique();
        });
        modelBuilder.Entity<FactUsage>(e =>
        {
            e.ToTable("mem_FactUsage");
            e.HasKey(x => x.FactId);
            e.Property(x => x.FactId).ValueGeneratedNever();
        });
        modelBuilder.Entity<SimilarDismissal>(e =>
        {
            // FactA is the lower id: DismissSimilarAsync orders the pair
            e.ToTable("mem_SimilarDismissal");
            e.HasIndex(x => new { x.FactA, x.FactB }).IsUnique();
        });
        foreach (var type in modelBuilder.Model.GetEntityTypes()
                     .Where(t => typeof(ILogged).IsAssignableFrom(t.ClrType)))
            modelBuilder.Entity(type.ClrType).Property(nameof(ILogged.Revision)).IsConcurrencyToken();
    }

    private static string TypeCheck(string column)
    {
        return $"{column} IN ({string.Join(", ", Enum.GetNames<FactType>().Select(n => $"'{n}'"))})";
    }
}