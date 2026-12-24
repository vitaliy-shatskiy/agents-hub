using System.Globalization;
using AgentsHub.Graph.Persistence;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Memory.Tests;

public sealed class MemoryTestHost : IAsyncDisposable
{
    private static readonly HubContextSpec
        UbtContext = HubContextSpec.For<UbtDbContext>(o => new UbtDbContext(o), true);

    private static readonly HubContextSpec MemoryContext =
        HubContextSpec.For<MemoryDbContext>(o => new MemoryDbContext(o), true);

    private readonly ICheckRegistry? _checks;
    private readonly DefaultChecks? _defaults;

    private readonly IWorkTermMatcher _terms;

    private MemoryTestHost(TempHubDb db, IWorkTermMatcher terms, ICheckRegistry? checks, DefaultChecks? defaults = null)
    {
        Db = db;
        _terms = terms;
        _checks = checks;
        _defaults = defaults;
        Ubt = new UbtService(db.Writer, db.Reader, db.Time);
        Memory = new MemoryService(db.Writer, db.Reader, Ubt, terms, checks, db.Time, defaults: defaults);
    }

    public static DerivedSpec Derived { get; } = new(
        async (c, ct) =>
        {
            await FtsSchema.EnsureAsync(c, ct);
            await MemoryDb.EnsureDerivedAsync(c, ct);
        },
        async (c, ct) => [.. await FtsSchema.MissingAsync(c, ct), .. await MemoryDb.MissingDerivedAsync(c, ct)]);

    public static IReadOnlyList<HubContextSpec> WithGraph { get; } =
        [UbtContext, MemoryContext, HubContextSpec.For<GraphDbContext>(o => new GraphDbContext(o), true)];

    public TempHubDb Db { get; }
    public IUbtService Ubt { get; private set; }
    public MemoryService Memory { get; private set; }
    public FakeTimeProvider Time => Db.Time;

    public long Personal { get; private set; }

    public long Work { get; private set; }

    public ValueTask DisposeAsync()
    {
        return Db.DisposeAsync();
    }

    public static async Task<MemoryTestHost> CreateAsync(IReadOnlyDictionary<string, string>? workTerms = null,
        ICheckRegistry? checks = null,
        DefaultChecks? defaults = null)
    {
        var host = new MemoryTestHost(await TempHubDb.CreateAsync([UbtContext, MemoryContext], null, Derived),
            workTerms is null ? WorkTermMatcher.None : new WorkTermMatcher(workTerms), checks, defaults);
        host.Personal = await host.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner,
            CancellationToken.None);
        host.Work = await host.Ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, CancellationToken.None);
        return host;
    }

    public Task<(long Directory, long Card)> SeedCardAsync(string slug, DirectoryState state = DirectoryState.Shadow,
        long? org = null)
    {
        return Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var orgId = org ?? Personal;
            var dir = db.Directories.FirstOrDefault(d => d.Path == $"/mem/{state}") ?? db.Directories.Add(
                new MemoryDirectory
                {
                    OrgId = orgId, Path = $"/mem/{state}", RealPath = $"/mem/{state}", HasIndex = true, State = state
                }).Entity;
            var card = db.Cards.Add(new Card
            {
                OrgId = orgId, RealPath = $"/mem/{state}/{slug}.md", Slug = slug, ContentHash = "h", ImportedAt = s.Now
            }).Entity;
            await db.SaveChangesAsync(ct);
            db.CardVisibilities.Add(new CardVisibility
            { CardId = card.Id, DirectoryId = dir.Id, OrgId = orgId, FileName = slug + ".md" });
            await db.SaveChangesAsync(ct);
            return (dir.Id, card.Id);
        }, CancellationToken.None);
    }

    public Task ShowInCardAsync(long cardId, long factId, string? textVariant = null)
    {
        return Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var next = db.CardFacts.Where(x => x.CardId == cardId && !x.IsRemoved).Select(x => (int?)x.Ordinal).Max() ??
                       -1;
            var fact = db.Facts.Single(f => f.Id == factId);
            db.CardFacts.Add(new CardFact
            {
                CardId = cardId, FactId = factId, OrgId = fact.OrgId, Ordinal = next + 1, TextVariant = textVariant
            });
            await db.SaveChangesAsync(ct);
            return 0;
        }, CancellationToken.None);
    }

    public Task AddVisibilityAsync(long cardId, DirectoryState state)
    {
        return Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var path = $"/other/{state}";
            var dir = db.Directories.FirstOrDefault(d => d.Path == path) ?? db.Directories.Add(new MemoryDirectory
            {
                OrgId = Personal, Path = path, RealPath = path, HasIndex = true, State = state
            }).Entity;
            await db.SaveChangesAsync(ct);
            db.CardVisibilities.Add(new CardVisibility
            { CardId = cardId, DirectoryId = dir.Id, OrgId = Personal, FileName = "x.md" });
            await db.SaveChangesAsync(ct);
            return 0;
        }, CancellationToken.None);
    }

    public Task<long> SeedProjectCardAsync(string slug, long orgId, long? projectId)
    {
        return Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var path =
                $"/p/{projectId?.ToString(CultureInfo.InvariantCulture) ?? "none"}/{orgId.ToString(CultureInfo.InvariantCulture)}";
            var dir = db.Directories.FirstOrDefault(d => d.Path == path) ?? db.Directories.Add(new MemoryDirectory
            {
                OrgId = orgId, ProjectId = projectId, Path = path, RealPath = path, HasIndex = true,
                State = DirectoryState.Flipped
            }).Entity;
            var card = db.Cards.Add(new Card
            {
                OrgId = orgId, RealPath = $"{path}/{slug}.md", Slug = slug, ContentHash = "h", ImportedAt = s.Now
            })
                .Entity;
            await db.SaveChangesAsync(ct);
            db.CardVisibilities.Add(new CardVisibility
            { CardId = card.Id, DirectoryId = dir.Id, OrgId = orgId, FileName = slug + ".md" });
            await db.SaveChangesAsync(ct);
            return card.Id;
        }, CancellationToken.None);
    }

    public Task SetDirectoryStateAsync(long directoryId, DirectoryState state)
    {
        return Db.Writer.WriteAsync(ChangeContext.Owner, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            db.Directories.Single(d => d.Id == directoryId).State = state;
            await db.SaveChangesAsync(ct);
            return 0;
        }, CancellationToken.None);
    }

    public Task<IReadOnlyList<CardFact>> CardFactsAsync(long cardId)
    {
        return Db.Reader.ReadAsync<MemoryDbContext, IReadOnlyList<CardFact>>(
            async (db, ct) => await EntityFrameworkQueryableExtensions.ToListAsync(
                db.CardFacts.Where(x => x.CardId == cardId).OrderBy(x => x.Id), ct), CancellationToken.None);
    }

    public NewFact Fact(string text, long? org = null, string? card = null, string? why = null)
    {
        return new NewFact(org ?? Personal, null, FactType.Feedback, text, why, Card: card);
    }

    public async Task ExecAsync(string sql)
    {
        await using var conn = HubDb.Open(Db.Options, false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<string?> TextAsync(string sql)
    {
        await using var conn = HubDb.Open(Db.Options, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return await cmd.ExecuteScalarAsync() as string;
    }

    public async Task RestartAsync()
    {
        await Db.RestartAsync();
        Ubt = new UbtService(Db.Writer, Db.Reader, Db.Time);
        Memory = new MemoryService(Db.Writer, Db.Reader, Ubt, _terms, _checks, Db.Time, defaults: _defaults);
    }
}